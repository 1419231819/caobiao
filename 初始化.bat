@echo off
chcp 65001 >nul
echo =============================================
echo.
echo 设置软件开机启动
SnmpMeter.exe -install
if errorlevel 1 (
    echo 失败 设置开机启动失败，请以管理员权限运行！
) else (
    echo 成功 已设置软件开机启动
)
echo.
echo =============================================
echo.
echo 设置软件保活开机启动
echo.

set "SCRIPT_NAME=保活.bat"
set "SCRIPT_PATH=%~dp0%SCRIPT_NAME%"
set "STARTUP_FOLDER=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup"
set "LINK_PATH=%STARTUP_FOLDER%\保活.lnk"

if not exist "%SCRIPT_PATH%" (
    echo 错误 找不到 %SCRIPT_NAME%
    pause
    exit /b 1
)

powershell -Command "$WshShell = New-Object -ComObject WScript.Shell; $Shortcut = $WshShell.CreateShortcut('%LINK_PATH%'); $Shortcut.TargetPath = '%SCRIPT_PATH%'; $Shortcut.WorkingDirectory = '%~dp0'; $Shortcut.Save()"

if errorlevel 1 (
    echo 失败 创建快捷方式失败
    pause
    exit /b 1
)

echo 成功 已添加开机自启

echo.
echo =============================================
echo.
echo 启动软件

start "" /b "%~dp0SnmpMeter.exe"
if errorlevel 1 (
    echo 失败 软件启动异常
) else (
    echo 成功 已启动软件
)

echo.
echo 启动保活.bat
call "%~dp0保活.bat"
if errorlevel 1 (
    echo 失败 保活脚本启动异常
) else (
    echo 成功 已启动保活.bat
)

echo.
echo =============================================
echo 设置完成
timeout /t 10 
exit /b