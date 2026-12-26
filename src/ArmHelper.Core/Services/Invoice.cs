using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

/// <summary>Рядок накладної постачальника. Ціни продажу тут немає навмисно: накладна її не змінює.</summary>
public sealed record InvoiceLine(
    string SupplierName,
    string? SupplierCode,   // код товару в постачальника, напр. 7178
    string? Barcode,
    string? Unit,
    decimal? Quantity,
    decimal? Cost,          // закупка за одиницю
    decimal? Sum,           // сума з паперу, для звірки
    string? ArmCode,        // товар ARM, вибраний у додатку
    bool MatchConfirmed);   // чи підтвердила його людина

public sealed record Invoice(string? Supplier, string? Number, DateOnly? Date, decimal? Total, IReadOnlyList<InvoiceLine> Lines);

/// <summary>Файл «arm-invoice» версії 1 з Android-додатка «Накладні».</summary>
public static class InvoiceFile
{
    public const string Format = "arm-invoice";
    public const int Version = 1;

    public static Invoice Load(string path) => Parse(File.ReadAllText(path));

    public static Invoice Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { throw new InvalidDataException("Файл не читається. Потрібен файл JSON з додатка «Накладні»."); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "format") != Format)
                throw new InvalidDataException("Це не файл накладної з додатка «Накладні».");
            if (Number(root, "version") != Version)
                throw new InvalidDataException("Файл зроблено іншою версією додатка «Накладні». Оновіть програму.");
            if (!root.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array || lines.GetArrayLength() == 0)
                throw new InvalidDataException("У накладній немає жодного рядка.");

            return new Invoice(Text(root, "supplier"), Text(root, "number"),
                DateOnly.TryParseExact(Text(root, "date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
                Number(root, "total"),
                lines.EnumerateArray().Select(Line).ToList());
        }
    }

    static InvoiceLine Line(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Файл накладної пошкоджено.");
        return new InvoiceLine(Text(e, "supplierName") ?? "", Text(e, "supplierCode"), Text(e, "barcode"), Text(e, "unit"),
            Number(e, "quantity"), Number(e, "cost"), Number(e, "sum"), Text(e, "armCode"),
            e.TryGetProperty("matchConfirmed", out var c) && c.ValueKind == JsonValueKind.True);
    }

    static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()?.Trim() is { Length: > 0 } s ? s : null;

    static decimal? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) ? d : null;
}

/// <summary>Перевірки, які ловлять помилки розпізнавання (ті самі, що в Android-додатку).</summary>
public static class InvoiceChecks
{
    public static List<string> Problems(InvoiceLine l)
    {
        var list = new List<string>();
        if (l.Quantity is not > 0) list.Add("немає кількості");
        if (l.Cost is null or < 0) list.Add("немає ціни закупки");
        // Постачальники округлюють ціну до копійки, тож сума може трохи відрізнятися.
        if (l is { Quantity: > 0 and var q, Cost: >= 0 and var c, Sum: { } s } && Math.Abs(Money(q * c) - s) > Math.Max(0.02m, q * 0.005m))
            list.Add($"кількість × ціна = {Money(q * c):0.00}, а в накладній {s:0.00}");
        return list;
    }

    public static decimal? LineSum(InvoiceLine l) => l.Sum ?? (l.Quantity * l.Cost is { } x ? Money(x) : null);

    /// <summary>Сума рядків мінус підсумок накладної; null, якщо підсумку немає.</summary>
    public static decimal? TotalDifference(Invoice i) =>
        i.Total is { } t ? Money(i.Lines.Sum(l => LineSum(l) ?? 0) - t) : null;

    static decimal Money(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}

public enum MatchState
{
    /// <summary>Пару підтвердила людина або штрихкод збігся точно.</summary>
    Confirmed,
    /// <summary>Програма пропонує товар, людина має перевірити.</summary>
    Check,
    /// <summary>Схожого товару в ARM не знайдено.</summary>
    Missing,
}

public sealed record InvoiceMatch(Product? Product, MatchState State, string Reason);

/// <summary>
/// Підбирає товар ARM для рядка накладної. Підтвердженими вважаються лише вибір людини
/// (у додатку або раніше в програмі) та точний штрихкод; схожа назва лишається пропозицією.
/// </summary>
public sealed partial class InvoiceMatcher
{
    /// <summary>Слабші збіги видно у списку варіантів, але самі вони не підставляються.</summary>
    const double MinScore = 0.62;
    const double NameShare = 0.7;

    readonly List<(Product product, string[] tokens)> _items;
    readonly Dictionary<string, Product> _byCode = new();
    readonly Dictionary<string, int> _frequency;

    public InvoiceMatcher(IEnumerable<Product> products)
    {
        _items = products.Where(p => p.Code.Length > 0).Select(p => (p, Tokens(p.Name))).ToList();
        foreach (var (p, _) in _items) _byCode.TryAdd(p.Code, p);
        _frequency = _items.SelectMany(i => i.tokens).GroupBy(Key).ToDictionary(g => g.Key, g => g.Count());
    }

    public Product? ByCode(string? code) => code is not null && _byCode.TryGetValue(code.Trim(), out var p) ? p : null;

