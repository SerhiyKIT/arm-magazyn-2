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
    public DateTime? LastMarketCheck { get; private set; }
    public string? LoadError { get; private set; }

    public event Action? Changed;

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
            Products = await Task.Run(() => { Arm.RefreshSnapshot(); return Arm.LoadProducts(); });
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
        var found = new System.Collections.Concurrent.ConcurrentBag<MarketPrice>();
        await MarketChecker.FromSettings(Settings).RunAsync(eans, found.Add, progress, ct);
        await Task.Run(() =>
        {
            Store.ClearPrices(eans);
            Store.SavePrices(found);
            Store.LogCheck(eans.Count, found.Select(f => f.Code).Distinct().Count());
        });
        Recalculate();
        Changed?.Invoke();
    }
}
