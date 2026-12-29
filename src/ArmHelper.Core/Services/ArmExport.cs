using System.Data;
using System.Data.OleDb;
using System.Globalization;
using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

/// <summary>
/// Читання файлу «Експорт номенклатури» з ARM (Сервіс → Експорт, формат XLS).
/// Експорт робиться з сервера ARM, тож він свіжіший за копію бази каси (local.mdb).
/// Файл лише копіюється й читається, програма його не змінює.
/// </summary>
public static class ArmExport
{
    /// <summary>Колонки експорту ARM: назви в першому рядку, з номером колонки в кінці («Код_1», «Ціна_5» …).</summary>
    public static class Columns
    {
        public const string Code = "Код";
        public const string Name = "Найменування";
        public const string Cost = "С_врт";
        public const string Markup = "Націнка";
        public const string Price = "Ціна";
        public const string Weight = "Ш_В_С";
        public const string Quantity = "Кільк";
    }

    public static List<Product> Load(string path) => Parse(LoadTable(path));

    /// <summary>Аркуш як є, перший рядок — назви стовпців.</summary>
    public static DataTable LoadTable(string path)
    {
        if (Environment.Is64BitProcess)
            throw new InvalidOperationException("Читання файлів ARM працює лише в 32-бітній програмі.");
        // Копія: файл може бути відкритий в Excel, а драйвер не відкриває зайнятих файлів.
        var tmp = Path.Combine(Path.GetTempPath(), "MiyMagazyn-export-" + Guid.NewGuid().ToString("N") + Path.GetExtension(path));
        using (var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var dst = File.Create(tmp))
            src.CopyTo(dst);
        try
        {
            var props = Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                ? "Excel 12.0 Xml;HDR=NO;IMEX=1" : "Excel 8.0;HDR=NO;IMEX=1";
            var provider = props.StartsWith("Excel 12") ? "Microsoft.ACE.OLEDB.12.0" : "Microsoft.Jet.OLEDB.4.0";
            using var c = new OleDbConnection($"Provider={provider};Data Source={tmp};Extended Properties=\"{props}\";Mode=Read");
            c.Open();
            var sheets = c.GetOleDbSchemaTable(OleDbSchemaGuid.Tables, null)!.Rows.Cast<DataRow>()
                .Select(r => (string)r["TABLE_NAME"]).ToList();
            var sheet = sheets.FirstOrDefault(s => s.Trim('\'', '$') == "Main") ?? sheets.FirstOrDefault()
                ?? throw new InvalidOperationException("У файлі немає аркушів.");
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT * FROM [{sheet}]";
            var t = new DataTable();
            using (var a = new OleDbDataAdapter(cmd)) a.Fill(t);
            return t;
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>Перший рядок — назви колонок; шукаємо їх за початком назви, тож порядок колонок не важливий.</summary>
    public static List<Product> Parse(DataTable t)
    {
        if (t.Rows.Count == 0) throw new InvalidOperationException("Файл експорту порожній.");
        var head = t.Rows[0].ItemArray.Select(v => Convert.ToString(v)?.Trim() ?? "").ToList();
        int Col(string name, bool required = true)
        {
            var i = head.FindIndex(h => h == name || h.StartsWith(name + "_"));
            if (i < 0 && required) throw new InvalidOperationException($"У файлі немає колонки «{name}». Це точно експорт номенклатури з ARM?");
            return i;
        }
        int code = Col(Columns.Code), name = Col(Columns.Name), cost = Col(Columns.Cost, false), price = Col(Columns.Price),
            weight = Col(Columns.Weight, false), qty = Col(Columns.Quantity, false);

        var list = new List<Product>();
        foreach (DataRow r in t.Rows.Cast<DataRow>().Skip(1))
        {
            var c = Convert.ToString(r[code])?.Trim() ?? "";
            if (c.Length == 0 || c.EndsWith(':')) continue; // останній рядок експорту — підсумок «Разом:», а не товар
            list.Add(new Product(c, Convert.ToString(r[name])?.Trim() ?? "",
                Num(r, cost), Num(r, price), Num(r, qty), weight >= 0 && Num(r, weight) == 1, ""));
        }
        return list;
    }

    static decimal Num(DataRow r, int col)
    {
        if (col < 0 || r[col] is DBNull) return 0;
        var s = Convert.ToString(r[col], CultureInfo.InvariantCulture)?.Trim().Replace(',', '.') ?? "";
        return decimal.TryParse(s, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }
}
