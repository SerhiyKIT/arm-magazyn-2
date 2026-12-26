using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ArmHelper.Core.Services;

/// <summary>Товар з каталогу мережі без штрихкоду (АТБ): назва, ціна, посилання.</summary>
public sealed record CatalogItem(string Title, decimal Price, string Url, bool ByWeight);

/// <summary>
/// Зіставлення товарів за назвою, коли мережа не показує штрихкод (АТБ).
/// Правила обережні: краще не знайти, ніж показати ціну чужого товару.
///  - фасування (0,5 л, 400 г, 10 шт) має збігатися, якщо воно є в обох назвах;
///  - слова порівнюються «за звучанням» (Кока-кола = Coca-Cola), скорочення — за початком слова;
///  - потрібно щонайменше два спільні слова і висока схожість;
///  - якщо два різні кандидати майже однаково схожі, товар пропускаємо.
/// </summary>
public static partial class NameMatcher
{
    public const double MinScore = 0.6;

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(кг|г|гр|мл|л|шт|kg|g|ml|l)(?![\p{L}])", RegexOptions.IgnoreCase)]
    private static partial Regex SizeRx();
    [GeneratedRegex(@"[\p{L}]+")] private static partial Regex WordRx();

    static readonly HashSet<string> Stop = new()
    {
        "та", "і", "й", "з", "із", "зі", "в", "у", "на", "для", "без", "по", "до", "от", "и", "с", "со", "в/у",
        "уп", "упак", "пак", "пакет", "шт", "кг", "г", "гр", "мл", "л", "тм", "ск", "скл", "скло", "пет", "жб",
        "акція", "акция", "знижка", "скидка", "новинка",
    };

