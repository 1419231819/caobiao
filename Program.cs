using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;
using System.Net;
using System.Text;
using System.Diagnostics;
using MailKit.Net.Smtp;
using MimeKit;
using Microsoft.Win32;
using System.IO.Pipes;

class Program
{
    private static CancellationTokenSource _cts = new();
    private static string BaseDir => AppDomain.CurrentDomain.BaseDirectory;
    private static string RECORD_FILE => Path.Combine(BaseDir, "发送记录.txt");
    private static string LOG_FILE => Path.Combine(BaseDir, "运行日志.log");
    private static readonly object _runMeterLock = new();

    static void Main(string[] args)
    {
        Console.WriteLine("=== SNMP 抄表程序 ===");
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Log("收到 Ctrl+C，正在停止...");
            _cts.Cancel();
        };

        // 单实例互斥锁：仅阻止第二个守护进程启动，但允许特定命令
        if (!SingleInstanceHelper.TryGetLock())
        {
            var allowedClientCommands = new[] { "-now", "-stop", "-setpwd", "-config", "-install", "-uninstall" };
            bool isClientCommand = args.Length > 0 && allowedClientCommands.Contains(args[0].ToLower());
            if (!isClientCommand)
            {
                Console.WriteLine("后台守护进程已在运行。使用 -stop 停止，或使用 -now 立即抄表。");
                return;
            }
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => SingleInstanceHelper.ReleaseLock();

        if (args.Length > 0)
        {
            switch (args[0].ToLower())
            {
                case "-install": AutoStartHelper.SetAutoStart(true); return;
                case "-uninstall": AutoStartHelper.SetAutoStart(false); return;
                case "-config": ConfigMenuHelper.ShowConfigMenu(_cts.Token); return;
                case "-setpwd": ConfigMenuHelper.SetEmailPasswordInteractively(); return;
                case "-daemon": RunDaemon(_cts.Token); return;
                case "-now":
                    if (IsDaemonRunning())
                        SendCommandToDaemon("now");
                    else
                        RunMeter(true, true, DateTime.Now.Day, DateTime.Now.Hour);
                    return;
                case "-stop":
                    if (IsDaemonRunning())
                        SendCommandToDaemon("stop");
                    else
                        Console.WriteLine("后台守护进程未运行。");
                    return;
                default:
                    Console.WriteLine($"未知参数: {args[0]}");
                    return;
            }
        }

        RunDaemon(_cts.Token);
    }

