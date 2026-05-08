@echo off
chcp 65001 >nul
title 生成加密密码

echo ============================================
echo         邮箱密码加密工具
echo ============================================
echo.
set /p pwd="请输入邮箱密码: "

powershell -Command "$key=@(0x5A,0x3C,0x9F,0xE1,0x47,0xB2,0x8D,0x6A,0xF3,0x25,0x71,0xC8,0xAE,0x19,0x54,0xE0);$b=[Text.Encoding]::UTF8.GetBytes('%pwd%');for($i=0;$i -lt $b.Length;$i++){$b[$i]=[byte]($b[$i] -bxor $key[$i%%16] -bxor 0xA5)};$r=[Convert]::ToBase64String($b);Write-Host '';Write-Host '加密结果:' -ForegroundColor Green;Write-Host $r;Write-Host '';Set-Clipboard $r;Write-Host '已复制到剪贴板，直接粘贴到邮件配置.inf的Password=后面' -ForegroundColor Yellow"

echo.
pause