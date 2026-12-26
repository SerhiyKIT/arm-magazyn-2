using System.Data;
using System.Data.OleDb;
using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

/// <summary>
/// Читання бази ARM. Правило безпеки: справжній файл бази лише копіюється
/// (відкривається тільки на читання, з дозволом іншим програмам писати),
/// а всі запити йдуть до копії в папці програми, яка теж відкривається тільки на читання.
/// </summary>
public sealed class ArmDatabase
{
    public string SourcePath { get; }
    public string SnapshotPath { get; }

    /// <summary>Коли ARM востаннє змінював свою базу (час файлу).</summary>
    public DateTime? SourceChangedAt { get; private set; }

    public ArmDatabase(string sourcePath, string? snapshotPath = null)
    {
        SourcePath = sourcePath;
        SnapshotPath = snapshotPath ?? AppPaths.ArmSnapshot;
    }

    /// <summary>Знімає свіжу копію бази ARM. Оригінал відкривається лише на читання.</summary>
    public void RefreshSnapshot()
    {
        if (!File.Exists(SourcePath))
            throw new FileNotFoundException("Не знайдено базу ARM. Перевірте шлях у Налаштуваннях.", SourcePath);

        Directory.CreateDirectory(Path.GetDirectoryName(SnapshotPath)!);
        var tmp = SnapshotPath + ".tmp";
        using (var src = new FileStream(SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            src.CopyTo(dst);
        File.Move(tmp, SnapshotPath, overwrite: true);
        SourceChangedAt = File.GetLastWriteTime(SourcePath);
    }

    OleDbConnection Open()
    {
        if (Environment.Is64BitProcess)
            throw new InvalidOperationException("Драйвер бази ARM працює лише в 32-бітній програмі.");
        Exception? last = null;
        foreach (var provider in new[] { "Microsoft.Jet.OLEDB.4.0", "Microsoft.ACE.OLEDB.12.0" })
        {
            var c = new OleDbConnection($"Provider={provider};Data Source={SnapshotPath};Mode=Read");
            try { c.Open(); return c; }
            catch (Exception e) { last = e; c.Dispose(); }
        }
        throw new InvalidOperationException("Не вдалося відкрити копію бази ARM: " + last?.Message, last);
    }

    DataTable Query(OleDbConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        var t = new DataTable();
        using var a = new OleDbDataAdapter(cmd);
        a.Fill(t);
        return t;
    }

    public List<Product> LoadProducts()
    {
        using var c = Open();
        var cats = new Dictionary<int, string>();
        foreach (DataRow r in Query(c, "SELECT Uin, Cat1 FROM [Cat1]").Rows)
            cats[Convert.ToInt32(r["Uin"])] = Convert.ToString(r["Cat1"])?.Trim() ?? "";

        var list = new List<Product>();
        foreach (DataRow r in Query(c, "SELECT Code, Nt, Ss, Price, Quant, Ei, Cat FROM [Main]").Rows)
        {
            var cat = r["Cat"] is DBNull ? -1 : Convert.ToInt32(r["Cat"]);
            list.Add(new Product(
                Code: Convert.ToString(r["Code"])?.Trim() ?? "",
                Name: Convert.ToString(r["Nt"])?.Trim() ?? "",
                Cost: Dec(r["Ss"]),
                Price: Dec(r["Price"]),
                Quantity: Dec(r["Quant"]),
                ByWeight: r["Ei"] is not DBNull && Convert.ToInt32(r["Ei"]) == 1,
                Category: cats.TryGetValue(cat, out var n) ? n : ""));
        }
        return list;
    }

    /// <summary>Поля карток для файлу накладної (.UPM).</summary>
    public Dictionary<string, ArmCard> LoadCards()
    {
        using var c = Open();
        static int Int(object v) => v is DBNull ? 0 : Convert.ToInt32(v);
        var d = new Dictionary<string, ArmCard>();
        foreach (DataRow r in Query(c, "SELECT Code, Sh, Cat, Noskid FROM [Main]").Rows)
            d.TryAdd(Convert.ToString(r["Code"])?.Trim() ?? "", new ArmCard(Int(r["Sh"]), Int(r["Cat"]), Int(r["Noskid"])));
        return d;
    }

    /// <summary>Коди УКТ ЗЕД (Codes_to_codes) і позначки акцизу (Main_etax).</summary>
    public ExciseData LoadExcise()
    {
        using var c = Open();
        var d = new ExciseData();
        foreach (DataRow r in Query(c, "SELECT Code, Parent FROM [Codes_to_codes] WHERE Uktzed = 1").Rows)
        {
            var product = Convert.ToString(r["Parent"])?.Trim() ?? "";
            var code = Convert.ToString(r["Code"])?.Trim() ?? "";
            if (product.Length > 0 && code.Length > 0) d.Uktzed.TryAdd(product, code);
        }
        foreach (DataRow r in Query(c, "SELECT Code FROM [Main_etax] WHERE Isetax = 1").Rows)
            d.Etax.Add(Convert.ToString(r["Code"])?.Trim() ?? "");
        return d;
    }

    static decimal Dec(object v) => v is DBNull ? 0m : Math.Round(Convert.ToDecimal(v), 3);
}
