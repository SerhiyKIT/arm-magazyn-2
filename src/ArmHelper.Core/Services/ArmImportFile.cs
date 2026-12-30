using System.Data;
using System.Data.OleDb;
using System.Globalization;

namespace ArmHelper.Core.Services;

/// <summary>
/// Файл XLS для «Склад → Сервіс → Імпорт → Імпорт номенклатури (XLS)»: спосіб змінити ціни й назви без ключа API.
/// Беремо рядки зі свіжого експорту самого ARM, міняємо лише ціну або назву, решту лишаємо як є.
/// Кількості у файлі немає навмисно, щоб імпорт не міг зачепити залишки.
/// </summary>
public static class ArmImportFile
{
    /// <summary>Імпорт повертає в картку закупку й назву з файлу, тому експорт має бути зовсім свіжим.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromHours(2);

    /// <summary>Порядок стовпців: такий самий, як в експорті ARM. Номери з назв вказують у вікні імпорту.</summary>
    public static readonly string[] Header = { "Код_1", "Найменування_2", "С_врт_3", "Націнка_4", "Ціна_5", "Ш_В_С_6" };

    /// <summary>Текст комірки в Excel 97–2003, створеній через Jet.</summary>
    const int MaxName = 255;

    public sealed record Row(string Code, string Name, decimal Cost, decimal Markup, decimal Price, int Unit);

    /// <summary>Чому з цього експорту зараз не можна робити файл; null — можна.</summary>
    /// <param name="usedExport">Експорт, з якого зроблено попередній файл, і що в ньому міняли.</param>
    public static string? Blocked(DateTime? exportedAt, DateTime now, bool prices, DateTime? usedExport, bool usedForPrices)
    {
        const string how = "Зробіть у «Складі» «Сервіс → Експорт → Експорт номенклатури», вкажіть файл у Налаштуваннях і повторіть.";
        if (exportedAt is not { } at) return "Потрібен свіжий експорт номенклатури: у копії бази каси ціни можуть бути старі. " + how;
        if (now - at > Fresh) return $"Експорт від {at:dd.MM.yyyy HH:mm} застарів: імпорт повернув би старі закупки й ціни. " + how;
        // Файл з назвами містить і ціни (і навпаки), тож другий файл з того самого експорту скасував би перший.
        if (usedExport == at && usedForPrices != prices)
            return $"З цього експорту вже зроблено файл {(usedForPrices ? "цін" : "назв")}. Спершу імпортуйте його в ARM, а тоді потрібен новий експорт, інакше другий файл скасує зміни першого. " + how;
        return null;
    }

    /// <summary>Рядки для файлу. <paramref name="export"/> — аркуш експорту ARM, перший рядок — назви стовпців.</summary>
    public static (List<Row> rows, List<ArmSkip> skipped) Build(DataTable export, IEnumerable<ArmEdit> edits, bool prices)
    {
        if (export.Rows.Count == 0) throw new InvalidOperationException("Файл експорту порожній.");
        var head = export.Rows[0].ItemArray.Select(v => Convert.ToString(v)?.Trim() ?? "").ToList();
        // Усі стовпці обов'язкові: без закупки чи ознаки ваги імпорт міг би їх обнулити.
        var col = Header.Select(h =>
        {
            var name = h[..h.LastIndexOf('_')];
            var i = head.FindIndex(x => x == name || x.StartsWith(name + "_"));
            return i >= 0 ? i : throw new InvalidOperationException($"У файлі експорту немає колонки «{name}».");
        }).ToArray();
        static string Text(object v) => Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? "";
        var byCode = export.Rows.Cast<DataRow>().Skip(1).ToLookup(r => Text(r[col[0]]));

        var rows = new List<Row>();
        var skipped = new List<ArmSkip>();
        foreach (var e in edits.DistinctBy(e => e.Code))
        {
            void Skip(string why) => skipped.Add(new(e, why));
            var found = byCode[e.Code].ToList();
            if (found.Count != 1) { Skip(found.Count == 0 ? "Такого коду в експорті немає." : "Код в експорті повторюється."); continue; }
            var r = found[0];
            var name = Text(r[col[1]]);
            if (!TryNum(r[col[2]], out var cost) || !TryNum(r[col[3]], out var markup) || !TryNum(r[col[4]], out var price) || !TryNum(r[col[5]], out var unit))
            { Skip("Не вдалося прочитати числа в експорті."); continue; }
            if (prices)
            {
                if (Math.Round(price, 2) != Math.Round(decimal.Parse(e.Old, CultureInfo.InvariantCulture), 2)) { Skip($"В експорті інша ціна: {ArmEdit.PriceText(price)}."); continue; }
                price = decimal.Parse(e.New, CultureInfo.InvariantCulture);
                if (price <= 0) { Skip("Нова ціна має бути більшою за нуль."); continue; }
                if (price == decimal.Parse(e.Old, CultureInfo.InvariantCulture)) { Skip("Ціна така сама, як зараз."); continue; }
                if (cost > 0) markup = Math.Round((price / cost - 1) * 100, 4);
            }
            else
            {
                if (name != e.Old.Trim()) { Skip($"В експорті інша назва: «{name}»."); continue; }
                name = e.New.Trim();
                if (name == e.Old.Trim()) { Skip("Назва така сама, як зараз."); continue; }
            }
            if (name.Length is 0 or > MaxName) { Skip(name.Length == 0 ? "Назва порожня." : $"Назва довша за {MaxName} символів."); continue; }
            rows.Add(new(e.Code, name, cost, markup, price, (int)unit));
        }
        return (rows, skipped);
    }

