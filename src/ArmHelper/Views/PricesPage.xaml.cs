using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

/// <summary>
/// Екран «Ціни конкурентів». Лише читання: ціни в ARM не змінюються,
/// вибрані пропозиції зберігаються у файл для Excel.
/// </summary>
public partial class PricesPage : UserControl
{
    readonly ObservableCollection<PriceRow> _rows = new();
    readonly ListCollectionView _view;
    CancellationTokenSource? _cts;
    bool _askAll, _askArm, _askReal, _askFile, _busy;
    string? _lastFile;

    public PricesPage()
    {
        InitializeComponent();
        _view = new ListCollectionView(_rows) { Filter = o => Visible((PriceRow)o) };
        Table.ItemsSource = _view;
        var st = App.State.Settings;
        RuleNote.Text = $"Найнижча ціна серед мереж виділена. Пропозиція: на {st.BelowAverage:0.##} ₴ нижче середньої ціни мереж (з копійками ,90), " +
                        $"але не нижче закупки + {st.MinMarkupPercent:0.##}%. Сільпо, Metro і Novus — точний збіг за штрихкодом; АТБ і Фора штрихкодів не показують, тому товар шукається за назвою і фасуванням. " +
                        "Наведіть мишу на ціну мережі, щоб побачити, який саме товар знайдено.";
        App.State.Changed += () => Dispatcher.Invoke(Reload);
        Reload();
    }

