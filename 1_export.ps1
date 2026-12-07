# Вивантаження товарів з локальної бази АРМ (тільки читання) -> data\products.json
# Запускати 32-бітним PowerShell (драйвер Jet є лише 32-бітний) - це робить run_all.ps1
$ErrorActionPreference = 'Stop'
$mdb  = 'C:\ARM Roznica\local_mdb\local.mdb'
$out  = Join-Path $PSScriptRoot 'data\products.json'
$c = New-Object System.Data.OleDb.OleDbConnection("Provider=Microsoft.Jet.OLEDB.4.0;Data Source=$mdb;Mode=Read")
$c.Open()

function Query($sql) {
    $cmd = $c.CreateCommand(); $cmd.CommandText = $sql
    $t = New-Object System.Data.DataTable
    (New-Object System.Data.OleDb.OleDbDataAdapter $cmd).Fill($t) | Out-Null
    , $t
}

# Назви категорій (Cat1: перша колонка - id, друга - назва)
$cats = @{}
$ct = Query 'SELECT * FROM [Cat1]'
foreach ($r in $ct.Rows) { $cats[[string]$r[0]] = [string]$r[1] }

$items = foreach ($r in (Query 'SELECT Code, Nt, Price, Quant, Cat FROM [Main] WHERE Price > 0').Rows) {
    $code = ([string]$r.Code).Trim()
    [ordered]@{
        code  = $code
        name  = ([string]$r.Nt).Trim()
        price = [math]::Round([double]$r.Price, 2)
        qty   = [math]::Round([double]$r.Quant, 3)
        cat   = $cats[[string]$r.Cat]
        ean   = [bool]($code -match '^(\d{8}|\d{12,14})$' -and $code -notmatch '^(2\d{12}|000)')
    }
}
$c.Close()
[IO.File]::WriteAllText($out, (ConvertTo-Json @($items) -Depth 3 -Compress), (New-Object Text.UTF8Encoding $false))
"Експортовано товарів: $($items.Count) (зі штрихкодом EAN: $(@($items | ? { $_.ean }).Count)) -> $out"
"Приклад категорій: " + (($cats.Values | Select -First 8) -join '; ')
