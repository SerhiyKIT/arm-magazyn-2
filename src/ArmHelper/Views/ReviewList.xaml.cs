using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

public enum ColKind { Bold, Muted, Mono, Edit, Text }

/// <summary>Колонка таблиці виправлень: заголовок, поле FixRow, вигляд, ширина.</summary>
public sealed record Col(string Header, string Path, ColKind Kind, DataGridLength Width);

/// <summary>
/// Спільний екран списку виправлень: «таблетки»-фільтри, пошук, галочки, правка пропозиції,
/// підтвердження перед дією, збереження у файл для Excel. Назви можна змінити й прямо в ARM.
/// </summary>
public partial class ReviewList : UserControl
{
    readonly ObservableCollection<FixRow> _rows = new();
    readonly ListCollectionView _view;
    string _kind = "all";
    bool _askAll, _askArm, _askReal, _askFile, _busy;
    /// <summary>Чи можна змінювати ці дані прямо в ARM (зараз лише назви товарів).</summary>
    /// <summary>Назви змінюються по одній, тому великий список ділимо на частини.</summary>
    const int MaxNames = 200;
    public bool WritesNames { get; init; }
    string? _lastFile;
    string _what = "";
    string _filePrefix = "Список";
    string[] _csvHeader = Array.Empty<string>();
    Func<FixRow, string[]> _csvRow = _ => Array.Empty<string>();
    Func<string> _emptyText = () => "";