    static bool TryNum(object v, out decimal n)
    {
        var s = (Convert.ToString(v, CultureInfo.InvariantCulture) ?? "").Trim().Replace(',', '.');
        n = 0;
        return s.Length == 0 || decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n);
    }

    /// <summary>Записує файл Excel 97–2003 з аркушем Main, як в експорті ARM. Лише в 32-бітній програмі.</summary>
    public static void Save(string path, IReadOnlyCollection<Row> rows)
    {
        if (Environment.Is64BitProcess) throw new InvalidOperationException("Запис файлів ARM працює лише в 32-бітній програмі.");
        if (File.Exists(path)) throw new IOException("Такий файл уже є.");
        // Jet не створює файл, якщо в шляху є літери, яких немає в системному кодуванні (кирилиця в англійській Windows).
        // Тому пишемо й перевіряємо тимчасовий файл з латинською назвою, а в «Експорт» потрапляє вже готовий.
        var tmp = Path.Combine(Path.GetTempPath(), "MiyMagazyn-import-" + Guid.NewGuid().ToString("N") + ".xls");
        try
        {
            Write(tmp, rows);
            File.Move(tmp, path);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    static void Write(string path, IReadOnlyCollection<Row> rows)
    {
        using (var c = new OleDbConnection($"Provider=Microsoft.Jet.OLEDB.4.0;Data Source={path};Extended Properties=\"Excel 8.0;HDR=YES\""))
        {
            c.Open();
            using (var create = c.CreateCommand())
            {
                // Код — текст, інакше зникнуть нулі на початку.
                create.CommandText = $"CREATE TABLE [Main] ({string.Join(", ", Header.Select((h, i) => $"[{h}] {(i < 2 ? "TEXT(255)" : "DOUBLE")}"))})";
                create.ExecuteNonQuery();
            }
            using var add = c.CreateCommand();
            add.CommandText = "INSERT INTO [Main] VALUES (?, ?, ?, ?, ?, ?)";
            foreach (var r in rows)
            {
                add.Parameters.Clear();
                object[] values = { r.Code, r.Name, (double)r.Cost, (double)r.Markup, (double)r.Price, (double)r.Unit };
                for (var i = 0; i < values.Length; i++) add.Parameters.AddWithValue("p" + i, values[i]);
                add.ExecuteNonQuery();
            }
        }
        OleDbConnection.ReleaseObjectPool(); // Jet тримає файл зайнятим, доки з'єднання в пулі

        // Перечитуємо записане: у файлі має бути рівно те, що підтвердила людина.
        var back = ArmExport.LoadTable(path);
        var same = back.Rows.Count == rows.Count + 1 && back.Rows.Cast<DataRow>().Skip(1).Zip(rows).All(x =>
            Convert.ToString(x.First[0]) == x.Second.Code && Convert.ToString(x.First[1]) == x.Second.Name
            && TryNum(x.First[2], out var cost) && Math.Abs(cost - x.Second.Cost) < 0.0001m
            && TryNum(x.First[4], out var price) && Math.Abs(price - x.Second.Price) < 0.0001m
            && TryNum(x.First[5], out var unit) && unit == x.Second.Unit);
        if (!same) throw new IOException("Файл записався неправильно, тому його видалено. Нічого не імпортуйте.");
    }
}
