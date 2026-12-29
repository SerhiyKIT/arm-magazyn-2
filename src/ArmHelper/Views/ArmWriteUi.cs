using System.IO;
using System.Text;
using System.Windows.Controls;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

/// <summary>Спільне для екранів «Ціни конкурентів» і «Назви товарів»: кнопка, підтвердження й підсумок запису в ARM.</summary>
public static class ArmWriteUi
{
    public static void Button(Button b, int selected, bool busy)
    {
        var st = App.State;
        b.Content = busy ? "Зачекайте…" : !st.ArmSignedIn ? $"Файл для імпорту в ARM ({selected})" : st.ArmReal ? $"Змінити в ARM ({selected})" : $"Змінити в тестовій базі ({selected})";
        b.IsEnabled = selected > 0 && !busy;
        b.ToolTip = st.ArmSignedIn ? "Вхід: Налаштування → «Вхід в ARM»"
            : "Програма зробить файл, а ви імпортуєте його у «Складі». Ключ API не потрібен.";
        ToolTipService.SetShowOnDisabled(b, true);
    }

    public static string Title(string what, bool real) => real ? $"Змінити {what} у СПРАВЖНІЙ базі магазину?" : $"Змінити {what} в тестовій базі?";

    public static string Sample(IEnumerable<string> lines)
    {
        var all = lines.ToList();
        return $"Товарів: {all.Count}.\n" + string.Join("\n", all.Take(5)) + (all.Count > 5 ? $"\n…і ще {all.Count - 5}, як показано в таблиці." : "");
    }

    public static string Note(bool real) =>
        (real ? "Нові значення одразу діятимуть у магазині. Переконайтеся, що сьогодні зроблено «Склад → Сервіс → Резервна копія». " : "Справжня база не зміниться. ")
        + "Спершу зміниться один товар, програма його перевірить і лише тоді змінить решту. Попередні значення збережуться у файл.";

    public const string FileNote = "У файлі будуть лише вибрані товари, без кількості. В ARM нічого не зміниться, доки ви самі не імпортуєте файл. Перший раз візьміть один товар і перевірте його картку після імпорту.";

    const string Steps = "У «Складі»:\n1. «Сервіс → Резервна копія».\n2. «Сервіс → Імпорт → Імпорт номенклатури (XLS)», виберіть цей файл.\n"
        + "3. Стовпці: Код 1, Найменування 2, С-стм 3, Націнка 4, Ціна 5, Ш/В/С/С 6. «Кільк.» і «Накладна/чеки» не позначайте.\n"
        + "4. «Передпрогляд»: ці товари мають оновлюватися, а не додаватися, і категорія не повинна змінитися. Якщо щось не так, натисніть «Закрити».\n5. «Імпортувати». Після цього зробіть новий експорт для програми.";

    /// <summary>Файл для імпорту замість прямого запису: текст з кроками та шлях до файлу.</summary>
    public static async Task<(string text, string? file)> SaveFileAsync(bool prices, List<ArmEdit> edits)
    {
        try
        {
            var (file, count, skipped) = await App.State.SaveArmFileAsync(prices, edits);
            var miss = skipped.Count == 0 ? "" : $" Пропущено: {skipped.Count}. {skipped[0].Edit.Title}: {skipped[0].Note}";
            return file is null ? ("Файл не створено." + miss, null)
                : ($"Файл готовий, товарів: {count}.{miss}\n{file}\n\n{Steps}", file);
        }
        catch (Exception e) { return ("Файл не створено: " + e.Message, null); }
    }

    /// <summary>Виконує запис і повертає коди змінених товарів, текст підсумку та файл звіту.</summary>
    public static async Task<(HashSet<string> done, string text, string? file)> RunAsync(bool prices, bool real, List<ArmEdit> edits, Action<string> say)
    {
        say($"Записую: 0 з {edits.Count}…");
        try
        {
            var (results, log) = await App.State.WriteArmAsync(prices, real, edits, new Progress<int>(n => { if (n < edits.Count) say($"Записую: {n} з {edits.Count}…"); }));
            int N(ArmEditState s) => results.Count(r => r.State == s);
            var where = real ? "У справжній базі ARM" : "У тестовій базі";
            var text = $"{where} змінено й перевірено: {N(ArmEditState.Done)}."
                       + (N(ArmEditState.Already) is > 0 and var a ? $" Уже було так: {a}." : "")
                       + (N(ArmEditState.Skipped) is > 0 and var s ? $" Пропущено: {s}." : "")
                       + (N(ArmEditState.Failed) is > 0 and var f ? $" З помилкою: {f}." : "");
            if (results.FirstOrDefault(r => r.State is ArmEditState.Failed) is { } bad) text += $"\n{bad.Edit.Title}: {bad.Note}";
            else if (results.FirstOrDefault(r => r.State is ArmEditState.Skipped) is { } sk) text += $"\n{sk.Edit.Title}: {sk.Note}";
            return (results.Where(r => r.State is ArmEditState.Done or ArmEditState.Already).Select(r => r.Edit.Code).ToHashSet(), text, Report(results) ?? log);
        }
        catch (Exception e) { return (new(), "Запис не виконано: " + e.Message, null); }
    }

    static string? Report(List<ArmEditResult> results)
    {
        try
        {
            static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
            static string Name(ArmEditState s) => s switch { ArmEditState.Done => "змінено", ArmEditState.Already => "уже було так", ArmEditState.Skipped => "пропущено", _ => "ПОМИЛКА" };
            Directory.CreateDirectory(AppPaths.ArmLogDir);
            var file = Path.Combine(AppPaths.ArmLogDir, $"Звіт про запис в ARM {DateTime.Now:yyyy-MM-dd HH-mm-ss}.csv");
            File.WriteAllText(file, "Код;Товар;Було;Стало;Результат;Пояснення\r\n" + string.Concat(results.Select(r =>
                string.Join(";", Q(r.Edit.Code), Q(r.Edit.Title), Q(r.Edit.Old), Q(r.Edit.New), Q(Name(r.State)), Q(r.Note)) + "\r\n")), new UTF8Encoding(true));
            return file;
        }
        catch (IOException) { return null; }
    }
}