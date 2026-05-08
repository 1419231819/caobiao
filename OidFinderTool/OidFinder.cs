using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using System.Net;

class OidFinder
{
    public static void Main()
    {
        // SNMP OID查找工具
        // 用于扫描打印机可用的OID

        Console.WriteLine("=== SNMP OID查找工具 ===\n");

        Console.Write("请输入打印机IP地址: ");
        var ip = Console.ReadLine();

        if (string.IsNullOrEmpty(ip) || !IPAddress.TryParse(ip, out _))
        {
            Console.WriteLine("无效的IP地址");
            return;
        }

        Console.Write("请输入SNMP Community (默认public): ");
        var community = Console.ReadLine() ?? "public";

        Console.Write("请输入SNMP版本 (1或2，默认2): ");
        var versionInput = Console.ReadLine();
        var version = (versionInput == "1") ? VersionCode.V1 : VersionCode.V2;

        var endpoint = new IPEndPoint(IPAddress.Parse(ip), 161);
        var communityOctet = new OctetString(community);
        var timeout = 2000;

        Console.WriteLine($"\n开始扫描 {ip} ...\n");

        // 常见打印机OID扫描列表
        var commonOids = new Dictionary<string, string>
        {
            // 通用打印计数器
            ["1.3.6.1.2.1.43.10.2.1.4.1.1"] = "通用-黑白页数",
            ["1.3.6.1.2.1.43.10.2.1.4.1.2"] = "通用-彩色页数",
            ["1.3.6.1.2.1.43.10.2.1.4.1.3"] = "通用-总页数",

            // 佳能 Canon
            ["1.3.6.1.4.1.1602.1.11.1.3.1.4.101"] = "佳能-总计数",
            ["1.3.6.1.4.1.1602.1.11.1.3.1.4.401"] = "佳能-彩色大401",
            ["1.3.6.1.4.1.1602.1.11.1.3.1.4.402"] = "佳能-彩色小402",
            ["1.3.6.1.4.1.1602.1.11.1.3.1.4.403"] = "佳能-黑白大403",
            ["1.3.6.1.4.1.1602.1.11.1.3.1.4.404"] = "佳能-黑白小404",
            ["1.3.6.1.4.1.1602.1.11.1.4.1.4.112"] = "佳能-黑白大112",
            ["1.3.6.1.4.1.1602.1.11.1.4.1.4.113"] = "佳能-黑洞小113",
            ["1.3.6.1.4.1.1602.1.11.1.4.1.4.122"] = "佳能-彩色大122",
            ["1.3.6.1.4.1.1602.1.11.1.4.1.4.123"] = "佳能-彩色小123",

            // 惠普 HP
            ["1.3.6.1.2.1.25.3.2.1.5.1"] = "惠普-设备状态",
            ["1.3.6.1.2.1.25.3.5.1.1.1"] = "惠普-设备类型",

            // 爱普生 Epson
            ["1.3.6.1.4.1.1248.1.2.2.6.1.1.5.1.2"] = "爱普生-彩色小",
            ["1.3.6.1.4.1.1248.1.2.2.27.1.1.3.1.1"] = "爱普生-黑白小",
            ["1.3.6.1.4.1.1248.1.2.2.27.1.1.30.1.1"] = "爱普生-总数",

            // 理光 Ricoh
            ["1.3.6.1.4.1.367.3.2.1.2.19.5.1.9.21"] = "理光-彩色",
            ["1.3.6.1.4.1.367.3.2.1.2.19.5.1.9.22"] = "理光-黑白",

            // 京瓷 Kyocera
            ["1.3.6.1.4.1.1347.42.2.2.1.2.1"] = "京瓷-总页数",

            // 三星 Samsung
            ["1.3.6.1.4.1.236.11.5.1.1.1.3.1.2"] = "三星-总页数",

            // 施乐 Xerox
            ["1.3.6.1.4.1.253.8.53.3.2.1.2.1.3.1"] = "施乐-总页数",
        };

        var foundCount = 0;

        foreach (var oidInfo in commonOids)
        {
            try
            {
                var oid = new List<Variable> { new Variable(new ObjectIdentifier(oidInfo.Key)) };
                var result = Messenger.Get(version, endpoint, communityOctet, oid, timeout);

                if (result.Count > 0 && !string.IsNullOrEmpty(result[0].Data.ToString()))
                {
                    Console.WriteLine($"[有效] {oidInfo.Value}");
                    Console.WriteLine($"      OID: {oidInfo.Key}");
                    Console.WriteLine($"      值:  {result[0].Data}");
                    Console.WriteLine();
                    foundCount++;
                }
            }
            catch
            {
                // OID不存在或无权限，忽略
            }
        }

        if (foundCount > 0)
        {
            Console.WriteLine($"\n扫描完成！找到 {foundCount} 个有效的OID");
        }
        else
        {
            Console.WriteLine("\n未找到有效OID，可能原因：");
            Console.WriteLine("1. 打印机未启用SNMP");
            Console.WriteLine("2. SNMP Community字符串不正确");
            Console.WriteLine("3. 网络不可达");
            Console.WriteLine("4. 该打印机型号不在预设OID列表中");
            Console.WriteLine("\n建议：");
            Console.WriteLine("- 检查打印机SNMP设置");
            Console.WriteLine("- 尝试不同的Community字符串（如public, private, admin）");
            Console.WriteLine("- 使用专业SNMP工具（如SnmpB）进行完整扫描");
        }

        Console.WriteLine("\n按任意键退出...");
        Console.ReadKey();
    }
}
