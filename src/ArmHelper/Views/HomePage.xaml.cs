using System.Windows;
using System.Windows.Controls;

namespace ArmHelper.Views;

public partial class HomePage : UserControl
{
    readonly Action<string> _go;

    public HomePage(Action<string> go)
    {
        _go = go;
        InitializeComponent();
        var d = DateTime.Now.ToString("dddd, d MMMM");
        Today.Text = char.ToUpper(d[0]) + d[1..];
        App.State.Changed += () => Dispatcher.Invoke(Refresh);
        Refresh();
    }

    void Refresh()
    {
        var s = App.State;
        if (s.Products.Count == 0) return;
        PricesCount.Text = s.Suggestions.Count.ToString();
        NamesCount.Text = s.NameSuggestions.Count.ToString();
        ExciseCount.Text = s.ExciseSuggestions.Count.ToString();
        // Залишки в копії бази каси неправильні, тож без експорту число лише лякало б.
        StockCount.Text = s.ExportInfo is null ? "—" : s.NegativeStock.Count.ToString();
        StockNote.Text = s.ExportInfo is null ? "Потрібен свіжий експорт з ARM" : "За експортом з ARM";
        PricesNote.Text = s.LastMarketCheck is { } t
            ? "Порівняно з Сільпо, Metro, Novus " + t.ToString("dd.MM 'о' HH:mm")
            : "Ціни мереж ще не перевірялись. Натисніть, щоб перевірити.";    }

    void Receipt_Click(object sender, RoutedEventArgs e) => _go("receipt");
    void Prices_Click(object sender, RoutedEventArgs e) => _go("prices");
    void Go_Click(object sender, RoutedEventArgs e) => _go((string)((Button)sender).Tag);
}