    #region 日志与记录（小时级）
    static void Log(string msg)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}";
        Console.WriteLine(line);
        try { File.AppendAllText(LOG_FILE, line + Environment.NewLine, Encoding.UTF8); } catch { }
    }

    // 检查某个日期的某个小时是否已发送
    static bool IsSent(int day, int hour, int year, int month)
    {
        if (!File.Exists(RECORD_FILE)) return false;
        var key = $"{year}-{month:D2}-{day:D2} {hour:D2}";
        return File.ReadLines(RECORD_FILE).Any(l => l.StartsWith(key));
    }

    // 记录发送（带小时）
    static void RecordSend(int day, int hour, int year, int month, string type)
    {
        var key = $"{year}-{month:D2}-{day:D2} {hour:D2}";
        var line = $"{key} | {DateTime.Now:yyyy-MM-dd HH:mm:ss} | {type}";
        File.AppendAllText(RECORD_FILE, line + Environment.NewLine, Encoding.UTF8);
    }

    // 清理超过指定月份的旧记录（保留最近monthsToKeep个月）
    static void ClearOldRecords(int monthsToKeep = 12)
    {
        if (!File.Exists(RECORD_FILE)) return;
        var cutoff = DateTime.Now.AddMonths(-monthsToKeep);
        var lines = File.ReadAllLines(RECORD_FILE)
            .Where(l => l.Length < 19 || !DateTime.TryParse(l.Substring(0, 10) + " " + l.Substring(13, 8), out var d) || d >= cutoff)
            .ToArray();
        File.WriteAllLines(RECORD_FILE, lines, Encoding.UTF8);
        Log($"已清理{monthsToKeep}个月前的发送记录");
    }

    // 迁移旧版（不带小时）记录文件：备份并清空
    static void MigrateOldRecordFile()
    {
        if (!File.Exists(RECORD_FILE)) return;
        var lines = File.ReadAllLines(RECORD_FILE);
        if (lines.Length == 0) return;
        // 判断是否已经是新格式：前10位是日期，第11位空格，第12-13位小时数字
        bool isNewFormat = lines[0].Length >= 13 && lines[0][10] == ' ' && char.IsDigit(lines[0][11]);
        if (isNewFormat) return;
        string backup = RECORD_FILE + ".bak";
        File.Copy(RECORD_FILE, backup, true);
        File.WriteAllText(RECORD_FILE, "");
        Log($"检测到旧版发送记录文件，已备份为 {backup} 并清空，将使用小时级记录。");
    }
    #endregion

    #region 核心抄表逻辑（支持指定小时）
    static void RunMeter(bool sendEmail = true, bool skipRecordCheck = false, int scheduledDay = 0, int scheduledHour = -1)
    {
        lock (_runMeterLock)
        {
            Log("开始抄表任务");
            var allResults = new Dictionary<string, Dictionary<string, string>>();
            var iniDevices = SimpleIni.Parse("设备配置.inf");
            var iniOids = SimpleIni.Parse("OID配置.inf");
            var iniEmail = SimpleIni.Parse("邮件配置.inf");
            var (devices, reportTitle) = ConfigParser.ParseDevicesConfig(iniDevices);
            var emailConfig = ConfigParser.ParseEmailConfig(iniEmail);

            if (devices.Count == 0) { Log("未配置设备"); return; }
            int year = DateTime.Now.Year, month = DateTime.Now.Month;
            int checkDay = scheduledDay > 0 ? scheduledDay : DateTime.Now.Day;
            int checkHour = scheduledHour >= 0 ? scheduledHour : DateTime.Now.Hour;

            if (sendEmail && !skipRecordCheck && IsSent(checkDay, checkHour, year, month))
            {
                Log($"本月{checkDay}号 {checkHour:D2}点 邮件已发送，跳过");
                return;
            }

            foreach (var device in devices)
            {
                Log($"采集 {device.Name} ({device.Ip})");
                if (!iniOids.TryGetValue(device.DeviceType, out var oidsSection))
                {
                    Log($"警告: 型号 {device.DeviceType} 未配置OID");
                    continue;
                }
                int snmpVersion = oidsSection.TryGetValue("Version", out var vStr) && int.TryParse(vStr, out int v) ? v : 2;
                int port = oidsSection.TryGetValue("Port", out var pStr) && int.TryParse(pStr, out int p) ? p : 161;
                string community = oidsSection.TryGetValue("Community", out var c) ? c : "public";
                var pureOids = oidsSection.Where(kv => kv.Key != "Version" && kv.Key != "Port" && kv.Key != "Community")
                    .ToDictionary(kv => kv.Key, kv => kv.Value);
                try
                {
                    var results = SnmpGet(device.Ip, port, community, snmpVersion, pureOids, 4000, 2);
                    if (results.Count > 0) allResults[device.Name] = results;
                }
                catch (Exception ex) { Log($"设备 {device.Name} 抄表失败: {ex.Message}"); }
            }

            if (allResults.Count > 0 && sendEmail)
            {
                if (SendEmail(allResults, emailConfig, reportTitle))
                {
                    string type = (DateTime.Now.Day != checkDay || DateTime.Now.Hour != checkHour) ? "补发" : "定时";
                    RecordSend(checkDay, checkHour, year, month, type);
                    Log($"邮件已发送，记录{checkDay}号{checkHour:D2}点{type}");
                }
            }
            else if (allResults.Count == 0) { Log("没有采集到数据，跳过邮件发送"); }
            Log("抄表任务结束");
        }
    }

    static Dictionary<string, string> SnmpGet(string ip, int port, string community, int snmpVersion,
        Dictionary<string, string> oidNames, int timeoutMs = 3000, int retries = 1)
    {
        var endpoint = new IPEndPoint(IPAddress.Parse(ip), port);
        var version = snmpVersion == 1 ? VersionCode.V1 : VersionCode.V2;
        var results = new Dictionary<string, string>();
        var oidVariables = oidNames.Select(kvp => (OID: new ObjectIdentifier(kvp.Key), Name: kvp.Value)).ToList();
        for (int attempt = 0; attempt <= retries; attempt++)
        {
            try
            {
                var resultList = Messenger.Get(version, endpoint, new OctetString(community),
                    oidVariables.Select(o => new Variable(o.OID)).ToList(), timeoutMs);
                for (int i = 0; i < resultList.Count; i++)
                {
                    var name = oidVariables[i].Name;
                    try
                    {
                        var data = resultList[i].Data;
                        results[name] = data == null ? "(空)" : data.ToString() == "" ? "(空值)" : data.ToString() ?? "";
                    }
                    catch (Exception ex) { results[name] = $"(解析错误: {ex.Message})"; }
                }
                return results;
            }
            catch (SnmpException)
            {
                if (attempt == retries) Log($"设备 {ip} SNMP 超时");
                else Log($"设备 {ip} 重试 ({attempt + 1}/{retries})...");
                Thread.Sleep(500);
            }
            catch (Exception ex) { Log($"SNMP 请求失败 ({ip}): {ex.Message}"); break; }
        }
        return results;
    }

    static bool SendEmail(Dictionary<string, Dictionary<string, string>> allResults, EmailConfig cfg, string reportTitle)
    {
        try
        {
            var body = new StringBuilder();
            body.AppendLine($"抄表时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            body.AppendLine();
            foreach (var deviceResult in allResults)
            {
                body.AppendLine($"【{deviceResult.Key}】");
                body.AppendLine(new string('-', 40));
                foreach (var kvp in deviceResult.Value) body.AppendLine($"{kvp.Key}: {kvp.Value}");
                body.AppendLine();
            }
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("", cfg.FromEmail));
            message.To.Add(new MailboxAddress("", cfg.ToEmail));
            message.Subject = $"{reportTitle} - {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
            message.Body = new TextPart("plain") { Text = body.ToString() };
            using var client = new SmtpClient();
            client.Timeout = 30000;
            client.Connect(cfg.SmtpServer, cfg.Port, MailKit.Security.SecureSocketOptions.Auto);
            switch (cfg.AuthMethod.ToLower())
            {
                case "login": client.Authenticate(new MailKit.Security.SaslMechanismLogin(cfg.FromEmail, cfg.Password)); break;
                case "plain": client.Authenticate(new MailKit.Security.SaslMechanismPlain(cfg.FromEmail, cfg.Password)); break;
                case "none": break;
                default:
                    try { client.Authenticate(cfg.FromEmail, cfg.Password); }
                    catch { client.Authenticate(new MailKit.Security.SaslMechanismLogin(cfg.FromEmail, cfg.Password)); }
                    break;
            }
            client.Send(message);
            client.Disconnect(true);
            Log($"邮件已发送至: {cfg.ToEmail}");
            return true;
        }
        catch (Exception ex) { Log($"邮件发送失败: {ex.Message}"); return false; }
    }
    #endregion

    #region 守护进程与 IPC（支持小时级控制）
    static bool IsDaemonRunning()
    {
        try
        {
            using var m = new Mutex(false, "Global\\SnmpMeterDaemonMutex", out bool createdNew);
            return !createdNew;
        }
        catch { return false; }
    }

    static void SendCommandToDaemon(string command)
    {
        const string pipeName = "SnmpMeterPipe";
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            client.Connect(2000);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(command);
            using var reader = new StreamReader(client);
            string response = reader.ReadLine();
            if (!string.IsNullOrEmpty(response) && response != "ok" && response != "stopping")
                Console.WriteLine($"守护进程响应: {response}");
        }
        catch (System.TimeoutException)
        {
            Console.WriteLine("连接守护进程超时，请确认后台进程已启动。");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"与守护进程通信失败: {ex.Message}");
        }
    }

    static void RunDaemon(CancellationToken token)
    {
        using var daemonMutex = new Mutex(true, "Global\\SnmpMeterDaemonMutex", out bool createdNew);
        if (!createdNew)
        {
            Console.WriteLine("后台守护已在运行。");
            return;
        }

        // 迁移旧记录文件
        MigrateOldRecordFile();

        // 读取定时配置
        var scheduledDays = new List<int> { 1 };
        var scheduledHours = new List<int> { 8 };
        int checkIntervalMinutes = 5;
        var configFile = Path.Combine(BaseDir, "定时配置.inf");
        if (File.Exists(configFile))
        {
            var ini = SimpleIni.Parse(configFile);
            if (ini.TryGetValue("Schedule", out var sec))
            {
                if (sec.TryGetValue("Days", out var dVal))
                    scheduledDays = dVal.Split(',').Select(x => int.TryParse(x, out int d) ? d : -1).Where(d => d > 0 && d <= 31).ToList();
                if (sec.TryGetValue("Times", out var tVal))
                    scheduledHours = tVal.Split(',').Select(x => int.TryParse(x, out int h) ? h : -1).Where(h => h >= 0 && h < 24).ToList();
                if (sec.TryGetValue("CheckInterval", out var iv) && int.TryParse(iv, out int mins) && mins > 0)
                    checkIntervalMinutes = mins;
            }
        }
        Log($"后台服务已启动 | 每月{string.Join(",", scheduledDays)}号 {string.Join(",", scheduledHours)}点 | 间隔{checkIntervalMinutes}分钟");

        // 启动管道服务器
        Task.Run(() => RunPipeServer(token), token);

        // 启动时补发当天已过但未发送的小时点
        try
        {
            var now = DateTime.Now;
            int year = now.Year, month = now.Month;
            if (scheduledDays.Contains(now.Day))
            {
                var pastHours = scheduledHours.Where(h => h < now.Hour).ToList();
                foreach (int hour in pastHours)
                {
                    if (!IsSent(now.Day, hour, year, month))
                    {
                        Log($"补发本月{now.Day}号 {hour:D2}点");
                        RunMeter(true, scheduledDay: now.Day, scheduledHour: hour);
                    }
                }
            }
            else
            {
                Log("今天不是配置的发送日，跳过补发");
            }
        }
        catch (Exception ex) { Log($"启动检查出错: {ex.Message}"); }

        // 主循环
        while (!token.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.Now;
                int year = now.Year, month = now.Month;
                if (scheduledDays.Contains(now.Day) && scheduledHours.Contains(now.Hour))
                {
                    if (!IsSent(now.Day, now.Hour, year, month))
                    {
                        Log($"定时执行抄表：{now.Day}号 {now.Hour}点");
                        RunMeter(true, scheduledDay: now.Day, scheduledHour: now.Hour);
                        Log("定时抄表完成");
                    }
                }
            }
            catch (Exception ex) { Log($"执行出错: {ex.Message}"); }
            token.WaitHandle.WaitOne(checkIntervalMinutes * 60 * 1000);
        }

        Log("后台服务已停止");
        daemonMutex.ReleaseMutex();
    }

    static void RunPipeServer(CancellationToken token)
    {
        const string pipeName = "SnmpMeterPipe";
        while (!token.IsCancellationRequested)
        {
            using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
            try
            {
                server.WaitForConnection();
                using var reader = new StreamReader(server);
                string command = reader.ReadLine()?.Trim().ToLower();
                Log($"收到管道命令: {command}");

                using var writer = new StreamWriter(server) { AutoFlush = true };
                switch (command)
                {
                    case "now":
                        var now = DateTime.Now;
                        Task.Run(() => RunMeter(true, true, now.Day, now.Hour));
                        writer.WriteLine("ok");
                        break;
                    case "stop":
                        writer.WriteLine("stopping");
                        _cts.Cancel();
                        break;
                    default:
                        writer.WriteLine("unknown");
                        break;
                }
            }
            catch (IOException ex) when (ex.Message.Contains("管道已结束") || ex.Message.Contains("Pipe is broken"))
            {
                Log("管道连接已断开，等待新连接...");
            }
            catch (Exception ex)
            {
                Log($"管道服务器错误: {ex.Message}");
            }
        }
        Log("管道服务器已退出");
    }
    #endregion

    #region 辅助类（配置、加密、互斥、自启动、菜单）
    class DeviceConfig { public string Name { get; set; } = ""; public string Ip { get; set; } = ""; public string DeviceType { get; set; } = ""; }
    class EmailConfig { public string SmtpServer { get; set; } = ""; public int Port { get; set; } = 25; public string FromEmail { get; set; } = ""; public string Password { get; set; } = ""; public string ToEmail { get; set; } = ""; public string AuthMethod { get; set; } = "Auto"; }

    static class SimpleIni
    {
        public static Dictionary<string, Dictionary<string, string>> Parse(string filePath)
        {
            var sections = new Dictionary<string, Dictionary<string, string>>();
            string? currentSection = null;
            if (!Path.IsPathRooted(filePath)) filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, filePath);
            if (!File.Exists(filePath)) return sections;
            foreach (var line in File.ReadAllLines(filePath, Encoding.UTF8))
            {
                var t = line.Trim();
                if (string.IsNullOrEmpty(t) || t.StartsWith(";") || t.StartsWith("#")) continue;
                if (t.StartsWith("[") && t.EndsWith("]"))
                {
                    currentSection = t[1..^1];
                    if (!string.IsNullOrEmpty(currentSection) && !sections.ContainsKey(currentSection))
                        sections[currentSection] = new Dictionary<string, string>();
                    continue;
                }
                var eq = t.IndexOf('=');
                if (eq > 0 && currentSection != null && sections.ContainsKey(currentSection))
                {
                    var key = t[..eq].Trim();
                    var val = t[(eq + 1)..].Trim();
                    sections[currentSection][key] = val;
                }
            }
            return sections;
        }
    }

    static class ConfigParser
    {
        public static (List<DeviceConfig> devices, string title) ParseDevicesConfig(Dictionary<string, Dictionary<string, string>> ini)
        {
            var devices = new List<DeviceConfig>();
            string title = "SNMP抄表报告";
            if (!ini.TryGetValue("Devices", out var section)) return (devices, title);
            foreach (var kv in section)
            {
                if (kv.Key.Equals("ReportTitle", StringComparison.OrdinalIgnoreCase)) title = kv.Value;
                else
                {
                    var parts = kv.Value.Split(',');
                    if (parts.Length >= 2) devices.Add(new DeviceConfig { Name = kv.Key, Ip = parts[0].Trim(), DeviceType = parts[1].Trim() });
                }
            }
            return (devices, title);
        }

        public static EmailConfig ParseEmailConfig(Dictionary<string, Dictionary<string, string>> ini)
        {
            var cfg = new EmailConfig();
            if (!ini.TryGetValue("Email", out var section)) return cfg;
            foreach (var kv in section)
            {
                switch (kv.Key.ToLower())
                {
                    case "smtpserver": cfg.SmtpServer = kv.Value; break;
                    case "port": cfg.Port = int.TryParse(kv.Value, out int p) ? p : 25; break;
                    case "fromemail": cfg.FromEmail = kv.Value; break;
                    case "password": try { cfg.Password = PasswordProtection.Decrypt(kv.Value); } catch { cfg.Password = kv.Value; } break;
                    case "toemail": cfg.ToEmail = kv.Value; break;
                    case "authmethod": cfg.AuthMethod = kv.Value; break;
                }
            }
            return cfg;
        }
    }

    static class SingleInstanceHelper
    {
        private static Mutex? _mutex;
        private const string MutexName = "Global\\SnmpMeterSingletonMutex";
        public static bool TryGetLock() { try { _mutex = new Mutex(true, MutexName, out bool createdNew); return createdNew; } catch { return false; } }
        public static void ReleaseLock() { try { _mutex?.ReleaseMutex(); _mutex?.Dispose(); } catch { } }
    }

    static class PasswordProtection
    {
        private static readonly byte[] _key = new byte[] { 0x5A, 0x3C, 0x9F, 0xE1, 0x47, 0xB2, 0x8D, 0x6A, 0xF3, 0x25, 0x71, 0xC8, 0xAE, 0x19, 0x54, 0xE0 };
        public static string Encrypt(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return "";
            byte[] data = Encoding.UTF8.GetBytes(plainText);
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(data[i] ^ _key[i % _key.Length] ^ 0xA5);
            return Convert.ToBase64String(data);
        }
        public static string Decrypt(string cipherText)
        {
            if (string.IsNullOrEmpty(cipherText)) return "";
            try { byte[] data = Convert.FromBase64String(cipherText); for (int i = 0; i < data.Length; i++) data[i] = (byte)(data[i] ^ 0xA5 ^ _key[i % _key.Length]); return Encoding.UTF8.GetString(data); }
            catch { return cipherText; }
        }
    }

    static class AutoStartHelper
    {
        private static readonly string AppName = "SnmpMeter";
        public static bool IsAutoStartEnabled() { try { using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false); return key?.GetValue(AppName) != null; } catch { return false; } }
        public static void SetAutoStart(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
                if (key == null) return;
                if (enable) { key.SetValue(AppName, $"\"{Environment.ProcessPath}\" -daemon"); Console.WriteLine("已添加开机自启动"); }
                else { key.DeleteValue(AppName, false); Console.WriteLine("已移除开机自启动"); }
            }
            catch (Exception ex) { Console.WriteLine($"设置失败: {ex.Message}"); }
        }
    }

    static class ConfigMenuHelper
    {
        public static void ShowConfigMenu(CancellationToken token)
        {
            Console.WriteLine("=== SNMP抄表程序配置 ===");
            while (!token.IsCancellationRequested)
            {
                Console.WriteLine("\n1.设置邮箱密码 2.查看日志 3.查看发送记录 0.退出");
                Console.Write("选择: ");
                switch (Console.ReadLine())
                {
                    case "1": SetEmailPasswordInteractively(); break;
                    case "2": ViewLog(); break;
                    case "3": ViewHistory(); break;
                    case "0": return;
                }
            }
        }

        public static void SetEmailPasswordInteractively()
        {
            Console.Write("请输入邮箱密码: ");
            var pwd = ReadPassword();
            if (string.IsNullOrWhiteSpace(pwd)) { Console.WriteLine("密码不能为空。"); return; }
            var encrypted = PasswordProtection.Encrypt(pwd);
            UpdateEmailConfigPassword(encrypted);
            Console.WriteLine("密码已加密保存");
        }

        static string ReadPassword()
        {
            var sb = new StringBuilder();
            while (true)
            {
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter) break;
                if (key.Key == ConsoleKey.Backspace && sb.Length > 0) { sb.Length--; Console.Write("\b \b"); }
                else if (!char.IsControl(key.KeyChar)) { sb.Append(key.KeyChar); Console.Write("*"); }
            }
            Console.WriteLine();
            return sb.ToString();
        }

        static void UpdateEmailConfigPassword(string encryptedPassword)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "邮件配置.inf");
            if (!File.Exists(path)) { Console.WriteLine("邮件配置.inf 不存在。"); return; }
            var lines = File.ReadAllLines(path, Encoding.UTF8).ToList();
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].Trim().StartsWith("Password=", StringComparison.OrdinalIgnoreCase))
                { lines[i] = $"Password={encryptedPassword}"; found = true; break; }
            if (!found) lines.Add($"Password={encryptedPassword}");
            File.WriteAllLines(path, lines, Encoding.UTF8);
        }

        static void ViewLog()
        {
            var logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "运行日志.log");
            if (!File.Exists(logPath)) { Console.WriteLine("暂无日志"); return; }
            try
            {
                var lines = File.ReadAllLines(logPath);
                int start = Math.Max(0, lines.Length - 50);
                for (int i = start; i < lines.Length; i++) Console.WriteLine(lines[i]);
            }
            catch (Exception ex) { Console.WriteLine($"读取日志失败: {ex.Message}"); }
        }

        static void ViewHistory()
        {
            var recordFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "发送记录.txt");
            if (!File.Exists(recordFile)) { Console.WriteLine("暂无记录"); return; }
            var lines = File.ReadAllLines(recordFile);
            if (lines.Length == 0) { Console.WriteLine("暂无记录"); return; }
            foreach (var l in lines.TakeLast(50)) Console.WriteLine(l);
        }
    }
    #endregion
}