# SNMP打印机抄表程序

通过SNMP协议获取打印机计数器信息，并可通过邮件定时发送抄表报告。

## 功能特性

- ✅ 支持多品牌打印机（佳能、理光、爱普生等）
- ✅ SNMP v1/v2支持
- ✅ 批量读取多个打印机计数器
- ✅ 邮件自动发送报告
- ✅ 后台定时服务
- ✅ 开机自启动
- ✅ OID查找工具

## 项目结构

```
抄表/
├── Program.cs              # 主程序代码（顶级语句）
├── 抄表.csproj             # 主程序项目
├── OidFinder.csproj        # OID查找工具项目
├── OidFinderTool/
│   └── OidFinder.cs        # OID查找工具实现
├── 设备配置.inf            # 打印机设备列表
├── OID配置.inf             # 各型号打印机OID配置
├── 邮件配置.inf            # SMTP邮件配置
├── 定时配置.inf            # 定时抄表日期配置
├── *.bat                   # 批处理快捷方式
└── 使用说明.txt            # 详细使用说明
```

## 编译项目

### 编译主程序
```bash
dotnet build 抄表.csproj
```

编译成功后可执行文件位于：`bin\Debug\net10.0\SnmpMeter.exe`

### 编译OID查找工具
```bash
dotnet build OidFinder.csproj
```

编译成功后可执行文件位于：`bin\Debug\net10.0\OidFinder.exe`

## 使用方法

### 主程序命令行参数

```bash
# 启动后台服务（默认）
SnmpMeter.exe

# 测试抄表（不发送邮件）
SnmpMeter.exe -test

# 立即抄表并发送邮件
SnmpMeter.exe -now

# 启动后台服务
SnmpMeter.exe -daemon

# 设置开机自启动
SnmpMeter.exe -install

# 取消开机自启动
SnmpMeter.exe -uninstall

# 打开配置菜单
SnmpMeter.exe -config
```

### OID查找工具

```bash
# 运行OID扫描工具
OidFinder.exe
```

## 配置文件说明

### 设备配置.inf
```ini
[Devices]
ReportTitle=抄表报告标题
打印机名称=IP地址,设备型号
打印机1=192.168.1.100,佳能33系列
打印机2=192.168.1.101,理光
```

### OID配置.inf
```ini
[设备型号]
Version=2          # SNMP版本 (1或2)
Port=161           # SNMP端口
Community=public   # Community字符串
OID地址=计数器名称
1.3.6.1.4.1.1602.1.11.1.3.1.4.101=总计数
1.3.6.1.4.1.1602.1.11.1.3.1.4.401=彩色大
```

### 邮件配置.inf
```ini
[Email]
SmtpServer=smtp.exmail.qq.com
Port=25
FromEmail=sender@example.com
Password=email_password_or_auth_code
ToEmail=receiver@example.com
```

### 定时配置.inf
```ini
[Schedule]
RunDay=27    # 每月27日抄表
```

## 批处理文件

- `测试抄表.bat` - 测试打印机计数器读取
- `立即发送.bat` - 立即抄表并发送邮件
- `启动服务.bat` - 启动后台服务
- `设置自启.bat` - 设置开机自启动
- `取消自启.bat` - 取消开机自启动

## 添加新打印机

1. 使用OID查找工具扫描打印机支持的OID：
   ```bash
   OidFinder.exe
   ```

2. 将找到的有效OID添加到 `OID配置.inf`：
   ```ini
   [新打印机型号]
   Version=2
   Port=161
   Community=public
   1.3.6.1.2.1.43.10.2.1.4.1.1=总页数
   ```

3. 在 `设备配置.inf` 中添加打印机信息：
   ```ini
   [Devices]
   新打印机=192.168.1.100,新打印机型号
   ```

4. 使用 `测试抄表.bat` 验证配置

5. 确认无误后使用 `立即发送.bat` 发送邮件

## 常见问题

### 编译错误
- **文件被占用**：关闭所有运行中的 `SnmpMeter.exe` 进程
- **缺少依赖**：运行 `dotnet restore` 恢复NuGet包

### 打印机无法读取
1. 检查打印机IP地址是否正确
2. 检查打印机是否开启SNMP功能
3. 检查SNMP Community字符串（默认public）
4. 检查防火墙是否允许UDP 161端口
5. 使用OID查找工具确认打印机支持的OID

### 邮件发送失败
1. 检查SMTP服务器地址和端口
2. 检查发件邮箱地址和密码（可能需要授权码）
3. 检查收件邮箱地址
4. 确保网络连接正常

## 依赖项

- Lextm.SharpSnmpLib 12.5.2 - SNMP通信
- MailKit 4.8.0 - 邮件发送
- .NET 10.0

## 技术特性

- 支持SNMP v1和v2
- 异常处理和错误日志
- INI格式配置文件
- Windows Registry开机自启动
- Windows Task Scheduler定时任务
- UTF-8编码支持

## 许可证

本项目为内部使用工具。
