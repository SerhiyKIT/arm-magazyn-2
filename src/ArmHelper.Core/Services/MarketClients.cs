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

    /// <summary>
    /// GET з кількома спробами і з повагою до обмежень сайту:
    /// на відповідь 429 («забагато запитів») чекаємо, скільки просить сайт.
    /// null — якщо сайт так і не відповів.
    /// </summary>
    public static Task<JsonDocument?> GetJsonAsync(HttpClient h, Throttle t, string url, CancellationToken ct) =>
        SendJsonAsync(h, t, () => new HttpRequestMessage(HttpMethod.Get, url), ct);

    /// <summary>Те саме для будь-якого запиту; для кожної спроби він створюється заново.</summary>
    public static async Task<JsonDocument?> SendJsonAsync(HttpClient h, Throttle t, Func<HttpRequestMessage> request, CancellationToken ct)
    {
        for (var i = 0; i < 5; i++)
        {
            TimeSpan wait;
            try
            {
                using var r = await t.RunAsync(() => h.SendAsync(request(), ct), ct);
                if (r.IsSuccessStatusCode)
                    return await JsonDocument.ParseAsync(await r.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                if ((int)r.StatusCode == 429)
                {
                    wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10 * (i + 1));
                    t.Pause(wait);
                }
                else if ((int)r.StatusCode >= 400 && (int)r.StatusCode < 500) return null; // такого запиту не буде
                else wait = TimeSpan.FromSeconds(2 * (i + 1));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { wait = TimeSpan.FromSeconds(2 * (i + 1)); /* мережа — пробуємо ще */ }
            await Task.Delay(wait, ct);
        }
        return null;
    }

    public static string Str(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static decimal? Num(this JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;
}

/// <summary>
/// Обмежувач запитів до одного сайту: не більше N одночасно, не частіше ніж раз на інтервал,
/// і загальна пауза, якщо сайт попросив почекати (429).
/// </summary>
public sealed class Throttle
{
    readonly SemaphoreSlim _slots;
    readonly TimeSpan _gap;
    readonly object _lock = new();
    DateTime _next = DateTime.MinValue;

    public Throttle(int concurrent, TimeSpan gap) { _slots = new(concurrent); _gap = gap; }

    public void Pause(TimeSpan d)
    {
        lock (_lock) { var until = DateTime.UtcNow + d; if (until > _next) _next = until; }
    }

    public async Task<T> RunAsync<T>(Func<Task<T>> f, CancellationToken ct)
    {
        await _slots.WaitAsync(ct);
        try
        {
            TimeSpan wait;
            lock (_lock)
            {
                var now = DateTime.UtcNow;
                var start = _next > now ? _next : now;
                _next = start + _gap;
                wait = start - now;
            }
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            return await f();
        }
        finally { _slots.Release(); }
    }
}

/// <summary>Сільпо: відкритий API сайту, ціни конкретного магазину.</summary>
public sealed class SilpoClient : IMarketClient
{
    readonly HttpClient _h; readonly Throttle _t; readonly string _branch;
    public SilpoClient(HttpClient h, Throttle t, string branchId) { _h = h; _t = t; _branch = branchId; }
    public string Chain => Chains.Silpo;

    public async Task<MarketPrice?> FindByEanAsync(string ean, CancellationToken ct)
    {
        using var j = await Http.GetJsonAsync(_h, _t,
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
    readonly HttpClient _h; readonly Throttle _t; readonly string _store;
    public ZakazClient(HttpClient h, Throttle t, string chain, string storeId) { _h = h; _t = t; Chain = chain; _store = storeId; }
    public string Chain { get; }

    public async Task<MarketPrice?> FindByEanAsync(string ean, CancellationToken ct)
    {
        using var j = await Http.GetJsonAsync(_h, _t,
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
        var silpo = new Throttle(4, TimeSpan.FromMilliseconds(100));
        // Metro і Novus — один сайт zakaz.ua зі строгим обмеженням (при перевищенні блокує на ~1,5 хв),
        // тому до нього — ввічливо, приблизно один запит на секунду.
        var zakaz = new Throttle(1, TimeSpan.FromMilliseconds(1000));
        var clients = new List<IMarketClient>();
        if (s.IsEnabled(Chains.Silpo)) clients.Add(new SilpoClient(h, silpo, s.SilpoBranchId));
        if (s.IsEnabled(Chains.Metro)) clients.Add(new ZakazClient(h, zakaz, Chains.Metro, s.MetroStoreId));
        if (s.IsEnabled(Chains.Novus)) clients.Add(new ZakazClient(h, zakaz, Chains.Novus, s.NovusStoreId));
        // АТБ блокує прямі запити, тому збирається окремо у вбудованому браузері (AtbCrawler у програмі).
        return new MarketChecker(clients, s.Parallel);
    }

    /// <summary>Перевіряє товари; кожен знайдений результат одразу віддає в onFound.</summary>
    public async Task RunAsync(IReadOnlyList<string> eans, Action<MarketPrice> onFound,
        IProgress<(int done, int total)>? progress, CancellationToken ct)
    {
        // Кожна мережа перевіряється своїм темпом: швидка не чекає на повільну.
        // Прогрес — кількість виконаних перевірок (товар × мережа).
        var done = 0;
        var total = eans.Count * _clients.Count;
        await Task.WhenAll(_clients.Select(c => Parallel.ForEachAsync(eans,
            new ParallelOptions { MaxDegreeOfParallelism = _parallel, CancellationToken = ct },
            async (ean, token) =>
            {
                var p = await c.FindByEanAsync(ean, token);
                if (p is not null) onFound(p);
                progress?.Report((Interlocked.Increment(ref done), total));
            })));
    }
}
