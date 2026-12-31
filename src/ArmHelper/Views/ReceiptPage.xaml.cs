using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Microsoft.Win32;

namespace ArmHelper.Views;

/// <summary>
/// «Прихід товару»: файл з Android-додатка → товари ARM → перевірка людиною → список у файл.
/// Файл .UPM людина імпортує в ARM сама, програма в ARM нічого не записує.
/// </summary>
public partial class ReceiptPage : UserControl
{
    static readonly (string key, string label)[] Kinds =
        { ("all", "Усі рядки"), ("check", "Потрібно перевірити"), ("new", "Не знайдено"), ("ok", "Підтверджено") };

    readonly ObservableCollection<ReceiptRow> _rows = new();
    readonly ListCollectionView _view;
    InvoiceMatcher _matcher = new(App.State.Products);
    Invoice? _invoice;
    ReceiptRow? _picking;
    string _kind = "all";
    string? _lastFile;

    public ReceiptPage()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = o => _kind == "all" || ((ReceiptRow)o).Kind == _kind };
        Table.ItemsSource = _view;
        foreach (var (key, label) in Kinds)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), GroupName = "receipt", Content = label, Tag = key, IsChecked = key == "all", Margin = new Thickness(0, 0, 10, 8) };
            rb.Checked += (_, _) => { _kind = key; _view.Refresh(); };
            Chips.Children.Add(rb);
        }
        App.State.Changed += () => Dispatcher.Invoke(ProductsChanged);
        Pairs.Deleted += PairDeleted;
        Pairs.Restored += Rematch;
        PostingWindow.Accepted += CreateUpm;
    }

    void Pairs_Click(object sender, RoutedEventArgs e) => Pairs.Open();

    /// <summary>Видалена пара не повинна лишитися підтвердженою у відкритій накладній, навіть якщо її підтвердили щойно.</summary>
    void PairDeleted(SavedPair pair)
    {
        var keys = pair.Rows.Select(r => r.Key).ToHashSet();
        foreach (var r in _rows)
            if (r.Match.Product?.Code == pair.ArmCode && InvoiceMatcher.PairKeys(_invoice?.Supplier, r.Line).Any(keys.Contains)) r.ByUser = false;
        Rematch();
    }

    /// <summary>Товари ARM перечитано: оновлюємо підбір, але вибір людини лишаємо.</summary>
    void ProductsChanged()
    {
        _matcher = new InvoiceMatcher(App.State.Products);
        Rematch();
    }

    void Rematch()
    {
        if (_invoice is null) return;
        var pairs = App.State.Store.LoadPairs();
        foreach (var r in _rows)
        {
            if (r.MarkedNew.on && r.MarkedNew.export == App.State.ExportedAt) continue;
            r.ClearNew(); // експорт новий: картку могли вже завести
            r.Match = r.ByUser && _matcher.ByCode(r.Match.Product?.Code) is { } p
                ? r.Match with { Product = p }
                : _matcher.Match(_invoice.Supplier, r.MatchLine, pairs);
        }
        Refresh();
    }

    void Open_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title = "Файл накладної з додатка «Накладні»", Filter = "Накладна (*.json)|*.json|Усі файли|*.*" };
        if (d.ShowDialog() == true) OpenFile(d.FileName);
    }

    void Page_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) OpenFile(files[0]);
    }

    public void OpenFile(string path)
    {
        try
        {
            var invoice = InvoiceFile.Load(path);
            var pairs = App.State.Store.LoadPairs();
            var rows = invoice.Lines.Select(l => new ReceiptRow(l, _matcher.Match(invoice.Supplier, l, pairs))).ToList();
            _invoice = invoice;
            _rows.Clear();
            foreach (var r in rows) _rows.Add(r);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowToast("Не вдалося відкрити накладну. " + e.Message, null);
            return;
        }
        Toast.Visibility = Visibility.Collapsed;
        Start.Visibility = Visibility.Collapsed;
        Body.Visibility = Visibility.Visible;
        Title.Text = $"{_invoice.Supplier ?? "Постачальника не вказано"} · № {_invoice.Number ?? "—"} · {(_invoice.Date is { } d ? d.ToString("dd.MM.yyyy") : "без дати")}";
        ShowSums();
        Refresh();
        if (FindRepeat() is { } repeat) ShowToast(PostingView.Repeated(repeat) + " Перевірте, щоб не внести її двічі.", null);
    }

    MadeInvoice? FindRepeat() => InvoiceHistory.FindRepeat(_invoice!, App.State.Store.LoadMadeInvoices());

    void ShowSums()
    {
        var total = _invoice!.Lines.Sum(l => InvoiceChecks.LineSum(l) ?? 0);
        var diff = InvoiceChecks.TotalDifference(_invoice);
        Sums.Text = diff switch
        {
            null => $"Сума рядків: {total:N2} грн. Підсумку в накладній немає, звірте його з папером.",
            0 => $"Сума рядків збігається з підсумком накладної: {total:N2} грн.",
            _ => $"Увага: сума рядків {total:N2} грн, а в накладній {_invoice.Total:N2} грн. Різниця {diff:N2} грн.",
        };
        Sums.Foreground = (Brush)FindResource(diff == 0 ? "Muted" : "WarnText");
    }

    void Refresh()
    {
        _view.Refresh();
        foreach (var rb in Chips.Children.OfType<RadioButton>())
        {
            var key = (string)rb.Tag;
            rb.Content = $"{Kinds.First(k => k.key == key).label} ({(key == "all" ? _rows.Count : _rows.Count(r => r.Kind == key))})";
        }
        var ok = _rows.Count(r => r.Kind == "ok");
        Progress.Text = ok == _rows.Count ? $"Усі товари підтверджено: {ok}." : $"Підтверджено {ok} з {_rows.Count}. Решту перевірте перед внесенням.";
        var fresh = NewLines().ToList();
        NewBtn.Content = $"Нові товари ({fresh.Count})";
        NewBtn.Visibility = fresh.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (NewView.Visibility == Visibility.Visible) NewView.ShowItems(fresh);
    }

    void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ReceiptRow { Match.Product: { } p } row) Confirm(row, p);
    }

    void Confirm(ReceiptRow row, Product product)
    {
        // Наступна накладна цього постачальника підставить товар сама.
        App.State.Store.SavePairs(InvoiceMatcher.PairKeys(_invoice!.Supplier, row.Line).Select(k => (k, product.Code)),
            _invoice.Supplier, row.Line.SupplierName);
        row.ClearNew();
        row.ByUser = true;
        row.Match = new InvoiceMatch(product, MatchState.Confirmed, "Підтверджено вами");
        Refresh();
    }

    void Pick_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ReceiptRow row) return;
        _picking = row;
        PickFor.Text = $"У накладній: {row.SupplierName}, закупка {row.Cost}";
        PickSearch.Text = "";
        FillPicker();
        Picker.Visibility = Visibility.Visible;
        PickSearch.Focus();
    }

    void FillPicker()
    {
        var q = PickSearch.Text.Trim();
        var found = q.Length > 0 ? _matcher.Search(q) : _matcher.Suggest(_picking!.Line.SupplierName, _picking.Line.Cost, 10).Select(x => x.product).ToList();
        PickList.ItemsSource = found;
        PickOk.IsEnabled = false;
        PickHint.Text = found.Count == 0 ? "Нічого не знайдено. Введіть частину назви або код."
            : q.Length > 0 ? $"Знайдено: {found.Count}{(found.Count == 50 ? " (показано перші 50)" : "")}" : "Найсхожіші товари. Якщо потрібного немає, введіть частину назви або код.";
    }

    void PickSearch_TextChanged(object sender, TextChangedEventArgs e) { if (_picking is not null) FillPicker(); }
    void PickList_SelectionChanged(object sender, SelectionChangedEventArgs e) => PickOk.IsEnabled = PickList.SelectedItem is not null;
    void PickList_DoubleClick(object sender, MouseButtonEventArgs e) => AcceptPick();
    void PickOk_Click(object sender, RoutedEventArgs e) => AcceptPick();
    void PickCancel_Click(object sender, RoutedEventArgs e) => ClosePicker();

    void AcceptPick()
    {
        if (_picking is null || PickList.SelectedItem is not Product p) return;
        Confirm(_picking, p);
        ClosePicker();
    }

    /// <summary>Такого товару в ARM немає. Стару пару забуваємо, інакше вона знову підставить не той товар.</summary>
    void PickNew_Click(object sender, RoutedEventArgs e)
    {
        if (_picking is not { } row) return;
        var keys = InvoiceMatcher.PairKeys(_invoice!.Supplier, row.Line).ToHashSet();
        foreach (var pair in App.State.Store.LoadPairList()) App.State.Store.DeletePair(pair with { Rows = pair.Rows.Where(r => keys.Contains(r.Key)).ToList() });
        row.MarkNew(App.State.ExportedAt);
        ClosePicker();
        Refresh();
    }

    IEnumerable<InvoiceLine> NewLines() => _rows.Where(r => r.Kind == "new").Select(r => r.Line);
    void New_Click(object sender, RoutedEventArgs e) => NewView.Open(NewLines());

    void ClosePicker() { _picking = null; Picker.Visibility = Visibility.Collapsed; }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var file = Path.Combine(AppPaths.ExportDir, $"Прихід {FileId()} {DateTime.Now:yyyy-MM-dd HH-mm}.csv");
        var sb = new StringBuilder();
        void Row(params string[] cells) => sb.AppendLine(string.Join(";", cells));
        Row("Код в ARM", "Назва в ARM", "Кількість", "Од.", "Закупка", "Сума", "Ціна продажу (не змінюється)", "У накладній", "Стан");
        foreach (var r in _rows)
            Row(Code(r.ArmCode), Q(r.Match.Product?.Name), $"{r.Line.Quantity:0.###}", Q(r.Line.Unit), r.Cost, $"{InvoiceChecks.LineSum(r.Line):0.00}",
                r.ArmPrice, Q(r.Line.SupplierName), Q(r.StateText));
        try { File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowToast("Файл не збережено. " + ex.Message, null); return; }
        var open = _rows.Count(r => r.Kind != "ok");
        ShowToast($"Збережено у файл «{Path.GetFileName(file)}». {(open > 0 ? $"Не підтверджено рядків: {open}. " : "")}В ARM нічого не змінено.", file);
    }

    /// <summary>Експорт номенклатури старший за добу міг відстати від цін в ARM, а накладна поверне старі ціни.</summary>
    static readonly TimeSpan PricesFresh = TimeSpan.FromHours(24);

    void Upm_Click(object sender, RoutedEventArgs e)
    {
        var open = _rows.Count(r => r.Kind != "ok");
        if (open > 0)
        {
            var fresh = NewLines().Count();
            ShowToast($"Спершу підтвердьте товари: лишилося {open}." + (fresh > 0 ? $" Немає в ARM: {fresh}. Натисніть «Нові товари», там написано, що зробити." : ""), null);
            return;
        }
        if (_rows.FirstOrDefault(r => r.Problem.Length > 0) is { } bad) { ShowToast($"Виправте рядок «{bad.SupplierName}»: {bad.Problem}.", null); return; }
        if (App.State.ExportedAt is not { } at || DateTime.Now - at > PricesFresh)
        {
            ShowToast("Потрібні сьогоднішні ціни з ARM, інакше накладна може повернути старі. Зробіть у складі Сервіс → Експорт → Excel, укажіть файл у «Налаштуваннях» і повторіть.", null);
            return;
        }
        PostingWindow.Open(_invoice!, _rows.Sum(r => Math.Round((r.Line.Quantity ?? 0) * (r.Line.Cost ?? 0), 2, MidpointRounding.AwayFromZero)),
            _rows.Sum(r => (r.Line.Quantity ?? 0) * r.Match.Product!.Price), FindRepeat());
    }

    async void CreateUpm(Posting posting)
    {
        UpmBtn.IsEnabled = false;
        try
        {
            var cards = await Task.Run(App.State.Arm.LoadCards);
            var data = UpmFile.Write(UpmFile.Lines(_rows.Select(r => (r.Line, r.Match.Product!)), cards));
            var file = Path.Combine(AppPaths.ExportDir, $"Накладна {FileId()} {DateTime.Now:yyyy-MM-dd HH-mm}.UPM");
            File.WriteAllBytes(file, data);
            App.State.Store.SaveMadeInvoice(new(_invoice!.Supplier, _invoice.Number, _invoice.Date, _invoice.Total, Path.GetFileName(file), DateTime.Now));
            var warn = "";
            if (InvoiceChecks.TotalDifference(_invoice!) is { } diff && diff != 0) warn += $"Увага: сума рядків не збігається з підсумком накладної на {diff:N2} грн.";
            // Категорію й позначку «без знижки» беремо з копії бази каси; у нового товару їх там ще немає, і у файлі стоять нулі.
            var noCard = _rows.Select(r => r.Match.Product!).Where(p => !cards.ContainsKey(p.Code)).Select(p => p.Name).Distinct().ToList();
            if (noCard.Count > 0) warn += $"{(warn.Length > 0 ? " " : "")}Немає в копії каси: {string.Join(", ", noCard)}. Після імпорту перевірте в ARM категорію цих товарів.";
            // Якщо закупку в картці не оновлювати, ARM лишить і стару націнку.
            var drops = posting.Cost == CostUpdate.Keep ? new List<MarkupDrop>()
                : MarkupCheck.Find(_rows.Select(r => (r.Match.Product!, r.Line.Cost ?? 0)), App.State.Settings.MinMarkupPercent);
            PostingWindow.ShowDone(posting, file, warn, drops);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException) { PostingWindow.Close(); ShowToast("Файл не збережено. " + ex.Message, null); }
        finally { UpmBtn.IsEnabled = true; }
    }

    string FileId() => string.Concat((_invoice!.Number ?? "без номера").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));

    static string Q(string? s) => "\"" + Safe(s ?? "").Replace("\"", "\"\"") + "\"";

    /// <summary>Назви прийшли з чужого документа: Excel не повинен сприйняти їх як формулу.</summary>
    static string Safe(string s) => s.Length > 0 && "=+-@".Contains(s[0]) ? "'" + s : s;

    /// <summary>Код як текст, інакше Excel зіпсує довгі коди й нулі на початку.</summary>
    static string Code(string s) => s.Length == 0 ? "" : s.All(char.IsLetterOrDigit) ? $"\"=\"\"{s}\"\"\"" : Q(s);

    void ShowToast(string text, string? file)
    {
        _lastFile = file;
        ToastText.Text = text;
        ToastOpen.Visibility = file is null ? Visibility.Collapsed : Visibility.Visible;
        Toast.Visibility = Visibility.Visible;
    }

    void ToastClose_Click(object sender, RoutedEventArgs e) => Toast.Visibility = Visibility.Collapsed;

    void ToastOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_lastFile is not null && File.Exists(_lastFile))
        {
            Process.Start(new ProcessStartInfo(_lastFile) { UseShellExecute = true });
        }
    }
}
