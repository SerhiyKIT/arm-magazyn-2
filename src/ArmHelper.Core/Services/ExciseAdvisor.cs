using System.Text.RegularExpressions;
using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

/// <summary>Коди УКТ ЗЕД і позначки акцизу з бази ARM.</summary>
public sealed class ExciseData
{
    /// <summary>Код товару → код УКТ ЗЕД (таблиця Codes_to_codes).</summary>
    public Dictionary<string, string> Uktzed { get; } = new();
    /// <summary>Товари з позначкою акцизу (таблиця Main_etax).</summary>
    public HashSet<string> Etax { get; } = new();
}

public enum ExciseIssue { NoCode, WrongCode, BadFormat }

public sealed record ExciseSuggestion(
    Product Product, string Group, string Current, string Suggested, bool Etax, ExciseIssue Issue, string Reason);

/// <summary>
/// Пошук акцизних товарів (алкоголь, тютюн) без коду УКТ ЗЕД або з кодом не тієї групи.
/// Пропонований код — найчастіший код для такої самої групи товарів у вашій же базі ARM.
/// </summary>
public static class ExciseAdvisor
{
    sealed record Group(string Title, string[] Prefixes, Regex Match);

    static Regex R(string p) => new(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    static readonly Group[] Groups =
    {
        new("Пиво", new[] { "2203" }, R(@"(?<!\p{L})(пив[оа]|beer|лагер|lager)(?!\p{L})")),
        new("Вермут", new[] { "2205" }, R(@"(?<!\p{L})(вермут\p{L}*|мартіні|martini)(?!\p{L})")),
        new("Вино", new[] { "2204" }, R(@"(?<!\p{L})(вин[оа]|вине|шампанськ\p{L}*|шампанск\p{L}*|ігрист\p{L}*|игрист\p{L}*|просекко|prosecco)(?!\p{L})")),
        new("Сидр, слабоалкогольні", new[] { "2206", "2208" }, R(@"(?<!\p{L})(сидр\p{L}*|медовух\p{L}*|слабоалког\p{L}*)(?!\p{L})")),
        new("Міцний алкоголь", new[] { "2208" }, R(@"(?<!\p{L})(горілк\p{L}*|водк\p{L}*|коньяк\p{L}*|коняк\p{L}*|бренді|бренди|brandy|віскі|виски|whisk\p{L}*|ром|rum|джин|gin|текіл\p{L}*|текил\p{L}*|tequila|лікер\p{L}*|ликер\p{L}*|настоянк\p{L}*|настойк\p{L}*|наливк\p{L}*|самогон\p{L}*)(?!\p{L})")),
        new("Тютюн", new[] { "2402", "2403", "2404" }, R(@"(?<!\p{L})(цигарк\p{L}*|сигарет\p{L}*|тютюн\p{L}*|табак\p{L}*|heets|terea|стіки|стики)(?!\p{L})")),
    };

    static readonly Regex NonAlcohol = R(@"безалког|без алког|non.?alcohol|0[.,]0\s*%|(?<![\d.,])0\s*%");
    static readonly Regex Can = R(@"ж/?б|бан(ка|ці)|\bcan\b");
    static readonly Regex CodeFormat = new(@"^\d{10}$", RegexOptions.Compiled);

    /// <summary>До якої акцизної групи належить товар за назвою (null — не акцизний).</summary>
    public static string? GroupOf(string name)
    {
        if (NonAlcohol.IsMatch(name)) return null;
        return Groups.FirstOrDefault(g => g.Match.IsMatch(name))?.Title;
    }

    static string Key(string group, string name) =>
        group == "Пиво" ? group + (Can.IsMatch(name) ? "|банка" : "|пляшка") : group;

    public static List<ExciseSuggestion> CheckAll(IReadOnlyList<Product> products, ExciseData data)
    {
        // Найчастіший правильний код для кожної групи — з товарів, де код уже стоїть.
        var popular = products
            .Select(p => (p, g: GroupOf(p.Name)))
            .Where(x => x.g is not null && data.Uktzed.TryGetValue(x.p.Code, out var c) && Fits(x.g, c))
            .GroupBy(x => Key(x.g!, x.p.Name))
            .ToDictionary(g => g.Key, g => g.GroupBy(x => data.Uktzed[x.p.Code])
                .OrderByDescending(c => c.Count()).First().Key);

        var list = new List<ExciseSuggestion>();
        foreach (var p in products)
        {
            var g = GroupOf(p.Name);
            if (g is null) continue;
            var etax = data.Etax.Contains(p.Code);
            popular.TryGetValue(Key(g, p.Name), out var suggest);
            suggest ??= popular.GetValueOrDefault(g + "|пляшка") ?? "";
            var hint = suggest == "" ? " — вкажіть код вручну" : " — перевірте запропонований код";

            if (!data.Uktzed.TryGetValue(p.Code, out var cur) || string.IsNullOrWhiteSpace(cur))
                list.Add(new(p, g, "—", suggest, etax, ExciseIssue.NoCode, $"Немає коду ({g.ToLowerInvariant()}){hint}"));
            else if (!CodeFormat.IsMatch(cur.Trim()))
                list.Add(new(p, g, cur, suggest, etax, ExciseIssue.BadFormat, "Код має бути з 10 цифр" + hint));
            else if (!Fits(g, cur))
                list.Add(new(p, g, cur, suggest, etax, ExciseIssue.WrongCode, $"Код не з групи «{g}»" + hint));
        }
        return list.OrderBy(x => x.Issue).ThenBy(x => x.Product.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static bool Fits(string group, string code) =>
        Groups.First(g => g.Title == group).Prefixes.Any(code.Trim().StartsWith);

    /// <summary>Код для показу: 2203 00 01 00.</summary>
    public static string Pretty(string code) =>
        CodeFormat.IsMatch(code) ? $"{code[..4]} {code[4..6]} {code[6..8]} {code[8..]}" : code;
}
