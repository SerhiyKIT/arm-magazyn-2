using ArmHelper.Core.Models;
using ArmHelper.Core.Services;

namespace ArmHelper;

/// <summary>Спільний стан програми: налаштування, копія бази ARM, кеш цін.</summary>
public sealed class AppState
{
    public AppSettings Settings { get; }
    public ArmDatabase Arm { get; }
    public AppStore Store { get; }

    public List<Product> Products { get; private set; } = new();
    public List<PriceSuggestion> Suggestions { get; private set; } = new();
    public List<NameSuggestion> NameSuggestions { get; private set; } = new();
    public List<ExciseSuggestion> ExciseSuggestions { get; private set; } = new();
    public DateTime? LastMarketCheck { get; private set; }
    public string? LoadError { get; private set; }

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
            NameSuggestions = await Task.Run(() => NameAdvisor.CheckAll(Products));
            ExciseSuggestions = await Task.Run(() => ExciseAdvisor.CheckAll(Products, excise));
            Recalculate();
        }
        catch (Exception e)
        {
            LoadError = e.Message;
        }
        Changed?.Invoke();
    }

    public void Recalculate()
    {
        LastMarketCheck = Store.LastCheck();
        Suggestions = new PriceAdvisor(Settings.MinMarkupPercent, Settings.BelowAverage)
            .SuggestAll(Products, Store.LoadPrices())
            .OrderBy(s => s.Kind).ThenBy(s => s.Product.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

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
