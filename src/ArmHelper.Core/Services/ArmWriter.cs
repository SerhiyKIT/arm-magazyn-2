using System.Globalization;
using System.Text;

namespace ArmHelper.Core.Services;

/// <summary>Бажана зміна: <see cref="Old"/> — те, що людина бачила в програмі, коли погоджувалася.</summary>
public sealed record ArmEdit(string Code, string Title, string Old, string New);

public enum ArmEditState { Done, Already, Skipped, Failed }

public sealed record ArmEditResult(ArmEdit Edit, ArmEditState State, string Note);

/// <summary>
/// Обережний запис в ARM: перечитує поточні дані, пропускає товар, якщо в ARM уже не те, що бачила людина,
/// зберігає попередні значення у файл, спершу змінює один товар, перевіряє його і лише тоді решту.
/// Результат завжди визначає повторне читання, а не відповідь на запис.
/// </summary>
public sealed class ArmWriter(ArmApiClient api, string logDir)
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Файл з попередніми значеннями останнього запису.</summary>
    public string? LogFile { get; private set; }

    public static string PriceText(decimal v) => v.ToString("0.00", Inv);

    public async Task<List<ArmEditResult>> ChangePricesAsync(IReadOnlyCollection<ArmEdit> edits, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var results = new List<ArmEditResult>();
        var now = (await api.GetPricesAsync(edits.Select(e => e.Code), ct)).GroupBy(r => r.Code).ToDictionary(g => g.Key, g => g.First());
        var todo = new List<(ArmEdit edit, ArmPriceChange change)>();
        foreach (var e in edits.DistinctBy(e => e.Code))
        {
            var price = decimal.Parse(e.New, Inv);
            if (!now.TryGetValue(e.Code, out var row)) { results.Add(new(e, ArmEditState.Skipped, "Такого коду в ARM немає.")); continue; }
            if (Math.Round(row.Price, 2) == price) { results.Add(new(e, ArmEditState.Already, "Така ціна вже стоїть.")); continue; }
            if (Math.Round(row.Price, 2) != Math.Round(decimal.Parse(e.Old, Inv), 2))
            {
                results.Add(new(e, ArmEditState.Skipped, $"В ARM зараз інша ціна: {PriceText(row.Price)}. Оновіть дані й перевірте ще раз."));
                continue;
            }
            var markup = row.Cost > 0 ? Math.Round((price / row.Cost - 1) * 100, 2) : row.Markup;
            todo.Add((e, new(e.Code, row.Price, price, row.Cost, markup)));
        }
        Log("ціни", todo.Select(t => (t.edit.Code, t.edit.Title, PriceText(t.change.OldPrice), t.edit.New)));

        // Націнку перераховуємо лише там, де є собівартість; прапорець діє на весь пакет.
        var batches = new List<(bool markup, List<(ArmEdit edit, ArmPriceChange change)> rows)>();
        foreach (var g in todo.GroupBy(t => t.change.Cost > 0))
        {
            // Перший товар кожного виду йде сам: якщо ARM зробить не те, зачепить лише його.
            batches.Add((g.Key, g.Take(1).ToList()));
            batches.AddRange(g.Skip(1).Chunk(ArmApiClient.MaxPriceRows).Select(c => (g.Key, c.ToList())));
        }

        string? stop = null;
        foreach (var (markup, rows) in batches)
        {
            if (stop is null && ct.IsCancellationRequested) stop = "Зупинено до запису.";
            if (stop is not null) { results.AddRange(rows.Select(r => new ArmEditResult(r.edit, ArmEditState.Skipped, stop))); continue; }
            string? error = null;
            try
            {
                // Розпочатий запис не перериваємо, інакше не знатимемо, чим він скінчився.
                await api.UpdatePricesAsync(rows.Select(r => r.change).ToList(), markup, ArmApiClient.NewOperationKey("price"), CancellationToken.None);
            }
            catch (ArmApiException e) { error = e.Message; }

            Dictionary<string, ArmPriceRow> after;
            try { after = (await api.GetPricesAsync(rows.Select(r => r.edit.Code), CancellationToken.None)).GroupBy(r => r.Code).ToDictionary(g => g.Key, g => g.First()); }
            catch (ArmApiException e)
            {
                results.AddRange(rows.Select(r => new ArmEditResult(r.edit, ArmEditState.Failed, "Невідомо, чи змінено: " + (error ?? e.Message) + " Перевірте товар в ARM.")));
                stop = "Не надіслано: попередній запис не вдалося перевірити.";
                continue;
            }
            foreach (var (edit, change) in rows)
            {
                var a = after.GetValueOrDefault(edit.Code);
                var before = now[edit.Code];
                if (a is not null && Math.Round(a.Price, 2) == change.NewPrice && a.Name == before.Name && a.Cost == before.Cost)
                    results.Add(new(edit, ArmEditState.Done, ""));
                else
                {
                    results.Add(new(edit, ArmEditState.Failed, error ?? "Після запису в ARM не те, що очікувалося. Перевірте товар в ARM."));
                    stop = "Не надіслано: попередня зміна не пройшла перевірку.";
                }
            }
            progress?.Report(results.Count);
        }
        return results;
    }

    /// <summary>Назви змінюються по одній: ARM зберігає картку цілком, тож після кожної звіряємо всі інші поля.</summary>
    public async Task<List<ArmEditResult>> RenameAsync(IReadOnlyCollection<ArmEdit> edits, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var results = new List<ArmEditResult>();
        var first = true;
        string? stop = null;
        foreach (var e in edits.DistinctBy(e => e.Code))
        {
            if (stop is null && ct.IsCancellationRequested) stop = "Зупинено до запису.";
            if (stop is not null) { results.Add(new(e, ArmEditState.Skipped, stop)); continue; }
            var sent = false;
            try
            {
                var before = await api.GetCardAsync(e.Code, CancellationToken.None);
                var name = e.New.Trim();
                if (before is null) results.Add(new(e, ArmEditState.Skipped, "Такого коду в ARM немає."));
                else if (name.Length == 0) results.Add(new(e, ArmEditState.Skipped, "Нова назва порожня."));
                else if (before.Name.Trim() == name) results.Add(new(e, ArmEditState.Already, "Така назва вже стоїть."));
                else if (before.Name.Trim() != e.Old.Trim()) results.Add(new(e, ArmEditState.Skipped, $"В ARM зараз інша назва: «{before.Name.Trim()}». Оновіть дані й перевірте ще раз."));
                else
                {
                    Log("назви", new[] { (e.Code, e.Title, before.Name, name) }, append: !first);
                    first = false;
                    string? error = null;
                    sent = true;
                    try { await api.RenameAsync(e.Code, before, name, ArmApiClient.NewOperationKey("name"), CancellationToken.None); }
                    catch (ArmApiException x) when (x.OutcomeUnknown) { error = x.Message; }
                    catch (ArmApiException) { sent = false; throw; } // ARM відхилив запис або його не надсилали

                    var after = await api.GetCardAsync(e.Code, CancellationToken.None);
                    var changed = after is null ? "картка" : Different(before, after);
                    if (after is not null && after.Name.Trim() == name && changed.Length == 0) results.Add(new(e, ArmEditState.Done, ""));
                    else
                    {
                        results.Add(new(e, ArmEditState.Failed, error ?? (changed.Length > 0
                            ? $"Після запису змінилися й інші поля: {changed}. Перевірте картку в ARM." : "Назва в ARM не змінилася.")));
                        stop = "Не надіслано: попередня зміна не пройшла перевірку.";
                    }
                }
            }
            catch (ArmApiException x)
            {
                results.Add(new(e, ArmEditState.Failed, sent ? "Невідомо, чи змінено: " + x.Message + " Перевірте товар в ARM." : x.Message));
                stop = "Не надіслано через попередню помилку.";
            }
            progress?.Report(results.Count);
        }
        return results;
    }

    /// <summary>Поля картки, що змінилися, крім назви. Залишок не рахуємо: каса може продавати цієї ж миті.</summary>
    static string Different(ArmProductCard a, ArmProductCard b) => string.Join(", ",
        a.Fields.Keys.Union(b.Fields.Keys).Where(k => k is not ("name" or "quantity")).Where(k => !Same(a[k], b[k])));

    static bool Same(string x, string y) => x.Trim() == y.Trim()
        || decimal.TryParse(x, NumberStyles.Number, Inv, out var dx) && decimal.TryParse(y, NumberStyles.Number, Inv, out var dy) && dx == dy;

    void Log(string what, IEnumerable<(string code, string title, string old, string @new)> rows, bool append = false)
    {
        var list = rows.ToList();
        if (list.Count == 0) return;
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder();
        if (!append || LogFile is null)
        {
            Directory.CreateDirectory(logDir);
            LogFile = Path.Combine(logDir, $"Було до запису в ARM, {what} {DateTime.Now:yyyy-MM-dd HH-mm-ss}.csv");
            sb.AppendLine("Код;Товар;Було;Стало");
        }
        foreach (var (code, title, old, n) in list) sb.AppendLine(string.Join(";", Q(code), Q(title), Q(old), Q(n)));
        // Файл має бути на диску до запису в ARM; якщо диск не пише, запису не буде.
        if (append && File.Exists(LogFile)) File.AppendAllText(LogFile, sb.ToString(), new UTF8Encoding(false));
        else File.WriteAllText(LogFile!, sb.ToString(), new UTF8Encoding(true));
    }
}
