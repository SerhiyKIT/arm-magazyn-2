namespace ArmHelper.Core.Services;

/// <summary>Накладна, для якої програма вже створювала файл .UPM.</summary>
public sealed record MadeInvoice(string? Supplier, string? Number, DateOnly? Date, decimal? Total, string File, DateTime MadeAt);

/// <summary>Захист від повторного приходу: друга накладна з тим самим номером подвоїла б залишки.</summary>
public static class InvoiceHistory
{
    /// <summary>Остання схожа накладна або null. Краще зайвий раз перепитати, ніж пропустити повтор.</summary>
    public static MadeInvoice? FindRepeat(Invoice i, IEnumerable<MadeInvoice> made) =>
        made.Where(m => IsSame(i, m)).MaxBy(m => m.MadeAt);

    static bool IsSame(Invoice i, MadeInvoice m)
    {
        string a = InvoiceMatcher.Norm(i.Supplier), b = InvoiceMatcher.Norm(m.Supplier);
        // Назву постачальника могли прочитати інакше, тож той самий підсумок теж вказує на повтор.
        var sameTotal = i.Total is not null && i.Total == m.Total;
        var close = a.Length == 0 || b.Length == 0 || a == b || sameTotal;
        string x = InvoiceMatcher.Norm(i.Number), y = InvoiceMatcher.Norm(m.Number);
        if (x.Length > 0 && x == y) return close;
        // Літери в номері з фото читаються ненадійно: ШТ000123 і WT000123.
        string dx = Digits(x), dy = Digits(y);
        if (dx.Length >= 3 && dx == dy) return sameTotal;
        return (x.Length == 0 || y.Length == 0) && sameTotal && i.Date is not null && i.Date == m.Date;
    }

    static string Digits(string s) => string.Concat(s.Where(char.IsAsciiDigit)).TrimStart('0');
}
