using System.Net.Http.Headers;
using System.Text.Json;
using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

/// <summary>Пошук товару в мережі за штрихкодом.</summary>
public interface IMarketClient
{
    string Chain { get; }
    /// <returns>Ціну, якщо товар знайдено саме з цим штрихкодом; інакше null.</returns>
    Task<MarketPrice?> FindByEanAsync(string ean, CancellationToken ct);
}

static class Http
{
    public static HttpClient Create()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/130 Safari/537.36");
        h.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue("uk"));
        return h;
    }

    /// <summary>GET з трьома спробами. null — якщо сайт так і не відповів.</summary>
    public static async Task<JsonDocument?> GetJsonAsync(HttpClient h, string url, CancellationToken ct)
    {
        for (var i = 0; i < 3; i++)
        {
            try
            {
                using var r = await h.GetAsync(url, ct);
                if (r.IsSuccessStatusCode)
                    return await JsonDocument.ParseAsync(await r.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { /* мережа — пробуємо ще */ }
            await Task.Delay(800 * (i + 1), ct);
        }
        return null;
    }

    public static string Str(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static decimal? Num(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;
}

/// <summary>Сільпо: відкритий API сайту, ціни конкретного магазину.</summary>
public sealed class SilpoClient : IMarketClient
{
    readonly HttpClient _h; readonly string _branch;
    public SilpoClient(HttpClient h, string branchId) { _h = h; _branch = branchId; }
    public string Chain => Chains.Silpo;

    public async Task<MarketPrice?> FindByEanAsync(string ean, CancellationToken ct)
    {
        using var j = await Http.GetJsonAsync(_h,
            $"https://sf-ecom-api.silpo.ua/v1/uk/branches/{_branch}/products?limit=2&search={Uri.EscapeDataString(ean)}", ct);
        if (j is null || !j.RootElement.TryGetProperty("items", out var items)) return null;
        // Сільпо не повертає штрихкод, тому приймаємо лише однозначний збіг — рівно один товар.
        if (items.GetArrayLength() != 1) return null;
        var it = items[0];
        var price = it.Num("displayPrice");
        if (price is null or <= 0) return null;
        return new MarketPrice(ean, Chain, it.Str("title") + " " + it.Str("displayRatio"),
            price.Value, "https://silpo.ua/product/" + it.Str("slug"), DateTime.Now);
    }
}

/// <summary>zakaz.ua: Metro, Novus та інші мережі цього сервісу.</summary>
public sealed class ZakazClient : IMarketClient
{
    readonly HttpClient _h; readonly string _store;
    public ZakazClient(HttpClient h, string chain, string storeId) { _h = h; Chain = chain; _store = storeId; }
    public string Chain { get; }

    public async Task<MarketPrice?> FindByEanAsync(string ean, CancellationToken ct)
    {
        using var j = await Http.GetJsonAsync(_h,
            $"https://stores-api.zakaz.ua/stores/{_store}/products/search/?per_page=5&q={Uri.EscapeDataString(ean)}", ct);
        if (j is null || !j.RootElement.TryGetProperty("results", out var res)) return null;
        foreach (var it in res.EnumerateArray())
        {
            // zakaz.ua повертає штрихкод — беремо лише точний збіг.
            if (!Ean.Same(it.Str("ean"), ean)) continue;
            var kop = it.Num("price");
            if (kop is null or <= 0) continue;
            return new MarketPrice(ean, Chain, it.Str("title"), kop.Value / 100m, it.Str("web_url"), DateTime.Now);
        }
        return null;
    }
}

/// <summary>Перевірка цін у всіх мережах для списку товарів.</summary>
public sealed class MarketChecker
{
    readonly IReadOnlyList<IMarketClient> _clients;
    readonly int _parallel;

    public MarketChecker(IReadOnlyList<IMarketClient> clients, int parallel)
    { _clients = clients; _parallel = Math.Max(1, parallel); }

    public static MarketChecker FromSettings(AppSettings s)
    {
        var h = Http.Create();
        return new MarketChecker(new IMarketClient[]
        {
            new SilpoClient(h, s.SilpoBranchId),
            new ZakazClient(h, Chains.Metro, s.MetroStoreId),
            new ZakazClient(h, Chains.Novus, s.NovusStoreId),
            // АТБ блокує прямі запити — буде через вбудований браузер (WebView2) в наступній версії.
        }, s.Parallel);
    }

    /// <summary>Перевіряє товари; кожен знайдений результат одразу віддає в onFound.</summary>
    public async Task RunAsync(IReadOnlyList<string> eans, Action<MarketPrice> onFound,
        IProgress<(int done, int total)>? progress, CancellationToken ct)
    {
        var done = 0;
        await Parallel.ForEachAsync(eans, new ParallelOptions { MaxDegreeOfParallelism = _parallel, CancellationToken = ct },
            async (ean, token) =>
            {
                foreach (var c in _clients)
                {
                    var p = await c.FindByEanAsync(ean, token);
                    if (p is not null) onFound(p);
                }
                progress?.Report((Interlocked.Increment(ref done), eans.Count));
            });
    }
}
