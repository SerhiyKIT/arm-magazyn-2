# Повне оновлення: вивантаження з АРМ -> ціни Сільпо/Metro -> звіт.
# Ціни АТБ беруться з останнього збору каталогу (data\atb_catalog.json, ~2 хв). Щоб оновити і їх:
#   1) запустіть  .\3_atb_server.ps1  в окремому вікні PowerShell;
#   2) відкрийте https://www.atbmarket.com у Chrome (магазин: Хмельницький), F12 -> Console,
#      вставте вміст atb_collector.js, Enter (Chrome може попросити дозвіл на доступ до локальної мережі);
#   3) коли сервер напише «АТБ: готово», запустіть  .\4_build_report.ps1
param([switch]$NoOpen)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
& "$env:SystemRoot\SysWOW64\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File .\1_export.ps1
.\2_collect.ps1 -Threads 8
.\4_build_report.ps1
if (-not $NoOpen) { Start-Process (Join-Path $PSScriptRoot 'report.html') }
