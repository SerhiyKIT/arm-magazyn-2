# Збір цін Сільпо (Хмельницький) та Metro (Вінниця, zakaz.ua) -> data\market.json
# Для кожного товару: спочатку пошук за штрихкодом, якщо не знайдено - за назвою.
# Зберігаються до 5 кандидатів; вибір збігу і категоризація робляться на сторінці звіту.
param([int]$Limit = 0, [int]$Threads = 6)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'

$SilpoBranch = '1edb7331-f27b-6f98-ab5b-0f7f0c3d0cd0'   # Сільпо, Хмельницький, вул. Кам'янецька, 122
$MetroStore  = '48215621'                               # METRO Вінниця (у Хмельницькому на zakaz.ua немає)

$dataDir  = Join-Path $PSScriptRoot 'data'
$products = [IO.File]::ReadAllText((Join-Path $dataDir 'products.json')) | ConvertFrom-Json
if ($Limit -gt 0) { $products = $products | Select-Object -First $Limit }

$worker = {
    param($p, $SilpoBranch, $MetroStore)
    [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
    $hdr = @{ 'User-Agent' = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130 Safari/537.36'; 'Accept-Language' = 'uk' }

    function GetJson($url) {
        for ($i = 0; $i -lt 3; $i++) {
            try {
                $r = Invoke-WebRequest $url -Headers $hdr -UseBasicParsing -TimeoutSec 25
                return [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray()) | ConvertFrom-Json
            } catch { Start-Sleep -Milliseconds (800 * ($i + 1)) }
        }
        $null
    }
    # Пошуковий запит з назви: лише слова з літер, без розмірів і чисел
    function NameQuery($name, $words) {
        $w = [regex]::Matches($name.ToLower(), '[a-zа-яіїєґ'']{2,}') | % { $_.Value } |
             ? { $_ -notmatch '^(гр?|кг|мл|л|шт|уп|пак|вес|ваг|ваговий)$' }
        ($w | Select-Object -First $words) -join ' '
    }
    function Silpo($q, $byCode) {
        $j = GetJson ("https://sf-ecom-api.silpo.ua/v1/uk/branches/$SilpoBranch/products?limit=5&search=" + [uri]::EscapeDataString($q))
        @($j.items | % { [ordered]@{ t = $_.title; s = $_.displayRatio; p = [double]$_.displayPrice; op = $_.displayOldPrice
                                     w = [bool]$_.weighted; u = "https://silpo.ua/product/$($_.slug)"; bc = $byCode } })
    }
    function Metro($q, $byCode) {
        $j = GetJson ("https://stores-api.zakaz.ua/stores/$MetroStore/products/search/?per_page=5&q=" + [uri]::EscapeDataString($q))
        @($j.results | Select-Object -First 5 | % {
            $size = if ($_.volume) { "$($_.volume)мл" } elseif ($_.weight) { "$($_.weight)г" } else { '' }
            [ordered]@{ t = $_.title; s = $size; p = [double]$_.price / 100; w = ($_.unit -eq 'kg')
                        u = $_.web_url; bc = $byCode; ean = $_.ean } })
    }
    function Find($fn) {
        if ($p.ean) { $r = & $fn $p.code $true; if ($r.Count) { return $r } }
        foreach ($n in 4, 2) {
            $q = NameQuery $p.name $n
            if ($q.Length -lt 3) { break }
            $r = & $fn $q $false
            if ($r.Count) { return $r }
        }
        @()
    }
    [ordered]@{ code = $p.code; silpo = @(Find ${function:Silpo}); metro = @(Find ${function:Metro}) }
}

$pool = [RunspaceFactory]::CreateRunspacePool(1, $Threads); $pool.Open()
$jobs = foreach ($p in $products) {
    $ps = [PowerShell]::Create().AddScript($worker).AddArgument($p).AddArgument($SilpoBranch).AddArgument($MetroStore)
    $ps.RunspacePool = $pool
    [pscustomobject]@{ ps = $ps; h = $ps.BeginInvoke() }
}
$result = [ordered]@{}; $done = 0; $total = $jobs.Count
foreach ($j in $jobs) {
    $r = $j.ps.EndInvoke($j.h); $j.ps.Dispose()
    if ($r) { $result[$r[0].code] = @{ silpo = $r[0].silpo; metro = $r[0].metro } }
    $done++
    if ($done % 200 -eq 0) { "{0:HH:mm:ss}  {1}/{2}" -f (Get-Date), $done, $total }
}
$pool.Close()

$out = [ordered]@{ updated = (Get-Date).ToString('yyyy-MM-dd HH:mm'); items = $result }
[IO.File]::WriteAllText((Join-Path $dataDir 'market.json'), (ConvertTo-Json $out -Depth 6 -Compress), (New-Object Text.UTF8Encoding $false))
$fs = @($result.Values | ? { $_.silpo.Count }).Count; $fm = @($result.Values | ? { $_.metro.Count }).Count
"Готово: $total товарів. Знайдено кандидатів: Сільпо $fs, Metro $fm"
