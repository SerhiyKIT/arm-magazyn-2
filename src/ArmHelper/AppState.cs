using System.IO;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;

namespace ArmHelper;

/// <summary>Спільний стан програми: налаштування, копія бази ARM, кеш цін.</summary>
public sealed class AppState
{
    public AppSettings Settings { get; }
    public ArmDatabase Arm { get; private set; }
    public AppStore Store { get; }

    public List<Product> Products { get; private set; } = new();
    public List<PriceSuggestion> Suggestions { get; private set; } = new();
    public List<NameSuggestion> NameSuggestions { get; private set; } = new();
    public List<ExciseSuggestion> ExciseSuggestions { get; private set; } = new();

    /// <summary>Товари з мінусовим залишком, найбільший мінус перший.</summary>
    public List<Product> NegativeStock => Products.Where(p => p.Quantity < 0).OrderBy(p => p.Quantity).ToList();

    public DateTime? LastMarketCheck { get; private set; }
    public string? LoadError { get; private set; }

    /// <summary>Звідки взято товари, якщо з файлу експорту ARM (null — з копії бази каси).</summary>
    public string? ExportInfo { get; private set; }

    /// <summary>Коли зроблено експорт, з якого взято товари; null, якщо їх взято з копії бази каси.</summary>
    public DateTime? ExportedAt { get; private set; }

    public event Action? Changed;

    readonly object _saveGate = new();

    public AppState()
    {
        AppPaths.Ensure();
        Settings = AppSettings.Load();
        Arm = new ArmDatabase(Settings.ArmDatabasePath);
        Store = new AppStore(AppPaths.AppDb);
    }

    /// <summary>Знімає копію бази ARM і перечитує товари (у фоні).</summary>
    public async Task LoadAsync()
    {
        try
        {
            LoadError = null;
            (Products, var excise) = await Task.Run(() => { Arm.RefreshSnapshot(); return (Arm.LoadProducts(), Arm.LoadExcise()); });
            ExportInfo = null;
            ExportedAt = null;
            // Свіжий експорт з сервера ARM, якщо вказано: товари, назви й ціни беремо з нього,
            // категорії й акцизи — з копії бази каси.
            if (Settings.ArmExportPath is { Length: > 0 } exp && File.Exists(exp))
            {
                var fromExport = await Task.Run(() => ArmExport.Load(exp));
                var cats = Products.GroupBy(p => p.Code).ToDictionary(g => g.Key, g => g.First().Category);
                Products = fromExport.Select(p => p with { Category = cats.GetValueOrDefault(p.Code, "") }).ToList();
                ExportedAt = File.GetLastWriteTime(exp);
                ExportInfo = $"Експорт з ARM від {ExportedAt:dd.MM.yyyy HH:mm}";
            }
            ExciseSuggestions = await Task.Run(() => ExciseAdvisor.CheckAll(Products, excise));
            Recalculate();
        }
        catch (Exception e)
        {
            LoadError = e.Message;
        }
        Changed?.Invoke();
    }

    /// <summary>Застосовує збережені налаштування: правило ціни, мережі, а за потреби — інший файл бази ARM.</summary>
    public async Task ApplySettingsAsync(bool reloadDatabase)
    {
        if (reloadDatabase)
        {
            Arm = new ArmDatabase(Settings.ArmDatabasePath);
            await LoadAsync();
            return;
        }
        Recalculate();
        Changed?.Invoke();
    }

