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
    LeadingMark = 32,// знак на початку назви (-, *, ^ …) — можливо, ваша позначка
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
        products.Select(Check).Where(x => x is not null).Select(x => x!)
            .OrderBy(x => x.Product.Name.Trim(), StringComparer.CurrentCultureIgnoreCase).ToList();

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
