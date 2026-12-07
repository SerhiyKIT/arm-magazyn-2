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
            ["receipt"] = () => new SoonPage("Прихід товару",
                "Тут можна буде відсканувати QR-код з чека, сфотографувати накладну або відкрити файл накладної. Програма сама знайде товари в ARM, а ви лише перевірите."),
            ["names"] = () => new SoonPage("Назви товарів",
                "Тут програма покаже назви з помилками, скороченнями та ВЕЛИКИМИ ЛІТЕРАМИ і запропонує виправлення."),
            ["excise"] = () => new SoonPage("Акцизи (УКТ ЗЕД)",
                "Тут будуть товари, яким не вистачає коду УКТ ЗЕД або код схожий на невірний."),
            ["stock"] = () => new SoonPage("Мінусові залишки",
                "Тут будуть товари з мінусовим залишком і пропозиція поставити 0."),
            ["settings"] = () => new SoonPage("Налаштування",
                "Шлях до бази ARM, магазини мереж для порівняння, ключ ШІ. Поки що налаштування лежать у файлі settings.json у папці програми."),
        };
        App.State.Changed += () => Dispatcher.Invoke(UpdateStatus);
        Loaded += async (_, _) => { Show("home"); await App.State.LoadAsync(); };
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
        if (s.LoadError is not null)
        {
            DbStatus.Text = "Базу ARM не прочитано:\n" + s.LoadError;
            DbStatus.Foreground = (System.Windows.Media.Brush)FindResource("WarnText");
        }
        else
        {
            var when = s.Arm.SourceChangedAt is { } t ? t.ToString("dd.MM.yyyy HH:mm") : "—";
            DbStatus.Text = $"База ARM: {s.Products.Count} товарів\nОстанні зміни в базі: {when}\nПрограма лише читає копію бази";
        }
        var n = s.Suggestions.Count;
        PricesBadge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        PricesBadgeText.Text = n.ToString();
    }
}