    /// <summary>Фасування в єдиних одиницях: мл для рідин, г для ваги, шт.</summary>
    public static (decimal amount, string unit)? Size(string name)
    {
        var m = SizeRx().Matches(name).LastOrDefault();
        if (m is null) return null;
        if (!decimal.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var v)) return null;
        return m.Groups[2].Value.ToLowerInvariant() switch
        {
            "кг" or "kg" => (v * 1000, "g"),
            "г" or "гр" or "g" => (v, "g"),
            "л" or "l" => (v * 1000, "ml"),
            "мл" or "ml" => (v, "ml"),
            _ => (v, "pcs"),
        };
    }

    static readonly Dictionary<char, string> Translit = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['ґ'] = "g", ['д'] = "d", ['е'] = "e", ['є'] = "e", ['ё'] = "e",
        ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['і'] = "i", ['ї'] = "i", ['й'] = "i", ['к'] = "k", ['л'] = "l", ['м'] = "m",
        ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "h",
        ['ц'] = "c", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sh", ['ь'] = "", ['ъ'] = "", ['ы'] = "i", ['э'] = "e", ['ю'] = "u", ['я'] = "a",
    };

    /// <summary>«Скелет» слова латиницею: Кока = Coca, сильногазований = silnogazovanii.</summary>
    public static string Skeleton(string word)
    {
        var sb = new StringBuilder();
        foreach (var ch in word.ToLowerInvariant())
            sb.Append(Translit.TryGetValue(ch, out var t) ? t : ch.ToString());
        var s = sb.ToString().Replace("ph", "f").Replace('c', 'k').Replace('y', 'i').Replace('w', 'v').Replace('q', 'k').Replace('x', 'h');
        var o = new StringBuilder();
        foreach (var ch in s) if (o.Length == 0 || o[^1] != ch) o.Append(ch);
        return o.ToString();
    }

    public static string[] Tokens(string name) =>
        WordRx().Matches(name.ToLowerInvariant()).Select(m => m.Value)
            .Where(w => w.Length >= 2 && !Stop.Contains(w))
            .Select(Skeleton).Where(w => w.Length >= 2).Distinct().ToArray();

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*%")] private static partial Regex PercentRx();
    [GeneratedRegex(@"(\d+)\s*(?:шт\.?\s*)?[xх×*]\s*\d+(?:[.,]\d+)?\s*(?:кг|г|гр|мл|л|kg|g|ml|l)(?![\p{L}])", RegexOptions.IgnoreCase)]
    private static partial Regex PackRx();

    /// <summary>Відсотки в назві (жирність, міцність): 2,5% і 2.5% однакові.</summary>
    public static HashSet<decimal> Percents(string name) =>
        PercentRx().Matches(name)
            .Select(m => decimal.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : -1)
            .Where(v => v >= 0).ToHashSet();

    /// <summary>Кількість у наборі: «4х0,5 л» → 4, звичайний товар → 1.</summary>
    public static int Pack(string name) =>
        PackRx().Match(name) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var n) && n > 1 ? n : 1;

    [GeneratedRegex(@"\bпив[оа]\b")] private static partial Regex BeerRx();
    [GeneratedRegex(@"\bвин[оа]\b|ігрист|игрист|шампан")] private static partial Regex WineRx();
    [GeneratedRegex(@"негаз|без газ|б/газ")] private static partial Regex StillRx();
    [GeneratedRegex(@"газован|газирован|сильногаз|слабогаз|с/\s?газ|сл/газ")] private static partial Regex GasRx();
    [GeneratedRegex(@"\b(біл|бел|черв|красн|рож|роз)")] private static partial Regex ColorRx();
    [GeneratedRegex(@"(напівс|полус|н/с|п/с)(ол|лад|ух)|\b(сух|солодк|сладк)")] private static partial Regex SweetRx();

    /// <summary>
    /// Ознаки, які роблять товари різними, навіть коли решта назви однакова: газ, безалкогольне пиво,
    /// колір і солодкість вина. null — у назві не вказано.
    /// </summary>
    static (string? gas, bool? alcoholFree, string? color, string? sweet) Traits(string name)
    {
        var n = name.ToLowerInvariant();
        var wine = WineRx().IsMatch(n);
        return (StillRx().IsMatch(n) ? "still" : GasRx().IsMatch(n) ? "gas" : null,
            BeerRx().IsMatch(n) ? n.Contains("безалк") : null,
            wine && ColorRx().Match(n) is { Success: true } c ? c.Value[0] switch { 'б' => "white", 'р' => "rose", _ => "red" } : null,
            wine && SweetRx().Match(n) is { Success: true } s
                ? (s.Groups[1].Success ? "semi-" : "") + ((s.Groups[1].Success ? s.Groups[2] : s.Groups[3]).Value.EndsWith("ух") ? "dry" : "sweet") : null);
    }

    static bool Conflict((string?, bool?, string?, string?) a, (string?, bool?, string?, string?) b)
    {
        static bool Differ(object? x, object? y) => x is not null && y is not null && !x.Equals(y);
        return Differ(a.Item1, b.Item1) || Differ(a.Item2, b.Item2) || Differ(a.Item3, b.Item3) || Differ(a.Item4, b.Item4);
    }

    static bool Same(string a, string b) =>
        a == b || (a.Length >= 4 && b.Length >= 4 && (a.StartsWith(b) || b.StartsWith(a)));

    /// <summary>Розібрана назва: слова, фасування, відсотки, кількість у наборі.</summary>
    sealed record Parsed(string[] Tokens, (decimal, string)? Size, HashSet<decimal> Percents, int Pack,
        (string?, bool?, string?, string?) Traits)
    {
        public static Parsed Of(string name) => new(NameMatcher.Tokens(name), NameMatcher.Size(name), NameMatcher.Percents(name), NameMatcher.Pack(name), NameMatcher.Traits(name));
    }

    /// <summary>Схожість двох назв від 0 до 1 (усі слова однаково важливі).</summary>
    public static double Score(string ours, string theirs) => Score(Parsed.Of(ours), Parsed.Of(theirs), _ => 1.0, double.MaxValue);

    /// <summary>
    /// 0, якщо товари точно різні: фасування немає в одній з назв або воно різне, різні відсотки
    /// (жирність, міцність) чи різна кількість у наборі, менше двох спільних слів, або в кожній назві
    /// є своє рідкісне слово, якого немає в іншій (різні марки чи смаки: «Щедро» і «Оліс», «до картоплі» і «до м'яса»).
    /// Інакше — зважена схожість: рідкісні слова (марка, смак) важать більше за часті («напій», «молоко»).
    /// </summary>
    static double Score(Parsed a, Parsed b, Func<string, double> weight, double rare)
    {
        bool OwnRare(Parsed x, Parsed y) => x.Tokens.Any(t => t.Length >= 3 && weight(t) >= rare && !y.Tokens.Any(u => Same(t, u)));
        if (a.Size is not null && a.Size == b.Size && OwnRare(a, b) && OwnRare(b, a)) return 0;
        if (a.Size is null || b.Size is null || a.Size != b.Size) return 0;
        if (a.Pack != b.Pack || Conflict(a.Traits, b.Traits)) return 0;
        if (a.Percents.Count > 0 && b.Percents.Count > 0 && !a.Percents.Overlaps(b.Percents)) return 0;
        if (a.Tokens.Length == 0 || b.Tokens.Length == 0) return 0;
        double matched = 0, total = 0;
        var common = 0;
        foreach (var x in a.Tokens)
        {
            var w = weight(x); total += w;
            if (b.Tokens.Any(y => Same(x, y))) { matched += w; common++; }
        }
        foreach (var y in b.Tokens)
        {
            var w = weight(y); total += w;
            if (a.Tokens.Any(x => Same(x, y))) matched += w;
        }
        return common < 2 ? 0 : matched / total;
    }

    /// <summary>Знаходить у каталозі мережі наші товари (крім вагових) і повертає їхні ціни.</summary>
    public static List<Models.MarketPrice> MatchAll(IEnumerable<Models.Product> products, IEnumerable<CatalogItem> catalog,
        string chain, DateTime checkedAt)
    {
        var index = new Index(catalog);
        var list = new List<Models.MarketPrice>();
        if (index.Count == 0) return list;
        foreach (var p in products)
        {
            if (p.ByWeight || p.Price <= 0) continue;
            if (index.Find(p.Name) is { } m)
                list.Add(new Models.MarketPrice(p.Code, chain, "Знайдено за назвою: " + m.item.Title, m.item.Price, m.item.Url, checkedAt));
        }
        return list;
    }

    /// <summary>
    /// Власні марки мереж («Розумний вибір», «Своя лінія», Attuale, De Luxe в АТБ; «Премія», «Повна Чаша», «Зірковий вибір» у Форі). Такий товар
    /// є лише в мережі, тому порівнюємо з ним тільки якщо в нашій назві стоїть та сама марка.
    /// </summary>
    static readonly string[][] OwnLabels =
        new[] { "розумний вибір", "своя лінія", "attuale", "de luxe", "твій вибір", "премія", "повна чаша", "зірковий вибір" }.Select(Tokens).ToArray();

    static bool Has(Parsed p, string[] label) => label.All(t => p.Tokens.Any(u => Same(t, u)));

    static bool OwnLabelMismatch(Parsed ours, Parsed theirs) =>
        OwnLabels.Any(l => Has(theirs, l) && !Has(ours, l));

    /// <summary>Індекс каталогу мережі для швидкого пошуку кандидатів.</summary>
    public sealed class Index
    {
        readonly List<(CatalogItem item, Parsed parsed)> _items = new();
        readonly Dictionary<string, List<int>> _byPrefix = new();
        // Скільки товарів каталогу містять кожне слово (згруповано за початком слова).
        readonly Dictionary<string, Dictionary<string, int>> _df = new();
        readonly Dictionary<string, double> _weights = new();
        readonly double _rare;

        /// <summary>Слово вважається рідкісним (марка, смак), якщо трапляється не більше ніж у стількох товарах каталогу.</summary>
        public const int RareCount = 12;

        public Index(IEnumerable<CatalogItem> items)
        {
            foreach (var it in items.Where(i => !i.ByWeight && i.Price > 0))
            {
                var p = Parsed.Of(it.Title);
                _items.Add((it, p));
                foreach (var t in p.Tokens)
                {
                    var k = Key(t);
                    (_byPrefix.TryGetValue(k, out var l) ? l : _byPrefix[k] = new()).Add(_items.Count - 1);
                    var d = _df.TryGetValue(k, out var dd) ? dd : _df[k] = new();
                    d[t] = d.GetValueOrDefault(t) + 1;
                }
            }
            // У малому каталозі кожне слово «рідкісне», тож правило про різні марки там не діє.
            _rare = _items.Count >= 500 ? W(RareCount) : double.MaxValue;
        }

        static string Key(string token) => token.Length > 4 ? token[..4] : token;

        double W(int df) => Math.Log((_items.Count + 1.0) / (df + 1.0)) + 0.5;

        /// <summary>Вага слова: що рідше воно трапляється в каталозі, то важливіше (слова, яких у каталозі немає, — найважливіші).</summary>
        double Weight(string token)
        {
            if (_weights.TryGetValue(token, out var w)) return w;
            var df = _df.TryGetValue(Key(token), out var d) ? d.Where(kv => Same(token, kv.Key)).Sum(kv => kv.Value) : 0;
            return _weights[token] = W(df);
        }

        public int Count => _items.Count;

        /// <summary>Найкращий збіг або null, якщо впевненості немає.</summary>
        public (CatalogItem item, double score)? Find(string name)
        {
            var p = Parsed.Of(name);
            if (p.Size is null) return null;
            var candidates = p.Tokens.Select(Key).Distinct()
                .SelectMany(k => _byPrefix.TryGetValue(k, out var l) ? l : Enumerable.Empty<int>())
                .Distinct();
            var scored = candidates
                .Where(i => !OwnLabelMismatch(p, _items[i].parsed))
                .Select(i => (i, s: Score(p, _items[i].parsed, Weight, _rare)))
                .Where(x => x.s >= MinScore).OrderByDescending(x => x.s).Take(2).ToList();
            if (scored.Count == 0) return null;
            var best = _items[scored[0].i].item;
            if (scored.Count > 1 && scored[0].s - scored[1].s < 0.05 && _items[scored[1].i].item.Price != best.Price)
                return null; // два різні товари однаково схожі — не вгадуємо
            return (best, scored[0].s);
        }
    }
}
