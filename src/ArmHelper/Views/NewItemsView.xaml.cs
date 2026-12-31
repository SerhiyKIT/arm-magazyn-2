using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArmHelper.Core.Services;
using Microsoft.Win32;

namespace ArmHelper.Views;

/// <summary>Нові товари з накладної: які картки завести в ARM, і повторне читання експорту без перезапуску програми.</summary>
public partial class NewItemsView : UserControl
{
    public NewItemsView() => InitializeComponent();

    public void Open(IEnumerable<InvoiceLine> lines)
    {
        Status.Text = App.State.ExportInfo ?? "Файл експорту не вказано.";
        ShowItems(lines);
        Visibility = Visibility.Visible;
    }

    /// <summary>Оновлює відкритий список, коли частину товарів уже знайдено.</summary>
    public void ShowItems(IEnumerable<InvoiceLine> lines)
    {
        var markup = App.State.Settings.MinMarkupPercent;
        var items = NewItems.List(lines, markup);
        Head.Text = $"Нових товарів: {items.Count}";
        Note.Text = $"«Ціна не нижче» порахована за мінімальною націнкою {markup:0.##}% з «Налаштувань». Ціну продажу вирішуєте ви.";
        Table.ItemsSource = items;
        ReloadBtn.IsEnabled = App.State.Settings.ArmExportPath is { Length: > 0 };
    }

    async void Reload_Click(object sender, RoutedEventArgs e) => await Read(App.State.Settings.ArmExportPath!);

    async void Other_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title = "Експорт номенклатури з ARM", Filter = "Excel (*.xls;*.xlsx)|*.xls;*.xlsx|Усі файли|*.*" };
        if (d.ShowDialog() == true) await Read(d.FileName);
    }

    async Task Read(string path)
    {
        var (state, before, old) = (App.State, App.State.ExportedAt, App.State.Settings.ArmExportPath);
        if (!File.Exists(path)) { Status.Text = $"Файлу «{path}» немає."; return; }
        ReloadBtn.IsEnabled = OtherBtn.IsEnabled = false;
        Status.Text = "Читаю експорт…";
        try
        {
            state.Settings.ArmExportPath = path;
            await state.LoadAsync();
            if (state.LoadError is { } error)
            {
                // Не той файл: повертаємо попередній, щоб програма не лишилася без товарів.
                state.Settings.ArmExportPath = old;
                if (!string.Equals(old, path, StringComparison.OrdinalIgnoreCase)) await state.LoadAsync();
                Status.Text = "Експорт не прочитано. " + error;
                return;
            }
            state.Settings.Save();
            Status.Text = state.ExportedAt == before ? $"Файл не змінився: {state.ExportInfo}. Зробіть в ARM новий експорт." : state.ExportInfo;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status.Text = "Налаштування не збережено. " + ex.Message; }
        finally { ReloadBtn.IsEnabled = state.Settings.ArmExportPath is { Length: > 0 }; OtherBtn.IsEnabled = true; }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Visibility = Visibility.Collapsed;
}
