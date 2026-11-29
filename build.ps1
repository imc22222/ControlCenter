# Сборка установщика Control Center (запускать в PowerShell на Windows из корня репозитория)
# Нужны: .NET 8 SDK и Node.js 20+.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

Write-Host '1/3  Сборка ядра (C#)...' -ForegroundColor Cyan
dotnet publish core -c Release -o core/publish

Write-Host '2/3  Установка зависимостей интерфейса...' -ForegroundColor Cyan
Set-Location app
npm install

Write-Host '3/3  Сборка установщика...' -ForegroundColor Cyan
npx electron-builder --win nsis

Write-Host "Готово: $(Resolve-Path dist)" -ForegroundColor Green
