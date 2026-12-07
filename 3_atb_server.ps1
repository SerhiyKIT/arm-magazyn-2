# Локальний приймач каталогу АТБ (тільки 127.0.0.1).
# Сайт АТБ блокує прямі запити, тому каталог збирає atb_collector.js у вкладці Chrome на atbmarket.com
# (з обраним магазином у Хмельницькому) і пересилає сюди: POST /items - порція товарів, POST /done - кінець.
# Результат -> data\atb_catalog.json. Сервер завершується сам після /done або через $TimeoutMin хвилин.
param([int]$Port = 8765, [int]$TimeoutMin = 90)
$dataDir = Join-Path $PSScriptRoot 'data'
$items = @{}   # url -> товар (без дублів між категоріями)
$utf8 = New-Object Text.UTF8Encoding $false
$deadline = (Get-Date).AddMinutes($TimeoutMin)

$l = New-Object Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:$Port/"); $l.Start()
"Сервер АТБ слухає порт $Port"
$finished = $false
while (-not $finished -and (Get-Date) -lt $deadline) {
    $t = $l.GetContextAsync()
    while (-not $t.Wait(1000)) { if ((Get-Date) -ge $deadline) { break } }
    if (-not $t.IsCompleted) { break }
    $ctx = $t.Result; $req = $ctx.Request; $res = $ctx.Response
    $res.AddHeader('Access-Control-Allow-Origin', '*')
    $res.AddHeader('Access-Control-Allow-Headers', '*')
    $res.AddHeader('Access-Control-Allow-Private-Network', 'true')
    if ($req.HttpMethod -eq 'POST') {
        $txt = (New-Object IO.StreamReader($req.InputStream, [Text.Encoding]::UTF8)).ReadToEnd()
        if ($req.Url.AbsolutePath -eq '/items') {
            foreach ($r in ($txt | ConvertFrom-Json)) { if (-not $items.ContainsKey($r.u)) { $items[$r.u] = $r } }
            "{0:HH:mm:ss}  товарів: {1}" -f (Get-Date), $items.Count
        } elseif ($req.Url.AbsolutePath -eq '/done') { $finished = $true }
    }
    $b = $utf8.GetBytes("$($items.Count)"); $res.OutputStream.Write($b, 0, $b.Length); $res.Close()
}
$l.Stop()
if ($items.Count) {
    [IO.File]::WriteAllText((Join-Path $dataDir 'atb_catalog.json'),
        (ConvertTo-Json @{ updated = (Get-Date).ToString('yyyy-MM-dd HH:mm'); items = @($items.Values) } -Depth 4 -Compress), $utf8)
}
"АТБ: готово, $($items.Count) товарів у каталозі"
