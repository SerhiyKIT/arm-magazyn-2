using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

public enum SuggestionKind
{
    /// <summary>Ми дорожчі за мережі — пропонуємо знизити.</summary>
    WeAreHigher,
    /// <summary>Усі мережі дорожчі — можна підняти.</summary>
    CanRaise,
}

public sealed record PriceSuggestion(
    Product Product,
    IReadOnlyDictionary<string, MarketPrice> Market,
    decimal Average,
    decimal Suggested,
    SuggestionKind Kind,
    string Reason);

/// <summary>
/// Правило пропозиції ціни (з плану):
/// ставимо на BelowAverage ₴ нижче середньої ціни мереж, з копійками «,90»,
/// але не нижче закупки + MinMarkupPercent %.
/// Пропозиція з'являється лише тоді, коли нова ціна відрізняється від нашої хоча б на 0,50 ₴.
/// </summary>
public sealed class PriceAdvisor
{
    readonly decimal _minMarkup;
    readonly decimal _below;
    public const decimal MinChange = 0.5m;

    public PriceAdvisor(decimal minMarkupPercent = 10m, decimal belowAverage = 1m)
    { _minMarkup = minMarkupPercent; _below = belowAverage; }

    /// <summary>Найбільша ціна з копійками ,90 що не перевищує x (42,37 → 41,90; 42,95 → 42,90).</summary>
    public static decimal Round90(decimal x)
    {
        var r = Math.Floor(x - 0.9m) + 0.9m;
        return r < 0.9m ? Math.Round(x, 2) : r;
    }

    /// <summary>Мінімальна дозволена ціна: закупка + націнка, вгору до 10 копійок.</summary>
    public decimal Floor(Product p) => p.Cost <= 0 ? 0 : Math.Ceiling(p.Cost * (1 + _minMarkup / 100m) * 10m) / 10m;

    public PriceSuggestion? Suggest(Product p, IReadOnlyDictionary<string, MarketPrice> market)
    {
        if (p.Price <= 0 || p.ByWeight || market.Count == 0) return null;
        var prices = market.Values.Select(m => m.Price).ToList();
        var avg = Math.Round(prices.Average(), 2);
        var min = prices.Min();
        var max = prices.Max();

        var target = Math.Max(Round90(avg - _below), Floor(p));
        if (Math.Abs(target - p.Price) < MinChange) return null;

        var few = market.Count == 1 ? " (знайдено лише в 1 мережі)" : "";
        if (market.Keys.All(Chains.ByName)) few += " · знайдено лише за назвою, перевірте товар";
        if (target < p.Price)
        {
            var why = p.Price > max ? "Дорожче за всі мережі" : "Дорожче за середню ціну мереж";
            if (target == Floor(p) && target > Round90(avg - _below)) why += " · нижче не можна: закупка + " + _minMarkup + "%";
            return new PriceSuggestion(p, market, avg, target, SuggestionKind.WeAreHigher, why + few);
        }
        // Підняти пропонуємо лише якщо ми дешевші за всі знайдені мережі,
        // і не вище за найдешевшу з них.
        if (p.Price >= min) return null;
        target = Math.Min(target, Round90(min));
        if (target - p.Price < MinChange) return null;
        return new PriceSuggestion(p, market, avg, target, SuggestionKind.CanRaise, "Можна підняти: всі мережі дорожчі" + few);
    }

    public List<PriceSuggestion> SuggestAll(IEnumerable<Product> products, IEnumerable<MarketPrice> market)
    {
        var byCode = market.GroupBy(m => Ean.Normalize(m.Code))
            .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, MarketPrice>)g.ToDictionary(m => m.Chain));
        var list = new List<PriceSuggestion>();
        foreach (var p in products)
            if (byCode.TryGetValue(Ean.Normalize(p.Code), out var m) && Suggest(p, m) is { } s)
                list.Add(s);
        return list;
    }
}
