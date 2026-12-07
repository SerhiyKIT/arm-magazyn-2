# Збирає products.json + market.json (Сільпо, Metro) + atb.json у одну сторінку report.html
$dataDir = Join-Path $PSScriptRoot 'data'
function ReadJson($f) { $p = Join-Path $dataDir $f; if (Test-Path $p) { [IO.File]::ReadAllText($p) } else { $null } }

$products = ReadJson 'products.json'
$market   = ReadJson 'market.json' | ConvertFrom-Json
$atb      = ReadJson 'atb_catalog.json'

# market.json: { items: { code: {silpo:[...], metro:[...]} } } -> окремі словники по мережах
$silpo = @{}; $metro = @{}
if ($market) { foreach ($pr in $market.items.PSObject.Properties) { $silpo[$pr.Name] = $pr.Value.silpo; $metro[$pr.Name] = $pr.Value.metro } }
# Каталог АТБ передається цілим списком - відповідники шукає сама сторінка
$atbItems = if ($atb) { ConvertTo-Json @(($atb | ConvertFrom-Json).items) -Depth 4 -Compress } else { '[]' }

$updated = if ($market) { $market.updated } else { '—' }
$json = '{"updated":' + (ConvertTo-Json $updated) + ',"products":' + $products +
        ',"silpo":' + (ConvertTo-Json $silpo -Depth 5 -Compress) +
        ',"metro":' + (ConvertTo-Json $metro -Depth 5 -Compress) +
        ',"atbCatalog":' + $atbItems + '}'

$tpl = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'report_template.html'))
$out = Join-Path $PSScriptRoot 'report.html'
[IO.File]::WriteAllText($out, $tpl.Replace('/*DATA*/null', $json), (New-Object Text.UTF8Encoding $false))
"Звіт: $out"
