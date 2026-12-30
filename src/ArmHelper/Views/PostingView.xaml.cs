using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

/// <summary>Вікно як «Проведення накладної» в ARM: оплата, дата, закупка. Потім показує, що вибрати у складі.</summary>
public partial class PostingView : UserControl
{
    Invoice? _invoice;
    decimal _sum;
    string? _file;
    PaymentMethod? _payment;
    CostUpdate _cost;

    /// <summary>Людина все вибрала й просить створити файл.</summary>
    public event Action<Posting>? Accepted;

    public PostingView()
    {
        InitializeComponent();
        foreach (var m in Enum.GetValues<PaymentMethod>())
            Payments.Children.Add(Option("payment", Posting.Name(m), m, () => { _payment = m; Update(); }));
        foreach (var c in new[] { CostUpdate.FromInvoice, CostUpdate.Average, CostUpdate.Keep })
            Costs.Children.Add(Option("cost", Posting.Name(c), c, () => _cost = c));
    }

    static RadioButton Option(string group, string text, object tag, Action chosen)
    {
        var rb = new RadioButton { GroupName = group, Content = text, Tag = tag, FontSize = 16, Margin = new Thickness(0, 5, 0, 5), VerticalContentAlignment = VerticalAlignment.Center };
        rb.Checked += (_, _) => chosen();
        return rb;
    }

    /// <param name="sum">Сума закупки за рядками файлу, саме її покаже ARM.</param>
    /// <param name="repeat">Схожа накладна, для якої файл уже створювали.</param>
    public void Open(Invoice invoice, decimal sum, decimal saleSum, MadeInvoice? repeat)
    {
        (_invoice, _sum, _file, _payment) = (invoice, sum, null, null);
        About.Text = $"{invoice.Supplier ?? "Постачальника не вказано"} · № {invoice.Number ?? "—"}. Закупка {sum:N2} грн, за цінами продажу {saleSum:N2} грн.";
        // Попередній вибір не підставляємо: від способу оплати залежать борг і каса.
        foreach (var rb in Payments.Children.OfType<RadioButton>()) rb.IsChecked = false;
        foreach (var rb in Costs.Children.OfType<RadioButton>()) rb.IsChecked = (CostUpdate)rb.Tag == CostUpdate.FromInvoice;
        PaidOn.SelectedDate = DateTime.Today;
        Repeat.Visibility = repeat is null ? Visibility.Collapsed : Visibility.Visible;
        RepeatOk.IsChecked = false;
        if (repeat is not null) RepeatText.Text = Repeated(repeat) + " Якщо її вже імпортували, другий прихід подвоїть залишки.";
        ShowStage(done: false);
        Update();
        Visibility = Visibility.Visible;
    }

    public static string Repeated(MadeInvoice m) =>
        $"Для накладної № {m.Number ?? "—"} ({m.Supplier ?? "постачальника не вказано"}) файл уже створювали {m.MadeAt:dd.MM.yyyy HH:mm}.";

    void RepeatOk_Changed(object sender, RoutedEventArgs e) => Update();

    void Update()
    {
        PaymentHint.Text = _payment is { } m ? Posting.Explain(m, _sum) : "Виберіть, як оплачено накладну.";
        CreateBtn.IsEnabled = _payment is not null && PaidOn.SelectedDate is not null
                              && (Repeat.Visibility != Visibility.Visible || RepeatOk.IsChecked == true);
    }

    void ShowStage(bool done)
    {
        Form.Visibility = CreateBtn.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
        Done.Visibility = ShowBtn.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
        CloseBtn.Content = done ? "Закрити" : "Скасувати";
    }

    public void ShowDone(Posting posting, string file, string warn, IReadOnlyList<MarkupDrop> drops)
    {
        _file = file;
        DoneTitle.Text = $"Готово: «{Path.GetFileName(file)}». Тепер у складі ARM:";
        Steps.Children.Clear();
        var n = 0;
        foreach (var step in posting.Steps(_invoice!, _sum))
            Steps.Children.Add(new TextBlock { Text = $"{++n}. {step}", FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) });
        Warn.Text = warn;
        Warn.Visibility = warn.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MarkupList.Children.Clear();
        foreach (var d in drops)
            MarkupList.Children.Add(new TextBlock
            {
                Text = $"{d.Product.Name}: націнка {(d.OldMarkup is { } o ? $"{o:0.#} % → " : "")}{d.NewMarkup:0.#} %. Ціна зараз {d.Product.Price:0.00}, можна {d.SuggestedPrice:0.00} грн.",
                FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4),
            });
        Markups.Visibility = drops.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowStage(done: true);
    }

    public void Close() => Visibility = Visibility.Collapsed;

    void PaidOn_Changed(object? sender, SelectionChangedEventArgs e) => Update();

    void Create_Click(object sender, RoutedEventArgs e)
    {
        if (_payment is not { } m || PaidOn.SelectedDate is not { } d) return;
        CreateBtn.IsEnabled = false;   // щоб подвійне натискання не створило два файли
        Accepted?.Invoke(new Posting(m, DateOnly.FromDateTime(d), _cost));
    }

    void Show_Click(object sender, RoutedEventArgs e)
    {
        // Для .UPM в Windows немає програми, тож показуємо файл у папці.
        if (File.Exists(_file)) Process.Start("explorer.exe", $"/select,\"{_file}\"");
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}