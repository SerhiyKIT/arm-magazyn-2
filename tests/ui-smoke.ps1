# Перевірка «Приходу товару» у запущеній програмі: вигадані база й експорт ARM, накладна, пари, файл .UPM. Потім «Назви товарів»: файл XLS для імпорту в ARM.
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
    "INSERT INTO [Main] VALUES ('0012345', 'хек ваговий', 170, 225, 3, 1, 73, 0, 0)",
    "INSERT INTO [Main] VALUES ('0055555', 'ЧАЙ ЧОРНИЙ ПРИКЛАД', 40, 60, 2, 0, 73, 0, 0)")

# Свіжий експорт номенклатури: є всі товари.
$xls = Join-Path $tmp 'export.xls'
Sql "Provider=Microsoft.Jet.OLEDB.4.0;Data Source=$xls;Extended Properties=`"Excel 8.0;HDR=YES`"" @(
    'CREATE TABLE [Main] ([Код_1] TEXT, [Найменування_2] TEXT, [С_врт_3] DOUBLE, [Націнка_4] DOUBLE, [Ціна_5] DOUBLE, [Ш_В_С_6] DOUBLE, [Кільк_7] DOUBLE)',
    "INSERT INTO [Main] VALUES ('0012345', 'хек ваговий', 170, 32.35, 225, 1, 3)",
    "INSERT INTO [Main] VALUES ('0067890', 'креветки в панцирі', 460, 22.39, 563, 1, 0)",
    "INSERT INTO [Main] VALUES ('0055555', 'ЧАЙ ЧОРНИЙ ПРИКЛАД', 40, 50, 60, 0, 2)")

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
    [void](WaitText 'хек ваговий: націнка')   # закупка зросла зі 170 до 180,77
    Click 'Закрити'

    # Та сама накладна вдруге: без позначки людини файл не створюється.
    Click 'Файл для ARM'
    [void](WaitText 'другий прихід подвоїть залишки')
    (WaitFor { Find 'Інші способи оплати' } 'спосіб оплати').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    if ((Find 'Створити файл').Current.IsEnabled) { throw 'Повторну накладну дозволено без перевірки.' }
    (WaitFor { Find 'Я перевірив: у складі ARM цієї накладної немає' } 'позначка').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    if (-not (Find 'Створити файл').Current.IsEnabled) { throw 'Позначка не дозволила створити файл.' }
    Shot '6-povtor'
    Click 'Скасувати'

    # Нова назва: один товар, файл для «Імпорту номенклатури», решта полів без змін.
    $names = New-Object System.Windows.Automation.AndCondition (
        (New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, 'Назви товарів'),
        (New-Object System.Windows.Automation.PropertyCondition $ui::ControlTypeProperty, ([System.Windows.Automation.ControlType]::RadioButton)))
    $nav = WaitFor { $script:win.FindFirst($tree, $names) } 'розділ «Назви товарів»'
    $nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    [void](WaitText 'Вибрано: 0 з 1')
    (WaitFor { Find 'Вибрати' } 'галочка товару').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Click 'Файл для імпорту в ARM (1)'
    [void](WaitText 'Створити файл назв для імпорту в ARM?')
    Shot '7-pytannia'
    Click 'Так, створити файл (1)'
    [void](WaitText 'Файл готовий, товарів: 1')
    Shot '8-fail-nazv'
    $imp = @(Get-ChildItem "$data\Експорт" -Filter 'Імпорт в ARM*.xls')
    if ($imp.Count -ne 1) { throw 'Файл для імпорту не створено.' }
    $copy = Join-Path $tmp 'import.xls'   # Jet в англійській Windows не відкриває шлях з кирилицею
    Copy-Item -LiteralPath $imp[0].FullName $copy
    $c = New-Object System.Data.OleDb.OleDbConnection "Provider=Microsoft.Jet.OLEDB.4.0;Data Source=$copy;Extended Properties=`"Excel 8.0;HDR=YES;IMEX=1`""
    $c.Open()
    try {
        $k = $c.CreateCommand(); $k.CommandText = 'SELECT * FROM [Main]'
        $t = New-Object System.Data.DataTable; $t.Load($k.ExecuteReader())
    } finally { $c.Close() }
    $row = (@($t.Rows | ForEach-Object { $_.ItemArray -join '|' }) -join "`n")
    Write-Host "Файл імпорту: $row"
    if ($row -cne '0055555|Чай чорний приклад|40|50|60|0') { throw 'У файлі імпорту не те, що очікувалося.' }
}
finally { if (-not $p.HasExited) { $p.Kill(); $p.WaitForExit() } }

# Новий товар: його немає в експорті, доки людина не заведе картку і не зробить новий експорт.
$invoice = Join-Path $tmp 'invoice2.json'
[IO.File]::WriteAllText($invoice, @'
{"format":"arm-invoice","version":1,"supplier":"ТОВ Приклад","number":"ТЕСТ-2","date":"2026-01-16","total":100.00,"lines":[
{"armCode":null,"armName":null,"matchConfirmed":false,"supplierName":"Печиво вигадане 200 г","supplierCode":"9001","barcode":"4820000000017","unit":"шт","quantity":10,"cost":10.00,"sum":100.00}]}
'@, $utf8)
$p = Start-Process $App "`"$invoice`"" -PassThru
try {
    $script:win = WaitFor { $p.Refresh(); if ($p.HasExited) { throw "Програма закрилася, код $($p.ExitCode)" }; if ($p.MainWindowHandle -ne 0) { $ui::FromHandle($p.MainWindowHandle) } } 'вікно'
    [void](WaitText 'Товарів: 3')
    [void](WaitText 'Підтверджено 0 з 1')
    Click 'Файл для ARM'
    [void](WaitText 'Немає в ARM: 1')
    Click 'Нові товари (1)'
    [void](WaitText 'Нових товарів: 1')
    [void](WaitText '4820000000017')
    Shot '9-novi-tovary'
    Click 'Перечитати експорт'
    [void](WaitText 'Файл не змінився')
    Sql "Provider=Microsoft.Jet.OLEDB.4.0;Data Source=$xls;Extended Properties=`"Excel 8.0;HDR=YES`"" @(
        "INSERT INTO [Main] VALUES ('4820000000017', 'печиво вигадане', 10, 30, 13, 0, 0)")
    Click 'Перечитати експорт'
    [void](WaitText 'Нових товарів: 0')
    [void](WaitText 'Усі товари підтверджено: 1')
    Shot '10-znaideno'
}
finally { if (-not $p.HasExited) { $p.Kill() } }
