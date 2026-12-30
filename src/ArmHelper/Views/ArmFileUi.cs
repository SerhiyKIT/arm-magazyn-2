using System.Windows.Controls;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

/// <summary>Спільне для екранів «Ціни конкурентів» і «Назви товарів»: файл, який людина сама імпортує у «Складі».</summary>
public static class ArmFileUi
{
    public static void Button(Button b, int selected, bool busy)
    {
        b.Content = busy ? "Зачекайте…" : $"Файл для імпорту в ARM ({selected})";
        b.IsEnabled = selected > 0 && !busy;
        b.ToolTip = "Програма зробить файл, а ви імпортуєте його у «Складі».";
        ToolTipService.SetShowOnDisabled(b, true);
    }

    public static string Sample(IEnumerable<string> lines)
    {
        var all = lines.ToList();
        return $"Товарів: {all.Count}.\n" + string.Join("\n", all.Take(5)) + (all.Count > 5 ? $"\n…і ще {all.Count - 5}, як показано в таблиці." : "");
    }

    public const string Note = "У файлі будуть лише вибрані товари, без кількості. В ARM нічого не зміниться, доки ви самі не імпортуєте файл. Перший раз візьміть один товар і перевірте його картку після імпорту.";

    const string Steps = "У «Складі»:\n1. «Сервіс → Резервна копія».\n2. «Сервіс → Імпорт → Імпорт номенклатури (XLS)», виберіть цей файл.\n"
        + "3. Стовпці: Код 1, Найменування 2, С-стм 3, Націнка 4, Ціна 5, Ш/В/С/С 6. «Кільк.» і «Накладна/чеки» не позначайте.\n"
        + "4. «Передпрогляд»: ці товари мають оновлюватися, а не додаватися, і категорія не повинна змінитися. Якщо щось не так, натисніть «Закрити».\n5. «Імпортувати». Після цього зробіть новий експорт для програми.";

    /// <summary>Створює файл і повертає текст з кроками та шлях до файлу (null — файлу немає).</summary>
    public static async Task<(string text, string? file)> SaveAsync(bool prices, List<ArmEdit> edits)
    {
        try
        {
            var (file, count, skipped) = await App.State.SaveArmFileAsync(prices, edits);
            var miss = skipped.Count == 0 ? "" : $" Пропущено: {skipped.Count}. {skipped[0].Edit.Title}: {skipped[0].Why}";
            return file is null ? ("Файл не створено." + miss, null) : ($"Файл готовий, товарів: {count}.{miss}\n{file}\n\n{Steps}", file);
        }
        catch (Exception e) { return ("Файл не створено: " + e.Message, null); }
    }
}
