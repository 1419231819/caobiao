@echo off
if "%1"=="--hidden" goto main

:: 使用 PowerShell 启动自身，完全无窗口
powershell -Command "Start-Process -WindowStyle Hidden '%~f0' -ArgumentList '--hidden'"
exit /b

:main
title 程序监控
cd /d "%~dp0"

:loop
tasklist /FI "IMAGENAME eq SnmpMeter.exe" 2>NUL | find /I "SnmpMeter.exe" >NUL
if errorlevel 1 (
    start "" /b "SnmpMeter.exe"
)
timeout 10 
goto loop