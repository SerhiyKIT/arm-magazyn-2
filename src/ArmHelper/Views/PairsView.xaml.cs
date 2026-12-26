using System.Windows;
using System.Windows.Controls;
using ArmHelper.Core.Services;

namespace ArmHelper.Views;

/// <summary>Список запам'ятованих пар поверх «Приходу товару»: перегляд, пошук, видалення з можливістю повернути.</summary>
public partial class PairsView : UserControl
{
    public sealed record Row(SavedPair Pair, string? KnownName)
    {
        public string Names => string.Join("; ", Pair.Names);
        public string Supplier => Pair.Supplier ?? "Постачальника не вказано";
        public string ArmName => KnownName ?? "Товару немає у списку ARM";
        public string ArmCode => Pair.ArmCode;
        public DateTime? SavedAt => Pair.SavedAt;
        public string Saved => Pair.SavedAt is { } d ? d.ToString("dd.MM.yyyy") : "раніше";
    }

    List<Row> _all = new();
    SavedPair? _deleted;

    /// <summary>Пару видалено.</summary>
    public event Action<SavedPair>? Deleted;
    /// <summary>Видалену пару повернуто.</summary>
    public event Action? Restored;

    public PairsView() => InitializeComponent();

    public void Open()
    {
        _deleted = null;
        Search.Text = "";
        SetStatus("", undo: false);
        Reload();
        Visibility = Visibility.Visible;
        Search.Focus();
    }

    void Reload()
    {
        var names = new Dictionary<string, string>();
        foreach (var p in App.State.Products) names.TryAdd(p.Code, p.Name);
        _all = App.State.Store.LoadPairList().Select(p => new Row(p, names.GetValueOrDefault(p.ArmCode))).ToList();
        ShowRows();
    }

    void ShowRows()
    {
        var words = Search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var rows = _all.Where(r => words.All(w => $"{r.Names} {r.Supplier} {r.ArmName} {r.ArmCode}".Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        Table.ItemsSource = rows;
        Hint.Text = _all.Count == 0 ? "Поки що порожньо. Пари з'являться, коли ви підтвердите товари в накладній."
            : words.Length > 0 ? $"Знайдено: {rows.Count} з {_all.Count}" : $"Усього пар: {_all.Count}. Щоб знайти потрібну, введіть постачальника, назву або код.";
    }

    void Search_TextChanged(object sender, TextChangedEventArgs e) => ShowRows();

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not Row row) return;
        App.State.Store.DeletePair(row.Pair);
        _deleted = row.Pair;
        SetStatus($"Пару «{row.Pair.Names[0]}» видалено.", undo: true);
        Reload();
        Deleted?.Invoke(row.Pair);
    }

    void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_deleted is null) return;
        App.State.Store.RestorePair(_deleted);
        _deleted = null;
        SetStatus("Пару повернуто.", undo: false);
        Reload();
        Restored?.Invoke();
    }

    void SetStatus(string text, bool undo)
    {
        Status.Text = text;
        UndoBtn.Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
    }

    void Close_Click(object sender, RoutedEventArgs e) => Visibility = Visibility.Collapsed;
}
