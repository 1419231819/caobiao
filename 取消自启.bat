@echo off
cd /d "%~dp0"

SnmpMeter.exe -uninstall

set "LINK_PATH=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\±£»î.lnk"
if exist "%LINK_PATH%" (del /Q "%LINK_PATH%")

pause