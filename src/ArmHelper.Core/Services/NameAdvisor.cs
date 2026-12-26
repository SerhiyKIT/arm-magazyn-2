using System.Text.RegularExpressions;
using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

[Flags]
public enum NameIssue
{
    None = 0,
    Caps = 1,        // ВЕЛИКІ ЛІТЕРИ
    Junk = 2,        // зайві знаки та пробіли
    Units = 4,       // одиниці виміру записані по-різному
    Russian = 8,     // російські літери/слова
    CodeInName = 16, // штрихкод чи код УКТ ЗЕД у назві
    LeadingMark = 32,// знак на початку назви (-, *, ^ …)
    FromChain = 64,  // коротка, неінформативна чи не українською — є краща назва з мережі
}

public sealed record NameSuggestion(Product Product, string Suggested, NameIssue Issues, string Reason);

/// <summary>
/// Перевірка назв товарів за простими правилами (без ШІ).
/// Пропозиція — назва після всіх виправлень; товари з російськими словами лише позначаються,
/// бо переклад потребує ШІ або людини.
/// </summary>
public static partial class NameAdvisor
{
    [GeneratedRegex(@"[ыэъёЫЭЪЁ]")] private static partial Regex RussianLetters();
    [GeneratedRegex(@"^\s*\d{6,}\s*[/\\^|*-]*\s*\d{0,4}\s*[/\\^|*-]?\s+")] private static partial Regex LeadingCode();
    [GeneratedRegex(@"^[\s\-*^_.,/\\|#~+=]+")] private static partial Regex LeadingJunk();
    [GeneratedRegex(@"[\s\-*^_,/\\|#~+=]+$")] private static partial Regex TrailingJunk();
    [GeneratedRegex(@"\s{2,}")] private static partial Regex MultiSpace();
    [GeneratedRegex(@"\s+([,.;:)])")] private static partial Regex SpaceBeforePunct();
    [GeneratedRegex(@"(?<![\p{L}\d])(\d+)(?:[.,](\d+))?\s*(гр|г|кг|мл|л|шт)\.?(?=$|[\s),;/(])", RegexOptions.IgnoreCase)]
    private static partial Regex Unit();
    [GeneratedRegex(@"\p{L}+")] private static partial Regex Word();
    [GeneratedRegex(@"(?<![\d.,])(\d+)\.(\d+)\s*%")] private static partial Regex Percent();
    [GeneratedRegex(@"(\d (?:г|кг|мл|л|шт))\(")] private static partial Regex UnitBeforeParen();

    static readonly Dictionary<string, string> UnitNames = new(StringComparer.OrdinalIgnoreCase)
    { ["гр"] = "г", ["г"] = "г", ["кг"] = "кг", ["мл"] = "мл", ["л"] = "л", ["шт"] = "шт" };

    public static NameSuggestion? Check(Product p)
    {
        var name = p.Name;
        if (string.IsNullOrWhiteSpace(name)) return null;
        var issues = NameIssue.None;
        var s = name;

        var noCode = LeadingCode().Replace(s, "");
        if (noCode != s && noCode.Length > 3) { issues |= NameIssue.CodeInName; s = noCode; }

        var unmarked = LeadingJunk().Replace(s, "");
        if (unmarked.Trim() != s.Trim()) issues |= NameIssue.LeadingMark;
        var clean = SpaceBeforePunct().Replace(MultiSpace().Replace(TrailingJunk().Replace(unmarked, ""), " "), "$1").Trim();
        if (clean != unmarked || (unmarked != s && !issues.HasFlag(NameIssue.LeadingMark))) issues |= NameIssue.Junk;
        s = clean;

        if (IsShouting(s)) { issues |= NameIssue.Caps; s = SentenceCase(s); }

        var units = Unit().Replace(s, m =>
        {
            var num = m.Groups[2].Success ? m.Groups[1].Value + "," + m.Groups[2].Value : m.Groups[1].Value;
            return num + " " + UnitNames[m.Groups[3].Value];
        });
        units = Percent().Replace(units, "$1,$2%");
        units = UnitBeforeParen().Replace(units, "$1 (");
        if (units != s) { issues |= NameIssue.Units; s = units; }

        if (RussianLetters().IsMatch(s)) issues |= NameIssue.Russian;

        if (issues == NameIssue.None) return null;
        if (s == name && issues != NameIssue.Russian) return null;
        return new NameSuggestion(p, s, issues, Describe(issues));
    }

    public static List<NameSuggestion> CheckAll(IEnumerable<Product> products) =>
        CheckAll(products, Array.Empty<MarketPrice>());