    public void Recalculate()
    {
        LastMarketCheck = Store.LastCheck();
        var market = Store.LoadPrices();
        // Назви теж залежать від цін мереж: знайдений за штрихкодом товар дає кращу назву.
        NameSuggestions = NameAdvisor.CheckAll(Products, market);
        Suggestions = new PriceAdvisor(Settings.MinMarkupPercent, Settings.BelowAverage)
            .SuggestAll(Products, market.Where(m => Settings.IsEnabled(m.Chain)))
            .OrderBy(s => s.Kind).ThenBy(s => s.Product.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // ---------- Вхід в ARM і запис ----------

    public const string ArmKeyName = "arm";
    ArmTestBase? _test;

    public bool ArmTest => Settings.ArmMode == "test";
    public bool ArmReal => Settings.ArmMode == "real";
    public bool ArmSignedIn => ArmTest || ArmReal;
    public string ArmBaseTitle => ArmReal ? "справжня база магазину" : "тестова база";

    /// <summary>Тестова база на цьому комп'ютері; під час першого входу заповнюється копією товарів.</summary>
    async Task<ArmTestBase> TestBaseAsync(bool reset)
    {
        var products = Products;
        return _test = await Task.Run(() =>
        {
            var b = _test ?? new ArmTestBase(AppPaths.ArmTestDb);
            if (reset || b.Count == 0) b.Reset(products, Arm.LoadCards());
            return b;
        });
    }

    public async Task SignInTestAsync(bool reset)
    {
        if (Products.Count == 0) throw new InvalidOperationException("Товари ще не прочитано. Зачекайте кілька секунд і спробуйте ще раз.");
        using (var api = new ArmApiClient(ArmTestBase.TestKey, await TestBaseAsync(reset))) await api.PingAsync();
        SetArmMode("test");
    }

    /// <summary>Перевіряє ключ безпечним запитом і лише тоді зберігає його у сховищі паролів Windows.</summary>
    public async Task SignInRealAsync(string key)
    {
        if (!ArmApiClient.LooksLikeKey(key)) throw new InvalidOperationException("Це не схоже на ключ API з ARM: він починається з «a13k1.» і має 72 символи.");
        if (key.Trim() == ArmTestBase.TestKey) throw new InvalidOperationException("Це ключ тестової бази.");
        using (var api = new ArmApiClient(key)) await api.PingAsync();
        SecretStore.Save(ArmKeyName, key.Trim());
        SetArmMode("real");
    }

    /// <summary>Вихід: ключ видаляється з цього комп'ютера. В ARM він лишається чинним.</summary>
    public void SignOutArm() { SecretStore.Delete(ArmKeyName); SetArmMode(""); }

    void SetArmMode(string mode) { Settings.ArmMode = mode; Settings.Save(); Changed?.Invoke(); }

    /// <summary>Записує зміни в базу, в яку ввійшли. <paramref name="expectReal"/> — що саме підтвердила людина.</summary>
    public async Task<(List<ArmEditResult> results, string? log)> WriteArmAsync(bool prices, bool expectReal, IReadOnlyCollection<ArmEdit> edits, IProgress<int> progress)
    {
        if (!ArmSignedIn || ArmReal != expectReal) throw new InvalidOperationException("Вхід в ARM змінився. Повторіть дію.");
        ArmApiClient api;
        if (ArmReal) api = new ArmApiClient(SecretStore.Load(ArmKeyName) is { Length: > 0 } k ? k : throw new InvalidOperationException("Ключ ARM не знайдено. Увійдіть ще раз у Налаштуваннях."));
        else api = new ArmApiClient(ArmTestBase.TestKey, await TestBaseAsync(false));
        using (api)
        {
            var w = new ArmWriter(api, AppPaths.ArmLogDir);
            var r = await Task.Run(() => prices ? w.ChangePricesAsync(edits, progress) : w.RenameAsync(edits, progress));
            return (r, w.LogFile);
        }
    }

    /// <summary>Чому зараз не можна зробити файл для імпорту в ARM; null — можна.</summary>
    public string? ArmFileBlocked(bool prices) =>
        ArmImportFile.Blocked(ExportedAt, DateTime.Now, prices, Settings.ArmImportExport, Settings.ArmImportPrices);

    /// <summary>Файл для «Імпорту номенклатури (XLS)». Сама програма в ARM нічого не змінює.</summary>
    public async Task<(string? file, int count, List<ArmEditResult> skipped)> SaveArmFileAsync(bool prices, IReadOnlyCollection<ArmEdit> edits)
    {
        if (ArmFileBlocked(prices) is { } why) throw new InvalidOperationException(why);
        var (path, at) = (Settings.ArmExportPath!, ExportedAt!.Value);
        if (!File.Exists(path) || File.GetLastWriteTime(path) != at) throw new InvalidOperationException("Файл експорту змінився. Перезапустіть програму, щоб прочитати його заново.");
        var file = Path.Combine(AppPaths.ExportDir, $"Імпорт в ARM, {(prices ? "ціни" : "назви")} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.xls");
        var (count, skipped) = await Task.Run(() =>
        {
            var (rows, skip) = ArmImportFile.Build(ArmExport.LoadTable(path), edits, prices);
            if (rows.Count > 0) ArmImportFile.Save(file, rows);
            return (rows.Count, skip);
        });
        if (count == 0) return (null, 0, skipped);
        Settings.ArmImportExport = at; Settings.ArmImportPrices = prices; Settings.Save();
        return (file, count, skipped);
    }

    /// <summary>Скільки наших товарів знайдено за назвою в каталозі мережі під час останнього зіставлення.</summary>
    public Dictionary<string, int> Matched { get; } = new();

    /// <summary>
    /// Зберігає зібраний каталог мережі без штрихкодів (АТБ, Фора) і заново зіставляє його з нашими товарами за назвою.
    /// Беремо каталог не старший за 7 днів, тож і перервана перевірка доповнює попередню.
    /// </summary>
    public async Task ApplyCatalogAsync(string chain, IReadOnlyCollection<CatalogItem> items, bool complete)
    {
        var now = DateTime.Now;
        var matched = await Task.Run(() =>
        {
            lock (_saveGate)
            {
                if (items.Count > 0) Store.SaveCatalog(chain, items, now, complete);
                var prices = NameMatcher.MatchAll(Products, Store.LoadCatalog(chain, now.AddDays(-7)), chain, now);
                Store.ReplaceChainPrices(chain, prices);
                return prices.Count;
            }
        });
        Matched[chain] = matched;
        Recalculate();
        Changed?.Invoke();
    }

    /// <summary>Збирає каталог мережі, яка не показує штрихкодів. Викликати з потоку інтерфейсу.</summary>
    public Task<(List<CatalogItem> items, bool complete)> LoadCatalogAsync(string chain, IProgress<(int done, int total)> progress, CancellationToken ct) =>
        chain == Chains.Fora ? ForaCatalog.LoadAsync(Settings.ForaFilialId, progress, ct) : AtbCrawler.CrawlAsync(progress, ct);

    /// <summary>Перевіряє ціни всіх товарів зі штрихкодом у мережах.</summary>
    public async Task CheckMarketAsync(IProgress<(int done, int total)> progress, CancellationToken ct)
    {
        var eans = Products.Where(p => p.HasEan && p.Price > 0 && !p.ByWeight)
            .Select(p => p.Code).Distinct().ToList();
        // Знайдене зберігається порціями по ходу, тож обрив перевірки не губить уже зібране.
        var pending = new List<MarketPrice>();
        var foundCodes = new HashSet<string>();
        var gate = new object();
        void Flush()
        {
            List<MarketPrice> batch;
            lock (gate) { batch = pending.ToList(); pending.Clear(); }
            if (batch.Count > 0) lock (_saveGate) Store.SavePrices(batch);
        }
        void OnFound(MarketPrice m)
        {
            bool full;
            lock (gate) { pending.Add(m); foundCodes.Add(m.Code); full = pending.Count >= 100; }
            if (full) Flush();
        }
        try
        {
            await MarketChecker.FromSettings(Settings).RunAsync(eans, OnFound, progress, ct);
        }
        finally
        {
            // І після зупинки показуємо все, що встигли знайти.
            await Task.Run(Flush);
            Recalculate();
            Changed?.Invoke();
        }
        await Task.Run(() => Store.LogCheck(eans.Count, foundCodes.Count));
        Recalculate();
        Changed?.Invoke();
    }
}
