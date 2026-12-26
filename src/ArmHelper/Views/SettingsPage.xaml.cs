using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ArmHelper.Core.Models;
using ArmHelper.Core.Services;
using Microsoft.Win32;

namespace ArmHelper.Views;

/// <summary>Екран «Налаштування»: ШІ та його ключ, мережі для порівняння, правило ціни, база ARM, розмір тексту.</summary>
public partial class SettingsPage : UserControl
{
    readonly Dictionary<string, CheckBox> _chains = new();
    string _provider = AiKeyCheck.Gemini;
    bool _keyDirty, _loading;

    public SettingsPage()
    {
        InitializeComponent();
        foreach (var c in Chains.All)
        {
            var cb = new CheckBox { Content = Chains.Title(c), FontSize = 16, Margin = new Thickness(0, 6, 26, 6), VerticalContentAlignment = VerticalAlignment.Center };
            cb.Click += (_, _) => Dirty();
            _chains[c] = cb;
            ChainsPanel.Children.Add(cb);
        }
        Fill();
    }

    void Fill()
    {
        _loading = true;
        var s = App.State.Settings;
        foreach (var (c, cb) in _chains) cb.IsChecked = s.IsEnabled(c);
        Markup.Text = s.MinMarkupPercent.ToString("0.##", CultureInfo.CurrentCulture);
        Below.Text = s.BelowAverage.ToString("0.##", CultureInfo.CurrentCulture);
        DbPath.Text = s.ArmDatabasePath;
        ExportPath.Text = s.ArmExportPath ?? "";
        (s.BigText ? TextBig : TextNormal).IsChecked = true;
        (s.AiProvider == AiKeyCheck.Claude ? AiClaude : AiGemini).IsChecked = true;
        LoadKey(s.AiProvider == AiKeyCheck.Claude ? AiKeyCheck.Claude : AiKeyCheck.Gemini);
        SavedMsg.Text = "";
        (App.State.ArmReal ? ArmRealChip : ArmTestChip).IsChecked = true;
        _loading = false;
        ShowArm();
    }

    void LoadKey(string provider)
    {
        _provider = provider;
        var key = SecretStore.Load(provider) ?? "";
        var was = _loading; _loading = true;
        KeyHidden.Password = key; KeyShown.Text = key;
        _loading = was;
        _keyDirty = false;
        KeyLabel.Text = provider == AiKeyCheck.Claude ? "Ключ Claude API" : "Ключ Gemini API";
        AiHint.Text = provider == AiKeyCheck.Claude
            ? "Ключ створюється на console.anthropic.com (платно, за використання)."
            : "Рекомендовано для початку: безкоштовний ключ створюється на aistudio.google.com → «Get API key».";
        TestMsg.Text = key.Length > 0 ? "Ключ збережено на цьому комп'ютері." : "Ключ ще не додано.";
        TestMsg.Foreground = (Brush)FindResource("Muted");
    }

    string Key => KeyShown.Visibility == Visibility.Visible ? KeyShown.Text.Trim() : KeyHidden.Password.Trim();

