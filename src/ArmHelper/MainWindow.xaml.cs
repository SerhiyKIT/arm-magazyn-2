using System.Windows;
using System.Windows.Controls;
using ArmHelper.Views;

namespace ArmHelper;

public partial class MainWindow : Window
{
    readonly Dictionary<string, Func<UserControl>> _pages;
    readonly Dictionary<string, UserControl> _cache = new();

    public MainWindow()
    {
        InitializeComponent();
        _pages = new()
        {
            ["home"] = () => new HomePage(Go),
            ["prices"] = () => new PricesPage(),
            ["receipt"] = () => new ReceiptPage(),
            ["names"] = ReviewPages.Names,
            ["excise"] = ReviewPages.Excise,
            ["stock"] = ReviewPages.Stock,
            ["settings"] = () => new SettingsPage(),
        };
        App.State.Changed += () => Dispatcher.Invoke(UpdateStatus);
        Loaded += async (_, _) =>
        {
            Show("home");
            await App.State.LoadAsync();
            // «Відкрити за допомогою»: MiyMagazyn.exe накладна.json
            if (Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) is { } file)
            {
                Go("receipt");
                ((ReceiptPage)_cache["receipt"]).OpenFile(file);
            }
        };
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string key } && IsLoaded) Show(key);
    }

    /// <summary>Відкрити розділ (також з карток на головній).</summary>
    public void Go(string key)
    {
        foreach (var rb in FindNav())
            if ((string)rb.Tag == key) { rb.IsChecked = true; return; }
    }

    IEnumerable<RadioButton> FindNav() => NavPanel.Children.OfType<RadioButton>();

    void Show(string key)
    {
        if (!_cache.TryGetValue(key, out var page))
            _cache[key] = page = _pages[key]();
        Page.Content = page;
    }

    void UpdateStatus()
    {
        var s = App.State;
        var k = s.Settings.BigText ? 1.15 : 1.0;
        ((FrameworkElement)Content).LayoutTransform = new System.Windows.Media.ScaleTransform(k, k);
        if (s.LoadError is not null)
        {
            DbStatus.Text = "Базу ARM не прочитано:\n" + s.LoadError;
            DbStatus.Foreground = (System.Windows.Media.Brush)FindResource("WarnText");
        }
        else
        {
            var arm = s.ArmReal ? "Запис: СПРАВЖНЯ база ARM" : s.ArmTest ? "Запис: тестова база" : "Запис в ARM вимкнено";
            var when = s.Arm.SourceChangedAt is { } t ? t.ToString("dd.MM.yyyy HH:mm") : "—";
            DbStatus.Text = s.ExportInfo is { } ex
                ? $"Товарів: {s.Products.Count}\n{ex}\n{arm}"
                : $"База ARM: {s.Products.Count} товарів\nОстанні зміни в базі: {when}\n{arm}";
        }
        Badge(PricesBadge, PricesBadgeText, s.Suggestions.Count);
        Badge(NamesBadge, NamesBadgeText, s.NameSuggestions.Count);
        Badge(ExciseBadge, ExciseBadgeText, s.ExciseSuggestions.Count);
    }

    static void Badge(Border b, TextBlock t, int n)
    {
        b.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        t.Text = n.ToString();
    }
}
