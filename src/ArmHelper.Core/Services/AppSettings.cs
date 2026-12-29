using System.Text.Json;

namespace ArmHelper.Core.Services;

/// <summary>Де програма тримає свої файли. Нічого з цього не потрапляє в git.</summary>
public static class AppPaths
{
    public static string DataDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiyMagazyn");

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string AppDb => Path.Combine(DataDir, "app.db");
    public static string ArmSnapshot => Path.Combine(DataDir, "arm_snapshot.mdb");
    public static string ExportDir => Path.Combine(DataDir, "Експорт");
    /// <summary>Тестова база для перевірки запису. Зі справжньою базою ARM не пов'язана.</summary>
    public static string ArmTestDb => Path.Combine(DataDir, "arm-test.db");
    /// <summary>Попередні значення перед кожним записом в ARM.</summary>
    public static string ArmLogDir => Path.Combine(DataDir, "Журнал змін");

    public static void Ensure()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(ExportDir);
    }
}

/// <summary>Налаштування користувача (settings.json у папці програми).</summary>
public sealed class AppSettings
{
    /// <summary>Справжня база каси ARM. Програма її лише копіює, ніколи не відкриває на запис.</summary>
    public string ArmDatabasePath { get; set; } = @"C:\ARM Roznica\local_mdb\local.mdb";

    /// <summary>
    /// Необов'язково: файл «Експорт номенклатури» з ARM (XLS). Він робиться з сервера ARM і свіжіший
    /// за копію бази каси, тому товари й ціни беруться з нього.
    /// </summary>
    public string? ArmExportPath { get; set; }

    /// <summary>Сільпо, Хмельницький, вул. Кам'янецька, 122.</summary>
    public string SilpoBranchId { get; set; } = "1edb7331-f27b-6f98-ab5b-0f7f0c3d0cd0";

    /// <summary>METRO Вінниця на zakaz.ua (у Хмельницькому немає).</summary>
    public string MetroStoreId { get; set; } = "48215621";

    /// <summary>NOVUS Рівне на zakaz.ua (найближчий до Хмельницького).</summary>
    public string NovusStoreId { get; set; } = "48201022";

    /// <summary>Фора, Київ (типовий магазин сайту; у Хмельницькому Фори на сайті немає).</summary>
    public int ForaFilialId { get; set; } = 3805;

    /// <summary>Мінімальна націнка над закупкою для пропозиції ціни, у відсотках.</summary>
    public decimal MinMarkupPercent { get; set; } = 10m;

    /// <summary>На скільки гривень ставити нижче середньої ціни мереж.</summary>
    public decimal BelowAverage { get; set; } = 1m;

    /// <summary>Скільки запитів до сайтів мереж робити одночасно.</summary>
    public int Parallel { get; set; } = 8;

    /// <summary>З якими мережами порівнювати ціни (коди з <see cref="Models.Chains"/>).</summary>
    public List<string> EnabledChains { get; set; } = new(Models.Chains.All);

    public bool IsEnabled(string chain) => EnabledChains.Contains(chain);

    /// <summary>Який ШІ використовувати: "gemini" (типово, безкоштовний ключ) або "claude".</summary>
    public string AiProvider { get; set; } = "gemini";

    /// <summary>Куди програма записує ціни й назви: "" (ще не ввійшли), "test" (тестова база) або "real" (справжня база ARM).</summary>
    public string ArmMode { get; set; } = "";

    /// <summary>Експорт, з якого зроблено останній файл для імпорту в ARM, і чи були там нові ціни (інакше назви).</summary>
    public DateTime? ArmImportExport { get; set; }
    public bool ArmImportPrices { get; set; }

    /// <summary>Великий текст в усій програмі (для зручності за касою).</summary>
    public bool BigText { get; set; }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new();
        }
        catch { /* пошкоджений файл — беремо типові значення */ }
        return new();
    }

    public void Save()
    {
        AppPaths.Ensure();
        File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Json));
    }
}
