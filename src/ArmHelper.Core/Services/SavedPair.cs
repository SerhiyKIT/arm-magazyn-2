namespace ArmHelper.Core.Services;

/// <summary>Один збережений ключ пари (див. <see cref="InvoiceMatcher.PairKeys"/>) і те, звідки він узявся.</summary>
public sealed record PairRow(string Key, string ArmCode, string? Supplier, string? Name, DateTime? SavedAt);

/// <summary>
/// Запам'ятована пара для списку: усе, що в цього постачальника програма вважає одним товаром ARM.
/// Ключі зібрано разом, щоб після видалення пара не поверталася через інший ключ, напр. стару назву.
/// </summary>
public sealed record SavedPair(string? Supplier, IReadOnlyList<string> Names, string ArmCode, DateTime? SavedAt, IReadOnlyList<PairRow> Rows)
{
    public static List<SavedPair> Group(IReadOnlyList<PairRow> rows)
    {
        var groups = new Dictionary<(string supplier, string code), List<PairRow>>();
        // Штрихкод зі старої бази постачальника не має, тому шукає собі групу останнім.
        foreach (var row in rows.OrderBy(r => IsBareBarcode(r) ? 1 : 0))
        {
            var id = (SupplierKey(row), row.ArmCode);
            if (IsBareBarcode(row) && groups.Keys.FirstOrDefault(k => k.code == row.ArmCode) is { code: not null } same) id = same;
            if (!groups.TryGetValue(id, out var list)) groups[id] = list = new();
            list.Add(row);
        }
        return groups.Select(g => Make(g.Key.supplier, g.Key.code, g.Value)).OrderByDescending(p => p.SavedAt).ToList();
    }

    static SavedPair Make(string supplierKey, string code, List<PairRow> rows)
    {
        var newest = rows.OrderByDescending(r => r.SavedAt).First();
        var supplier = newest.Supplier ?? (supplierKey.Length > 0 ? supplierKey : null);
        var names = rows.OrderByDescending(r => r.SavedAt).Select(r => r.Name).OfType<string>()
            .Concat(rows.Where(r => r.Name is null && r.Key.StartsWith("n:")).Select(r => Parts(r.Key).rest))
            .Where(n => n.Length > 0).DistinctBy(InvoiceMatcher.Norm).ToList();
        if (names.Count == 0) names = rows.Select(r => (r.Key[0] == 'b' ? "штрихкод " : "код ") + Parts(r.Key).rest).ToList();
        return new SavedPair(supplier, names, code, newest.SavedAt, rows);
    }

    static bool IsBareBarcode(PairRow r) => r.SavedAt is null && r.Key.StartsWith("b:");

    static string SupplierKey(PairRow r) => r.Key.StartsWith("b:") ? InvoiceMatcher.Norm(r.Supplier) : Parts(r.Key).supplier;

    /// <summary>«c:постачальник:код», «n:постачальник:назва», «b:штрихкод». У постачальнику двокрапки не буває: її прибирає Norm.</summary>
    static (string supplier, string rest) Parts(string key)
    {
        var p = key.Split(':', 3);
        return p.Length == 3 ? (p[1], p[2]) : ("", p[^1]);
    }
}