    void Reload()
    {
        _rows.Clear();
        foreach (var s in App.State.Suggestions)
        {
            var r = new PriceRow(s) { Selected = App.State.ArmTest }; // у справжню базу йде лише те, що людина позначила сама
            r.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PriceRow.Selected)) UpdateCounts(); };
            _rows.Add(r);
        }
        var st = App.State;
        Subtitle.Text = st.LastMarketCheck is { } t
            ? $"Перевірено {t:dd.MM.yyyy 'о' HH:mm} · Сільпо, Metro, Novus за штрихкодом · АТБ, Фора за назвою"
            : _rows.Count > 0 ? "Повну перевірку не завершено, показано те, що встигли знайти"
            : "Ціни мереж ще не перевірялись. Натисніть «Перевірити зараз».";
        UpdateCounts();
    }

    bool Visible(PriceRow r)
    {
        if (FUp?.IsChecked == true && r.Kind != SuggestionKind.WeAreHigher) return false;
        if (FLow?.IsChecked == true && r.Kind != SuggestionKind.CanRaise) return false;
        var q = Search?.Text.Trim();
        return string.IsNullOrEmpty(q)
               || r.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
               || r.Code.Contains(q);
    }

    IEnumerable<PriceRow> Shown => _view.Cast<PriceRow>();

    void UpdateCounts()
    {
        var sel = _rows.Count(r => r.Selected);
        SelInfo.Text = $"Вибрано: {sel} з {_rows.Count}";
        AllBtn.Content = $"Зберегти все у файл ({_rows.Count})";
        SelBtn.Content = $"Зберегти вибране ({sel})";
        AllBtn.IsEnabled = _rows.Count > 0 && _cts is null;
        SelBtn.IsEnabled = sel > 0 && _cts is null;
        ArmWriteUi.Button(ArmBtn, sel, _cts is not null || _busy);
        var shown = Shown.ToList();
        AllBox.IsChecked = shown.Count > 0 && shown.All(r => r.Selected);

        Empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = App.State.LoadError is { } err ? "Базу ARM не прочитано: " + err
            : App.State.Products.Count == 0 ? "Читаю базу ARM…"
            : App.State.LastMarketCheck is null ? "Ще немає даних про ціни мереж.\nНатисніть «Перевірити зараз» угорі праворуч."
            : _rows.Count == 0 ? "Пропозицій немає: ваші ціни близькі до цін мереж."
            : "За цим фільтром нічого не знайдено.";
    }

    void Filter_Checked(object sender, RoutedEventArgs e) { if (IsLoaded) { _view.Refresh(); UpdateCounts(); } }
    void Search_TextChanged(object sender, TextChangedEventArgs e) { _view.Refresh(); UpdateCounts(); }

    void AllBox_Click(object sender, RoutedEventArgs e)
    {
        var v = AllBox.IsChecked == true;
        foreach (var r in Shown) r.Selected = v;
    }

    void RowBox_Click(object sender, RoutedEventArgs e) => UpdateCounts();

    // ---------- Перевірка цін у мережах ----------

    async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (App.State.Products.Count == 0) { await App.State.LoadAsync(); if (App.State.Products.Count == 0) return; }
        _cts = new CancellationTokenSource();
        CheckBtn.IsEnabled = false;
        StopBtn.Visibility = Visibility.Visible;
        UpdateCounts();
        var net = 0;
        var running = new SortedDictionary<string, int>(); // мережі без штрихкодів, каталог яких ще збирається → %
        void Show() => CheckBtn.Content = $"Перевіряю… мережі {net}%" + string.Concat(running.Select(r => $" · {Chains.Title(r.Key)} {r.Value}%"));
        var progress = new Progress<(int done, int total)>(p => { net = p.done * 100 / Math.Max(1, p.total); Show(); });
        var notes = new List<string>();
        try
        {
            CheckBtn.Content = "Перевіряю мережі…";
            await App.State.LoadAsync(); // свіжа копія бази ARM
            var ct = _cts.Token;
            // Каталоги АТБ і Фори збираються паралельно; помилка одного не зупиняє інші мережі.
            async Task Catalog(string chain)
            {
                running[chain] = 0;
                var catalogProgress = new Progress<(int done, int total)>(p =>
                {
                    if (running.ContainsKey(chain)) { running[chain] = p.done * 100 / Math.Max(1, p.total); Show(); }
                });
                try
                {
                    var (items, complete) = await App.State.LoadCatalogAsync(chain, catalogProgress, ct);
                    await App.State.ApplyCatalogAsync(chain, items, complete);
                    notes.Add($" {Chains.Title(chain)}: знайдено за назвою {App.State.Matched[chain]} товарів.");
                }
                catch (Exception ex) { notes.Add($"\n{Chains.Title(chain)} не перевірено: {ex.Message}."); }
                finally { running.Remove(chain); Show(); }
            }
            var catalogs = Task.WhenAll(Chains.All.Where(c => Chains.ByName(c) && App.State.Settings.IsEnabled(c)).Select(Catalog).ToList());
            try { await App.State.CheckMarketAsync(progress, ct); }
            finally { await catalogs; }
            ShowToast($"Готово. Пропозицій змін ціни: {App.State.Suggestions.Count}." + string.Concat(notes), null);
        }
        catch (OperationCanceledException)
        {
            ShowToast($"Перевірку зупинено. Показано все, що встигли знайти: {App.State.Suggestions.Count} пропозицій.", null);
        }
        catch (Exception ex)
        {
            ShowToast("Не вдалося перевірити ціни: " + ex.Message, null);
        }
        finally
        {
            _cts.Dispose(); _cts = null;
            CheckBtn.Content = "Перевірити зараз";
            CheckBtn.IsEnabled = true;
            StopBtn.Visibility = Visibility.Collapsed;
            UpdateCounts();
        }
    }

    void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    // ---------- Збереження у файл (з підтвердженням) ----------

    void ApplyAll_Click(object sender, RoutedEventArgs e) => AskFor(true);
    void ApplySel_Click(object sender, RoutedEventArgs e) => AskFor(false);

    void AskFor(bool all)
    {
        _askAll = all; _askArm = false;
        var rows = Chosen().ToList();
        var bad = rows.Count(r => r.NewPriceValue is null);
        AskText.Text = $"Що зберігаємо: нові ціни. Кількість товарів: {rows.Count}." +
                       (bad > 0 ? $"\nУ {bad} рядках ціна введена з помилкою — їх буде пропущено." : "") +
                       "\nУсе буде збережено саме так, як показано в таблиці.";
        AskTitle.Text = "Зберегти список нових цін?"; AskYes.Content = "Так, зберегти";
        AskNote.Text = "Список збережеться у файл, який відкривається в Excel. В ARM нічого не зміниться.";
        Ask.Visibility = Visibility.Visible;
    }

    IEnumerable<PriceRow> Chosen() => _askAll ? _rows : _rows.Where(r => r.Selected);

    void AskNo_Click(object sender, RoutedEventArgs e) => Ask.Visibility = Visibility.Collapsed;

    // ---------- Запис в ARM ----------

    void Arm_Click(object sender, RoutedEventArgs e)
    {
        _askAll = false; _askArm = true; _askReal = App.State.ArmReal; _askFile = !App.State.ArmSignedIn;
        if (_askFile && App.State.ArmFileBlocked(true) is { } why) { ShowToast(why, null); return; }
        var rows = Chosen().ToList();
        var good = rows.Where(r => r.NewPriceValue is not null).ToList();
        if (good.Count == 0) { ShowToast("Немає рядків з правильною новою ціною.", null); return; }
        AskTitle.Text = _askFile ? "Створити файл цін для імпорту в ARM?" : ArmWriteUi.Title("ціни", _askReal);
        AskText.Text = ArmWriteUi.Sample(good.Select(r => $"{r.Name}: {r.Our} → {PriceRow.Money(r.NewPriceValue!.Value)}"))
                       + (rows.Count > good.Count ? $"\nУ {rows.Count - good.Count} рядках ціна введена з помилкою — їх буде пропущено." : "");
        AskNote.Text = _askFile ? ArmWriteUi.FileNote : ArmWriteUi.Note(_askReal);
        AskYes.Content = _askFile ? $"Так, створити файл ({good.Count})" : $"Так, змінити ціни ({good.Count})";
        Ask.Visibility = Visibility.Visible;
    }

    async Task WriteArm()
    {
        var rows = Chosen().Where(r => r.NewPriceValue is not null).ToList();
        _busy = true; UpdateCounts();
        var edits = rows.Select(r => new ArmEdit(r.Code, r.Name, ArmWriter.PriceText(r.S.Product.Price), ArmWriter.PriceText(r.NewPriceValue!.Value))).ToList();
        if (_askFile)
        {
            var (note, file) = await ArmWriteUi.SaveFileAsync(true, edits);
            _busy = false; UpdateCounts();
            ShowToast(note, file);
            return;
        }
        var (done, text, log) = await ArmWriteUi.RunAsync(true, _askReal, edits, t => ShowToast(t, null));
        foreach (var r in _rows.Where(r => done.Contains(r.Code)).ToList()) _rows.Remove(r);
        _busy = false; UpdateCounts();
        ShowToast(text, log);
    }

    async void AskYes_Click(object sender, RoutedEventArgs e)
    {
        Ask.Visibility = Visibility.Collapsed;
        if (_askArm) { await WriteArm(); return; }
        var rows = Chosen().Where(r => r.NewPriceValue is not null).ToList();
        var file = Path.Combine(AppPaths.ExportDir, $"Нові ціни {DateTime.Now:yyyy-MM-dd HH-mm}.csv");
        File.WriteAllText(file, ToCsv(rows), new UTF8Encoding(true));
        ShowToast($"Збережено {rows.Count} цін у файл «{Path.GetFileName(file)}». В ARM нічого не змінено.", file);
    }

    static string ToCsv(IEnumerable<PriceRow> rows)
    {
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var uk = CultureInfo.GetCultureInfo("uk-UA");
        string N(decimal? v) => v?.ToString("0.00", uk) ?? "";
        var sb = new StringBuilder();
        sb.AppendLine("Штрихкод;Назва;Наша ціна;Нова ціна;Різниця;АТБ;Фора;Сільпо;Metro;Novus;Причина");
        foreach (var r in rows)
        {
            decimal? Chain(string c) => r.S.Market.TryGetValue(c, out var m) ? m.Price : null;
            var nv = r.NewPriceValue!.Value;
            sb.AppendLine(string.Join(";", Q(r.Code), Q(r.Name), N(r.S.Product.Price), N(nv), N(nv - r.S.Product.Price),
                N(Chain(Chains.Atb)), N(Chain(Chains.Fora)), N(Chain(Chains.Silpo)), N(Chain(Chains.Metro)), N(Chain(Chains.Novus)), Q(r.Reason)));
        }
        return sb.ToString();
    }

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
            Process.Start(new ProcessStartInfo(_lastFile) { UseShellExecute = true });
    }
}
