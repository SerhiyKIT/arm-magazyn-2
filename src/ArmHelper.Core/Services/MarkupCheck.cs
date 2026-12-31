using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

/// <summary>Товар, у якого після приходу націнка впаде. Націнка у відсотках від закупки.</summary>
public sealed record MarkupDrop(Product Product, decimal NewCost, decimal? OldMarkup, decimal NewMarkup, decimal SuggestedPrice);

/// <summary>
/// Прихід не змінює ціну продажу, тож дорожча закупка непомітно з'їдає націнку.
/// Показуємо товари, де вона нижча за мінімальну або впала щонайменше на <see cref="Fall"/> пунктів.
/// </summary>
public static class MarkupCheck
{
    public const decimal Fall = 5m;

    public static List<MarkupDrop> Find(IEnumerable<(Product product, decimal cost)> lines, decimal minMarkup)
    {
        var list = new List<MarkupDrop>();
        // Якщо товар у накладній двічі, рахуємо за дорожчою закупкою.
        foreach (var g in lines.Where(l => l.cost > 0 && l.product.Price > 0).GroupBy(l => l.product.Code))
        {
            var (p, cost) = g.MaxBy(l => l.cost);
            var now = Markup(p.Price, cost);
            decimal? old = p.Cost > 0 ? Markup(p.Price, p.Cost) : null;
            if (now >= minMarkup && !(old - now >= Fall)) continue;
            // Повертаємо колишню націнку, але не нижчу за мінімальну.
            var target = Math.Max(old ?? minMarkup, minMarkup);
            var price = PriceFor(cost, target);
            if (price > p.Price) list.Add(new(p, cost, old, now, price));
        }
        return list.OrderBy(d => d.NewMarkup).ToList();
    }

    /// <summary>Ціна продажу з такою націнкою, округлена вгору до 10 копійок.</summary>
    public static decimal PriceFor(decimal cost, decimal markup) => Math.Ceiling(cost * (1 + markup / 100m) * 10m) / 10m;

    static decimal Markup(decimal price, decimal cost) => (price / cost - 1) * 100;
}