    public InvoiceMatch Match(string? supplier, InvoiceLine line, IReadOnlyDictionary<string, string> remembered)
    {
        if (line.MatchConfirmed && line.ArmCode is not null)
            return ByCode(line.ArmCode) is { } chosen
                ? new(chosen, MatchState.Confirmed, "Вибрано в додатку")
                : new(null, MatchState.Missing, "Коду, вибраного в додатку, немає в цій копії ARM");

        foreach (var key in PairKeys(supplier, line))
            if (remembered.TryGetValue(key, out var code) && ByCode(code) is { } known)
                return new(known, MatchState.Confirmed, "Підтверджено раніше");

        if (Ean.IsValid(line.Barcode) && ByCode(line.Barcode) is { } exact)
            return new(exact, MatchState.Confirmed, "Збігся штрихкод");

        if (ByCode(line.ArmCode) is { } proposed)
            return new(proposed, MatchState.Check, "Запропоновано в додатку");

        return Suggest(line.SupplierName, line.Cost, 1).FirstOrDefault() is { product: not null, score: >= MinScore } best
            ? new(best.product, MatchState.Check, "Схожа назва")
            : new(null, MatchState.Missing, "Схожого товару не знайдено");
    }

    /// <summary>Ключі, за якими запам'ятовується пара. Код постачальника надійніший за назву, прочитану з фото.</summary>
    public static IEnumerable<string> PairKeys(string? supplier, InvoiceLine line)
    {
        var s = Norm(supplier);
        if (s.Length > 0 && line.SupplierCode is { Length: > 0 } c) yield return $"c:{s}:{c}";
        if (Ean.IsValid(line.Barcode)) yield return "b:" + line.Barcode;
        // Однакова назва в різних постачальників може означати різні товари.
        if (Norm(line.SupplierName) is { Length: > 0 } n) yield return $"n:{s}:{n}";
    }

    /// <summary>Найкращі варіанти за назвою і закупкою, найімовірніший перший.</summary>
    public List<(Product product, double score)> Suggest(string name, decimal? cost, int limit = 5)
    {
        var wanted = Tokens(name);
        if (wanted.Length == 0) return new();
        return _items.Select(i => (i.product, s: NameScore(wanted, i.tokens)))
            .Where(x => x.s >= 0.2)
            .Select(x => (x.product, score: NameShare * x.s + (1 - NameShare) * CostScore(cost, x.product.Cost)))
            .OrderByDescending(x => x.score).Take(limit).ToList();
    }

    /// <summary>Ручний пошук: кожне слово запиту має бути в назві або коді.</summary>
    public List<Product> Search(string query, int limit = 50)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return new();
        return _items.Select(i => i.product)
            .Where(p => words.All(w => p.Name.Contains(w, StringComparison.CurrentCultureIgnoreCase) || p.Code.Contains(w)))
            .OrderBy(p => p.Name.Length).Take(limit).ToList();
    }

    double Weight(string token) => Math.Log((_items.Count + 1.0) / (_frequency.GetValueOrDefault(Key(token)) + 1.0)) + 0.5;

    // Назви в ARM короткі, у накладній довгі, тож збіг слів ARM важливіший.
    double NameScore(string[] ours, string[] arm) => arm.Length == 0 ? 0 : 0.35 * Side(ours, arm) + 0.65 * Side(arm, ours);

    double Side(string[] x, string[] y)
    {
        double hit = 0, all = 0;
        foreach (var t in x)
        {
            var w = Weight(t); all += w;
            if (y.Any(u => Same(t, u))) hit += w;
        }
        return hit / all;
    }

    /// <summary>1, якщо закупка та сама; 0, якщо відрізняється більш ніж приблизно в півтора раза.</summary>
    static double CostScore(decimal? a, decimal b) =>
        a is not > 0 || b <= 0 ? 0 : Math.Max(0, 1 - 2.5 * Math.Abs(Math.Log((double)a.Value / (double)b)));

    static readonly HashSet<string> Stop = new()
    {
        "та", "із", "зі", "на", "для", "без", "по", "до", "от", "со", "кг", "гр", "мл", "шт", "уп", "тм",
        "ваговий", "вагова", "вагові", "розвісна", "короб",
    };

    [GeneratedRegex(@"\p{L}+")] private static partial Regex WordRx();
    [GeneratedRegex(@"[^\p{L}\p{N}]+")] private static partial Regex JunkRx();

    internal static string Norm(string? s) => JunkRx().Replace((s ?? "").ToLowerInvariant(), " ").Trim();

    static string[] Tokens(string name) => WordRx().Matches(name.ToLowerInvariant()).Select(m => m.Value)
        .Where(w => w.Length >= 3 && !Stop.Contains(w))
        .Select(NameMatcher.Skeleton).Where(w => w.Length >= 2).Distinct().ToArray();

    static string Key(string token) => token.Length > 5 ? token[..5] : token;

    /// <summary>Відмінкові закінчення не важливі: «креветка» = «креветки».</summary>
    static bool Same(string a, string b)
    {
        if (a == b) return true;
        var shorter = Math.Min(a.Length, b.Length);
        if (shorter < 4) return false;
        var common = 0;
        while (common < shorter && a[common] == b[common]) common++;
        return common >= 4 && common >= shorter - 2 && Math.Max(a.Length, b.Length) - common <= 3;
    }
}
