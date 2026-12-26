using System.Globalization;
using System.Windows;
using System.Windows.Markup;

namespace ArmHelper;

public partial class App : Application
{
    public static AppState State { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        var uk = new CultureInfo("uk-UA");
        CultureInfo.DefaultThreadCurrentCulture = uk;
        CultureInfo.DefaultThreadCurrentUICulture = uk;
        Thread.CurrentThread.CurrentCulture = uk;
        Thread.CurrentThread.CurrentUICulture = uk;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(uk.IetfLanguageTag)));

        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show("Сталася помилка:\n" + ex.Exception.Message, "Мій магазин",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };

        State = new AppState();
        base.OnStartup(e);
        foreach (var chain in Core.Models.Chains.All.Where(Core.Models.Chains.ByName))
        {
            if (e.Args.Contains("--check-" + chain)) _ = CheckCatalogOnly(chain, crawl: true);
            else if (e.Args.Contains("--rematch-" + chain)) _ = CheckCatalogOnly(chain, crawl: false);
        }
    }

    /// <summary>
    /// Службовий режим для перевірки: лише збір каталогу однієї мережі (АТБ, Фора) і зіставлення,
    /// підсумок у файл atb-check.txt чи fora-check.txt у папці даних програми, потім вихід.
    /// </summary>
    static async Task CheckCatalogOnly(string chain, bool crawl)
    {
        var log = System.IO.Path.Combine(Core.Services.AppPaths.DataDir, chain + "-check.txt");
        var started = DateTime.Now;
        try
        {
            await State.LoadAsync();
            var (items, complete) = crawl
                ? await State.LoadCatalogAsync(chain, new Progress<(int, int)>(_ => { }), CancellationToken.None)
                : (new List<Core.Services.CatalogItem>(), false); // лише заново зіставити вже зібраний каталог
            await State.ApplyCatalogAsync(chain, items, complete);
            System.IO.File.WriteAllText(log,
                $"Товарів: {State.Products.Count} ({State.ExportInfo ?? "копія бази каси"}){(State.LoadError is { } le ? ", помилка: " + le : "")}\n" +
                $"Каталог {Core.Models.Chains.Title(chain)}: {items.Count} товарів, повністю: {complete}, хвилин: {(DateTime.Now - started).TotalMinutes:0.0}\n" +
                $"Знайдено наших товарів за назвою: {State.Matched[chain]}\nПропозицій цін усього: {State.Suggestions.Count}\n" +
                $"Назв з мереж: {State.NameSuggestions.Count(n => n.Issues.HasFlag(Core.Services.NameIssue.FromChain))}\n" +
                string.Join("\n", State.NameSuggestions.Where(n => n.Issues.HasFlag(Core.Services.NameIssue.FromChain))
                    .OrderBy(_ => Random.Shared.Next()).Take(40).Select(n => $"{n.Product.Name} -> {n.Suggested} ({n.Reason})")));
        }
        catch (Exception ex) { System.IO.File.WriteAllText(log, "Помилка: " + ex); }
        Current.Shutdown();
    }
}
