using System.Text;
using System.Text.Json;

namespace ArmHelper.Core.Services;

/// <summary>
/// Каталог Фори з відкритого API сайту fora.ua. За штрихкодом він не шукає, тому збираємо весь каталог
/// (~10 тис. товарів, ~120 запитів) і зіставляємо з нашими товарами за назвою (<see cref="NameMatcher"/>).
/// </summary>
public static class ForaCatalog
{
    const string Api = "https://api.catalog.ecom.fora.ua/api/2.0/exec/EcomCatalogGlobal";
    const int PageSize = 100;

    /// <summary>Після зупинки повертає все, що встигли зібрати (complete = false).</summary>
    public static async Task<(List<CatalogItem> items, bool complete)> LoadAsync(int filialId,
        IProgress<(int done, int total)>? progress, CancellationToken ct)
    {
        using var h = Http.Create();
        var throttle = new Throttle(2, TimeSpan.FromMilliseconds(250));
        var items = new Dictionary<string, CatalogItem>();
        var complete = true;
        try
        {
            var categories = await CategoriesAsync(h, throttle, filialId, ct);
            if (categories.Count == 0) throw new InvalidOperationException("сайт Фори не віддав каталог");
            var pages = categories.SelectMany(c => Enumerable.Range(0, (c.count + PageSize - 1) / PageSize).Select(p => (c.id, from: p * PageSize + 1))).ToList();
            var done = 0;
            await Parallel.ForEachAsync(pages, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = ct }, async (page, token) =>
            {
                using var j = await PostAsync(h, throttle, "GetSimpleCatalogItems",
                    new { categoryId = page.id, filialId, deliveryType = 2, From = page.from, To = page.from + PageSize - 1 }, token);
                lock (items)
                {
                    if (j is null) complete = false;
                    else foreach (var i in Parse(j.RootElement)) items[i.Url] = i;
                    progress?.Report((++done, pages.Count));
                }
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { complete = false; }
        return (items.Values.ToList(), complete);
    }

    static async Task<List<(int id, int count)>> CategoriesAsync(HttpClient h, Throttle t, int filialId, CancellationToken ct)
    {
        using var j = await PostAsync(h, t, "GetCategories", new { filialId, deliveryType = 2 }, ct);
        if (j is null || !j.RootElement.TryGetProperty("tree", out var tree) || tree.ValueKind != JsonValueKind.Array) return new();
        // Товари верхньої категорії містять і товари всіх її підкатегорій.
        return tree.EnumerateArray()
            .Where(c => c.Num("parentId") is null && c.Num("id") is not null)
            .Select(c => ((int)c.Num("id")!, (int)(c.Num("itemsCount") ?? 0))).ToList();
    }

    public static List<CatalogItem> Parse(JsonElement root)
    {
        var list = new List<CatalogItem>();
        if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return list;
        foreach (var i in items.EnumerateArray())
        {
            if (i.Num("price") is not { } price || price <= 0 || i.Str("slug") is not { Length: > 0 } slug) continue;
            list.Add(new CatalogItem($"{i.Str("name")} {i.Str("unit")}".Trim(), Math.Round(price, 2), "https://fora.ua/product/" + slug,
                i.TryGetProperty("isWeightedProduct", out var w) && w.ValueKind == JsonValueKind.True));
        }
        return list;
    }

    static Task<JsonDocument?> PostAsync(HttpClient h, Throttle t, string method, object data, CancellationToken ct) =>
        Http.SendJsonAsync(h, t, () => new HttpRequestMessage(HttpMethod.Post, Api)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { method, data }), Encoding.UTF8, "application/json"),
        }, ct);
}
