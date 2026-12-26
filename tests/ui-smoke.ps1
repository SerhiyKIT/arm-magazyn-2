# Перевірка «Приходу товару» у запущеній програмі: вигадані база й експорт ARM, накладна, пари, файл .UPM.
# Запускати 32-бітним Windows PowerShell. Лише для GitHub Actions: перезаписує налаштування програми.
param([string]$App, [string]$Out)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'Скрипт перезаписує дані програми, тому працює лише в GitHub Actions.' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms

New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$App = (Resolve-Path $App).Path
$tmp = Join-Path $env:RUNNER_TEMP 'smoke'
New-Item -ItemType Directory -Force $tmp | Out-Null

function Sql([string]$connection, [string[]]$commands) {
    $c = New-Object System.Data.OleDb.OleDbConnection $connection
    $c.Open()
    try { foreach ($q in $commands) { $k = $c.CreateCommand(); $k.CommandText = $q; [void]$k.ExecuteNonQuery() } }
    finally { $c.Close(); [System.Data.OleDb.OleDbConnection]::ReleaseObjectPool() }
}

# Копія бази каси: хек є, креветок (новий товар) немає.
$mdb = Join-Path $tmp 'local.mdb'
$jet = "Provider=Microsoft.Jet.OLEDB.4.0;Data Source=$mdb"
[void](New-Object -ComObject ADOX.Catalog).Create($jet)
Sql $jet @(
    'CREATE TABLE [Main] (Code TEXT(50), Nt TEXT(200), Ss DOUBLE, Price DOUBLE, Quant DOUBLE, Ei INT, Cat INT, Sh INT, Noskid INT)',
    'CREATE TABLE [Cat1] (Uin INT, Cat1 TEXT(100))',
    'CREATE TABLE [Codes_to_codes] (Code TEXT(50), Parent TEXT(50), Uktzed INT)',
    'CREATE TABLE [Main_etax] (Code TEXT(50), Isetax INT)',
    "INSERT INTO [Cat1] VALUES (73, 'Риба')",
    "INSERT INTO [Main] VALUES ('0012345', 'хек ваговий', 170, 225, 3, 1, 73, 0, 0)")

# Свіжий експорт номенклатури: є обидва товари.
$xls = Join-Path $tmp 'export.xls'
Sql "Provider=Microsoft.Jet.OLEDB.4.0;Data Source=$xls;Extended Properties=`"Excel 8.0;HDR=YES`"" @(
    'CREATE TABLE [Main] ([Код_1] TEXT, [Найменування_2] TEXT, [С_врт_3] DOUBLE, [Ціна_5] DOUBLE, [Ш_В_С_6] DOUBLE, [Кільк_7] DOUBLE)',
    "INSERT INTO [Main] VALUES ('0012345', 'хек ваговий', 170, 225, 1, 3)",
    "INSERT INTO [Main] VALUES ('0067890', 'креветки в панцирі', 460, 563, 1, 0)")

$data = Join-Path $env:LOCALAPPDATA 'MiyMagazyn'
New-Item -ItemType Directory -Force $data | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding $false
[IO.File]::WriteAllText("$data\settings.json", (@{ ArmDatabasePath = $mdb; ArmExportPath = $xls } | ConvertTo-Json), $utf8)
$invoice = Join-Path $tmp 'invoice.json'
[IO.File]::WriteAllText($invoice, @'
{"format":"arm-invoice","version":1,"supplier":"ТОВ Приклад","number":"ТЕСТ-1","date":"2026-01-15","total":5030.60,"lines":[
{"armCode":null,"armName":null,"matchConfirmed":false,"supplierName":"7178 Хек тушка 300-500","supplierCode":"7178","barcode":null,"unit":"кг","quantity":15,"cost":180.77,"sum":2711.55},
{"armCode":null,"armName":null,"matchConfirmed":false,"supplierName":"Креветка в панцирі 90-120","supplierCode":"8001","barcode":null,"unit":"кг","quantity":5,"cost":463.81,"sum":2319.05}]}
'@, $utf8)

$ui = [System.Windows.Automation.AutomationElement]
$tree = [System.Windows.Automation.TreeScope]::Descendants
function Find([string]$name) { $script:win.FindFirst($tree, (New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, $name)) }
function Texts { @($script:win.FindAll($tree, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) }
function WaitFor([scriptblock]$test, [string]$what) {
    for ($i = 0; $i -lt 60; $i++) { $r = & $test; if ($r) { return $r }; Start-Sleep -Milliseconds 500 }
    Shot 'fail'; Write-Host ((Texts) -join "`n"); throw "Не дочекалися: $what"
}
function Click([string]$name) {
    $b = WaitFor { Find $name } "кнопка «$name»"
    $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 700
}
function WaitText([string]$part) { WaitFor { (Texts) | Where-Object { $_.Contains($part) } | Select-Object -First 1 } $part }
function Shot([string]$name) {
    $r = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $b = New-Object System.Drawing.Bitmap $r.Width, $r.Height
    $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $g.Dispose()
    $b.Save((Join-Path $Out "$name.png")); $b.Dispose()
}

$p = Start-Process $App "`"$invoice`"" -PassThru
try {
    $script:win = WaitFor { $p.Refresh(); if ($p.HasExited) { throw "Програма закрилася, код $($p.ExitCode)" }; if ($p.MainWindowHandle -ne 0) { $ui::FromHandle($p.MainWindowHandle) } } 'вікно'
    [void](WaitText 'Підтверджено 0 з 2')
    Click 'Так, це той товар'
    [void](WaitText 'Підтверджено 1 з 2')
    Click 'Так, це той товар'
    [void](WaitText 'Усі товари підтверджено: 2')
    Shot '1-nakladna'

    Click "Запам'ятовані пари"
    [void](WaitText 'Усього пар: 2')
    Shot '2-pary'
    Click 'Видалити'
    [void](WaitText 'видалено.')
    [void](WaitText 'Усього пар: 1')
    [void](WaitText 'Підтверджено 1 з 2')   # відкрита накладна теж забула пару
    Shot '3-vydaleno'
    Click 'Повернути'
    [void](WaitText 'Усього пар: 2')
    [void](WaitText 'Усі товари підтверджено: 2')
    Click 'Закрити'

    Click 'Файл для ARM'
    [void](WaitText 'Виберіть, як оплачено накладну')
    $o = WaitFor { Find 'Оплата із загальної каси' } 'спосіб оплати'
    $o.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    [void](WaitText 'інакше ARM не дасть провести')
    Shot '4-oplata'
    Click 'Створити файл'
    [void](WaitText 'Спосіб оплати: «Оплата із загальної каси»')
    [void](WaitText 'Немає в копії каси: креветки в панцирі')
    Shot '5-upm'
    $upm = Get-ChildItem "$data\Експорт" -Filter '*.UPM'
    if (@($upm).Count -ne 1) { throw 'Файл .UPM не створено.' }
    Write-Host "Готово: $($upm.Name), $($upm.Length) байтів"
}
finally { if (-not $p.HasExited) { $p.Kill() } }