    /// <summary>
    /// Перевірка всіх назв. Якщо товар знайдено в мережі за штрихкодом (Сільпо, Metro, Novus),
    /// а наша назва коротка, без фасування чи не українською, пропонуємо назву мережі
    /// (теж очищену за правилами). АТБ не враховується: там збіг лише за назвою.
    /// </summary>
    public static List<NameSuggestion> CheckAll(IEnumerable<Product> products, IEnumerable<MarketPrice> market)
    {
        var titles = market.Where(m => !Chains.ByName(m.Chain) && !string.IsNullOrWhiteSpace(m.Title))
            .GroupBy(m => Ean.Normalize(m.Code))
            .ToDictionary(g => g.Key, g => g.ToList());
        var list = new List<NameSuggestion>();
        foreach (var p in products)
        {
            var rule = Check(p);
            if (titles.TryGetValue(Ean.Normalize(p.Code), out var found) && FromChain(p, rule, found) is { } better)
                list.Add(better);
            else if (rule is not null)
                list.Add(rule);
        }
        return list.OrderBy(x => x.Product.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    [GeneratedRegex(@"(?<!\p{L})\p{L}{2,}(?:ый|ая|ое|ые)(?!\p{L})|(?<!\p{L})(?:с|со|и)(?=\s)", RegexOptions.IgnoreCase)]
    private static partial Regex RussianWords();

    /// <summary>Чому наша назва гірша за назву мережі; null — наша назва нормальна.</summary>
    public static string? Weakness(string ours, string theirs)
    {
        var words = Word().Matches(ours).Count(m => m.Value.Length >= 3);
        if (RussianLetters().IsMatch(ours) || RussianWords().Matches(ours).Count >= 2) return "не українською";
        if (NameMatcher.Size(ours) is null && NameMatcher.Size(theirs) is not null) return "без фасування";
        if (words < 3 || ours.Trim().Length < 15) return "закоротка";
        return null;
    }

    static NameSuggestion? FromChain(Product p, NameSuggestion? rule, List<MarketPrice> found)
    {
        // Найкраща назва мережі: українською, не ВЕЛИКИМИ, найповніша.
        var best = found
            .Select(m => (m, clean: Check(new Product(p.Code, m.Title, 0, 0, 0, false, ""))?.Suggested ?? m.Title.Trim()))
            .Where(x => !RussianLetters().IsMatch(x.clean) && RussianWords().Matches(x.clean).Count < 2)
            .OrderByDescending(x => x.m.Chain == Chains.Silpo).ThenByDescending(x => x.clean.Length)
            .FirstOrDefault();
        if (best.m is null) return null;
        var ours = rule?.Suggested ?? p.Name;
        if (Weakness(ours, best.clean) is not { } why) return null;
        if (string.Equals(ours.Trim(), best.clean, StringComparison.CurrentCultureIgnoreCase)) return null;
        // Російські слова в новій назві вже виправлено, тож окремо їх не згадуємо.
        var other = (rule?.Issues ?? NameIssue.None) & ~NameIssue.Russian;
        var issues = other | NameIssue.FromChain;
        if (RussianLetters().IsMatch(p.Name)) issues |= NameIssue.Russian; // щоб фільтр «Російські» їх показував
        var reason = $"Назва {why} — запропоновано назву з {Chains.Title(best.m.Chain)} (той самий штрихкод)";
        // Якщо в назвах немає жодного спільного слова, можливо, в ARM у товару чужий штрихкод.
        var oursTokens = NameMatcher.Tokens(p.Name);
        var theirs = NameMatcher.Tokens(best.clean);
        if (oursTokens.Any(t => t.Length >= 4) && !oursTokens.Any(t => theirs.Any(u =>
                t == u || (t.Length >= 4 && u.Length >= 4 && (t.StartsWith(u) || u.StartsWith(t))))))
            reason = "Увага: назви зовсім різні, перевірте штрихкод товару. " + reason;
        if (other != NameIssue.None) reason += "; " + Describe(other);
        return new NameSuggestion(p, best.clean, issues, reason);
    }

    /// <summary>Чи написано назву переважно ВЕЛИКИМИ кириличними літерами.</summary>
    public static bool IsShouting(string s)
    {
        var letters = s.Where(c => c is >= 'А' and <= 'я' or 'І' or 'і' or 'Ї' or 'ї' or 'Є' or 'є' or 'Ґ' or 'ґ').ToList();
        if (letters.Count < 4) return false;
        var upper = letters.Count(char.IsUpper);
        return upper >= 4 && upper >= letters.Count * 0.6;
    }

    /// <summary>
    /// Перша літера велика, решта кириличних слів малими.
    /// Латинські слова (бренди) і короткі абревіатури з двох літер не чіпаємо.
    /// </summary>
    public static string SentenceCase(string s)
    {
        var first = true;
        return Word().Replace(s, m =>
        {
            var w = m.Value;
            var latin = w.All(c => c < 128);
            string r = latin || w.Length <= 2 && w.All(char.IsUpper) ? w : w.ToLowerInvariant();
            if (first && !latin) r = char.ToUpperInvariant(r[0]) + r[1..];
            first = false;
            return r;
        });
    }

    static string Describe(NameIssue i)
    {
        var parts = new List<string>();
        if (i.HasFlag(NameIssue.CodeInName)) parts.Add("Код у назві");
        if (i.HasFlag(NameIssue.LeadingMark)) parts.Add("Знак на початку назви");
        if (i.HasFlag(NameIssue.Caps)) parts.Add("Великі літери");
        if (i.HasFlag(NameIssue.Junk)) parts.Add("Зайві знаки чи пробіли");
        if (i.HasFlag(NameIssue.Units)) parts.Add("Одиниці виміру");
        if (i.HasFlag(NameIssue.Russian)) parts.Add("Російські слова — виправте вручну");
        return string.Join(", ", parts);
    }
}