    void Ai_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || !IsInitialized) return;
        LoadKey(sender == AiClaude ? AiKeyCheck.Claude : AiKeyCheck.Gemini);
        Dirty();
    }

    void Key_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _keyDirty = true;
        TestMsg.Text = "";
        Dirty();
    }

    void ShowKey_Click(object sender, RoutedEventArgs e)
    {
        _loading = true;
        if (KeyShown.Visibility == Visibility.Visible)
        {
            KeyHidden.Password = KeyShown.Text;
            KeyShown.Visibility = Visibility.Collapsed; KeyHidden.Visibility = Visibility.Visible;
            ShowBtn.Content = "Показати";
        }
        else
        {
            KeyShown.Text = KeyHidden.Password;
            KeyHidden.Visibility = Visibility.Collapsed; KeyShown.Visibility = Visibility.Visible;
            ShowBtn.Content = "Сховати";
        }
        _loading = false;
    }

    async void TestKey_Click(object sender, RoutedEventArgs e)
    {
        TestBtn.IsEnabled = false;
        TestMsg.Foreground = (Brush)FindResource("Muted");
        TestMsg.Text = "Перевіряю…";
        var (ok, msg) = await AiKeyCheck.TestAsync(_provider, Key);
        TestMsg.Text = msg + (ok && _keyDirty ? " Натисніть «Зберегти», щоб запам'ятати його." : "");
        TestMsg.Foreground = ok ? new SolidColorBrush(Color.FromRgb(0x0E, 0x7A, 0x0D)) : new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E));
        TestBtn.IsEnabled = true;
    }

    // ---------- Вхід в ARM ----------

    void ShowArm()
    {
        var st = App.State;
        var real = ArmRealChip.IsChecked == true;
        ArmStatus.Text = st.ArmReal ? "Ви ввійшли у СПРАВЖНЮ базу магазину. Зміни цін і назв одразу діятимуть у магазині."
            : st.ArmTest ? "Ви ввійшли в тестову базу. Справжня база не змінюється." : "Вхід не виконано: програма нічого не змінює в ARM.";
        ArmStatus.Foreground = (Brush)FindResource(st.ArmReal ? "WarnText" : "Text");
        ArmHint.Text = real
            ? "Ключ видає адміністратору програма «Склад»: меню «Інформація про ліцензію», кнопка отримання ключа API. Ключ відкриває всю базу, тому нікому його не надсилайте. Він зберігається лише на цьому комп'ютері, у сховищі паролів Windows. Перед першими змінами зробіть у «Складі» «Сервіс → Резервна копія»."
            : "Окремий файл на цьому комп'ютері з копією товарів. Тут можна безпечно спробувати зміну цін і назв: запити до ARM не надсилаються.";
        ArmKeyPanel.Visibility = real ? Visibility.Visible : Visibility.Collapsed;
        ArmResetBtn.Visibility = !real && st.ArmTest ? Visibility.Visible : Visibility.Collapsed;
        ArmOutBtn.Visibility = st.ArmSignedIn ? Visibility.Visible : Visibility.Collapsed;
    }

    void Arm_Checked(object sender, RoutedEventArgs e) { if (!_loading && IsInitialized) { ArmMsg.Text = ""; ShowArm(); } }

    async Task ArmDo(Func<Task> action, string done)
    {
        ArmInBtn.IsEnabled = ArmResetBtn.IsEnabled = ArmOutBtn.IsEnabled = false;
        ArmMsg.Foreground = (Brush)FindResource("Muted"); ArmMsg.Text = "Зачекайте…";
        try
        {
            await action();
            ArmMsg.Foreground = new SolidColorBrush(Color.FromRgb(0x0E, 0x7A, 0x0D)); ArmMsg.Text = done;
        }
        catch (Exception ex) { ArmMsg.Foreground = (Brush)FindResource("WarnText"); ArmMsg.Text = ex.Message; }
        ArmInBtn.IsEnabled = ArmResetBtn.IsEnabled = ArmOutBtn.IsEnabled = true;
        ShowArm();
    }

    async void ArmIn_Click(object sender, RoutedEventArgs e)
    {
        if (ArmRealChip.IsChecked == true)
            await ArmDo(async () => { await App.State.SignInRealAsync(ArmKey.Password); ArmKey.Clear(); }, "Ключ працює, вхід виконано. У базі нічого не змінено.");
        else await ArmDo(() => App.State.SignInTestAsync(false), "Вхід у тестову базу виконано.");
    }

    async void ArmReset_Click(object sender, RoutedEventArgs e) =>
        await ArmDo(() => App.State.SignInTestAsync(true), "Тестову базу заповнено заново.");

    async void ArmOut_Click(object sender, RoutedEventArgs e) =>
        await ArmDo(() => { App.State.SignOutArm(); return Task.CompletedTask; }, "Ви вийшли. Ключ видалено з цього комп'ютера.");

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Файл бази ARM (local.mdb)", Filter = "База ARM (*.mdb)|*.mdb|Усі файли|*.*",
            FileName = Path.GetFileName(DbPath.Text),
        };
        try { if (Directory.Exists(Path.GetDirectoryName(DbPath.Text))) dlg.InitialDirectory = Path.GetDirectoryName(DbPath.Text); } catch { }
        if (dlg.ShowDialog() == true) DbPath.Text = dlg.FileName;
    }

    void BrowseExport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Файл експорту номенклатури з ARM", Filter = "Excel (*.xls;*.xlsx)|*.xls;*.xlsx|Усі файли|*.*" };
        if (dlg.ShowDialog() == true) ExportPath.Text = dlg.FileName;
    }

    void ClearExport_Click(object sender, RoutedEventArgs e) => ExportPath.Text = "";

    void Any_Changed(object sender, RoutedEventArgs e) => Dirty();

    void Dirty() { if (!_loading && SavedMsg is not null) { SavedMsg.Text = ""; } }

    static bool Num(string text, out decimal v) =>
        decimal.TryParse(text.Replace('.', ',').Replace("%", "").Replace("₴", "").Trim(), NumberStyles.Number,
            CultureInfo.GetCultureInfo("uk-UA"), out v) && v >= 0;

    async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!Num(Markup.Text, out var markup) || markup > 500) { Fail("Мінімальна націнка має бути числом від 0 до 500."); return; }
        if (!Num(Below.Text, out var below) || below > 1000) { Fail("«Нижче середньої ціни на» має бути числом у гривнях."); return; }
        var path = DbPath.Text.Trim();
        if (!File.Exists(path)) { Fail("Файл бази ARM не знайдено за цим шляхом."); return; }

        try
        {
            if (_keyDirty)
            {
                if (Key.Length > 0) SecretStore.Save(_provider, Key); else SecretStore.Delete(_provider);
                _keyDirty = false;
            }
        }
        catch (Exception ex) { Fail(ex.Message); return; }

        var export = ExportPath.Text.Trim();
        if (export.Length > 0 && !File.Exists(export)) { Fail("Файл експорту не знайдено за цим шляхом."); return; }

        var s = App.State.Settings;
        var dbChanged = !string.Equals(s.ArmDatabasePath, path, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(s.ArmExportPath ?? "", export, StringComparison.OrdinalIgnoreCase);
        s.ArmExportPath = export.Length > 0 ? export : null;
        s.MinMarkupPercent = markup;
        s.BelowAverage = below;
        s.ArmDatabasePath = path;
        s.EnabledChains = _chains.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
        s.AiProvider = _provider;
        s.BigText = TextBig.IsChecked == true;
        s.Save();

        SavedMsg.Foreground = new SolidColorBrush(Color.FromRgb(0x0E, 0x7A, 0x0D));
        SavedMsg.Text = dbChanged ? "Налаштування збережено. Перечитую базу ARM…" : "Налаштування збережено.";
        await App.State.ApplySettingsAsync(dbChanged);
        if (dbChanged)
            SavedMsg.Text = App.State.LoadError is { } err ? "Налаштування збережено, але базу не прочитано: " + err : "Налаштування збережено, базу ARM перечитано.";
    }

    void Fail(string text)
    {
        SavedMsg.Foreground = (Brush)FindResource("WarnText");
        SavedMsg.Text = text;
    }
}
