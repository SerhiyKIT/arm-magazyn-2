namespace ArmHelper.Core.Services;

/// <summary>Товар з накладної, якого ще немає в ARM: що вписати в нову картку.</summary>
/// <param name="Barcode">Лише справжній штрихкод; порожньо, якщо в накладній його немає.</param>
/// <param name="MinPrice">Найнижча ціна продажу за мінімальною націнкою; null, якщо закупки не видно.</param>
public sealed record NewItem(string Name, string Barcode, string Unit, decimal? Cost, decimal? MinPrice);

/// <summary>Список карток, які людина має завести в ARM, перш ніж вносити накладну.</summary>
public static class NewItems
{
    public static List<NewItem> List(IEnumerable<InvoiceLine> lines, decimal minMarkup) =>
        // Той самий товар двома рядками це одна картка; ціну рахуємо за дорожчою закупкою.
        lines.GroupBy(l => Ean.IsValid(l.Barcode) ? "b:" + l.Barcode : $"n:{InvoiceMatcher.Norm(l.SupplierName)}:{l.SupplierCode}")
            .Select(g =>
            {
                var l = g.MaxBy(x => x.Cost ?? 0)!;
                return new NewItem(l.SupplierName, Ean.IsValid(l.Barcode) ? l.Barcode! : "", l.Unit ?? "", l.Cost,
                    l.Cost > 0 ? MarkupCheck.PriceFor(l.Cost.Value, minMarkup) : null);
            }).ToList();
}
