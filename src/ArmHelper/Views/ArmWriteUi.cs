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
        b.Content = busy ? "Зачекайте…" : !st.ArmSignedIn ? "Змінити в ARM: спершу ввійдіть" : st.ArmReal ? $"Змінити в ARM ({selected})" : $"Змінити в тестовій базі ({selected})";
        b.IsEnabled = st.ArmSignedIn && selected > 0 && !busy;
        b.ToolTip = "Вхід: Налаштування → «Вхід в ARM»";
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