    public ReviewList()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = o => Visible((FixRow)o) };
        Table.ItemsSource = _view;
    }

    public void Configure(string title, string subtitle, string note, (string key, string label)[] chips, Col[] cols,
        string what, string filePrefix, string[] csvHeader, Func<FixRow, string[]> csvRow, Func<string> emptyText)
    {
        Head.Text = title; Sub.Text = subtitle; Note.Text = note;
        _what = what; _filePrefix = filePrefix; _csvHeader = csvHeader; _csvRow = csvRow; _emptyText = emptyText;
        Note.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;

        foreach (var (key, label) in chips)
        {
            var rb = new RadioButton { Style = (Style)FindResource("Chip"), GroupName = "f" + GetHashCode(), Content = label, Tag = (key, label), IsChecked = key == "all", Margin = new Thickness(0, 0, 10, 8) };
            rb.Checked += (_, _) => { _kind = key; Refresh(); };
            Chips.Children.Add(rb);
        }
        foreach (var c in cols) Table.Columns.Add(Column(c));
    }

    DataGridColumn Column(Col c)
    {
        FrameworkElementFactory f;
        if (c.Kind == ColKind.Edit)
        {
            f = new FrameworkElementFactory(typeof(TextBox));
            f.SetValue(StyleProperty, FindResource("Inp"));
            f.SetBinding(TextBox.TextProperty, new Binding(c.Path) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            f.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, c.Header);
        }
        else
        {
            f = new FrameworkElementFactory(typeof(TextBlock));
            f.SetBinding(TextBlock.TextProperty, new Binding(c.Path));
            f.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            switch (c.Kind)
            {
                case ColKind.Bold: f.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold); break;
                case ColKind.Muted:
                    f.SetValue(TextBlock.FontSizeProperty, 14.0);
                    f.SetValue(TextBlock.ForegroundProperty, FindResource("Muted"));
                    break;
                case ColKind.Mono:
                    f.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
                    f.SetValue(TextBlock.FontSizeProperty, 14.0);
                    f.SetValue(TextBlock.ForegroundProperty, FindResource("Muted"));
                    break;
            }
        }
        return new DataGridTemplateColumn
        {
            Header = c.Header, Width = c.Width, SortMemberPath = c.Path,
            CellTemplate = new DataTemplate { VisualTree = f },
        };
    }

    public void SetRows(IEnumerable<FixRow> rows)
    {
        _rows.Clear();
        foreach (var r in rows)
        {
            if (WritesNames && !App.State.ArmTest) r.Selected = false; // у справжню базу йде лише те, що людина позначила сама
            r.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FixRow.Selected)) UpdateCounts(); };
            _rows.Add(r);
        }
        // Кількість у кожній «таблетці»: «Одиниці (120)».
        foreach (var rb in Chips.Children.OfType<RadioButton>())
        {
            var (key, label) = ((string, string))rb.Tag;
            var n = key == "all" ? _rows.Count : _rows.Count(r => r.Kind.Split(' ').Contains(key));
            rb.Content = $"{label} ({n})";
        }
        Refresh();
    }

    bool Visible(FixRow r)
    {
        if (_kind != "all" && !r.Kind.Split(' ').Contains(_kind)) return false;
        var q = Search?.Text.Trim();
        return string.IsNullOrEmpty(q) || r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || r.New.Contains(q, StringComparison.CurrentCultureIgnoreCase) || r.Code.Contains(q);
    }

    void Refresh() { _view.Refresh(); UpdateCounts(); }

    void UpdateCounts()
    {
        var sel = _rows.Count(r => r.Selected);
        SelInfo.Text = $"Вибрано: {sel} з {_rows.Count}";
        AllBtn.Content = $"Зберегти все у файл ({_rows.Count})";
        SelBtn.Content = $"Зберегти вибране ({sel})";
        AllBtn.IsEnabled = _rows.Count > 0;
        SelBtn.IsEnabled = sel > 0;
        if (WritesNames)
        {
            ArmBtn.Visibility = Visibility.Visible;
            SelBtn.Style = (Style)FindResource("Btn");
            ArmWriteUi.Button(ArmBtn, sel, _busy);
        }
        var shown = _view.Cast<FixRow>().ToList();
        AllBox.IsChecked = shown.Count > 0 && shown.All(r => r.Selected);
        Empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _rows.Count == 0 ? _emptyText() : "За цим фільтром нічого не знайдено.";
    }

    void Search_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    void AllBox_Click(object sender, RoutedEventArgs e)
    {
        var v = AllBox.IsChecked == true;
        foreach (var r in _view.Cast<FixRow>()) r.Selected = v;
    }

    void AllBtn_Click(object sender, RoutedEventArgs e) => AskFor(true);
    void SelBtn_Click(object sender, RoutedEventArgs e) => AskFor(false);

    IEnumerable<FixRow> Chosen() => _askAll ? _rows : _rows.Where(r => r.Selected);

    void AskFor(bool all)
    {
        _askAll = all; _askArm = false;
        AskTitle.Text = "Зберегти список у файл?";
        AskText.Text = $"Що зберігаємо: {_what}. Кількість: {Chosen().Count()}.\nУсе буде збережено саме так, як показано в таблиці.";
        AskNote.Text = "Список збережеться у файл, який відкривається в Excel. В ARM нічого не зміниться."; AskYes.Content = "Так, зберегти";
        Ask.Visibility = Visibility.Visible;
    }

    void AskNo_Click(object sender, RoutedEventArgs e) => Ask.Visibility = Visibility.Collapsed;

    void Arm_Click(object sender, RoutedEventArgs e)
    {
        _askAll = false; _askArm = true; _askReal = App.State.ArmReal; _askFile = !App.State.ArmSignedIn;
        if (_askFile && App.State.ArmFileBlocked(false) is { } why) { _lastFile = null; Say(why); return; }
        var rows = Chosen().Take(MaxNames).ToList();
        AskTitle.Text = _askFile ? "Створити файл назв для імпорту в ARM?" : ArmWriteUi.Title("назви", _askReal);
        AskText.Text = ArmWriteUi.Sample(rows.Select(r => $"{r.Old} → {r.New}"));
        AskNote.Text = (Chosen().Count() > MaxNames ? $"За один раз змінюється до {MaxNames} назв, решта лишиться у списку. " : "") + (_askFile ? ArmWriteUi.FileNote : ArmWriteUi.Note(_askReal));
        AskYes.Content = _askFile ? $"Так, створити файл ({rows.Count})" : $"Так, змінити назви ({rows.Count})";
        Ask.Visibility = Visibility.Visible;
    }

    async Task WriteArm()
    {
        var rows = Chosen().Take(MaxNames).ToList();
        _busy = true; UpdateCounts();
        var edits = rows.Select(r => new ArmEdit(r.Code, r.Name, r.Old, r.New)).ToList();
        if (_askFile)
        {
            var (note, path) = await ArmWriteUi.SaveFileAsync(false, edits);
            _busy = false; Refresh();
            _lastFile = path;
            Say(note);
            return;
        }
        var (done, text, log) = await ArmWriteUi.RunAsync(false, _askReal, edits, Say);
        foreach (var r in _rows.Where(r => done.Contains(r.Code)).ToList()) _rows.Remove(r);
        _busy = false; Refresh();
        _lastFile = log;
        Say(text);
    }

    void Say(string text) { ToastText.Text = text; Toast.Visibility = Visibility.Visible; }

    async void AskYes_Click(object sender, RoutedEventArgs e)
    {
        Ask.Visibility = Visibility.Collapsed;
        if (_askArm) { await WriteArm(); return; }
        var rows = Chosen().ToList();
        var file = Path.Combine(AppPaths.ExportDir, $"{_filePrefix} {DateTime.Now:yyyy-MM-dd HH-mm}.csv");
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(";", _csvHeader.Select(Q)));
        foreach (var r in rows) sb.AppendLine(string.Join(";", _csvRow(r).Select(Q)));
        File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
        _lastFile = file;
        ToastText.Text = $"Збережено {rows.Count} рядків у файл «{Path.GetFileName(file)}». В ARM нічого не змінено.";
        Toast.Visibility = Visibility.Visible;
    }

    static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

    void ToastClose_Click(object sender, RoutedEventArgs e) => Toast.Visibility = Visibility.Collapsed;

    void ToastOpen_Click(object sender, RoutedEventArgs e)
    {
        if (_lastFile is not null && File.Exists(_lastFile))
            Process.Start(new ProcessStartInfo(_lastFile) { UseShellExecute = true });
    }
}
