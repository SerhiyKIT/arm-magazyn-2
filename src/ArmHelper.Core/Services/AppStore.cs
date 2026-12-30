using ArmHelper.Core.Models;
using Microsoft.Data.Sqlite;

namespace ArmHelper.Core.Services;

/// <summary>Власна база програми (SQLite): зібрані ціни мереж. Не база ARM.</summary>
public sealed class AppStore
{
    readonly string _cs;

    public AppStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _cs = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        using var c = Open();
        Exec(c, """
            CREATE TABLE IF NOT EXISTS market_price(
              code TEXT NOT NULL, chain TEXT NOT NULL, title TEXT, price REAL NOT NULL,
              url TEXT, checked_at TEXT NOT NULL, PRIMARY KEY(code, chain));
            CREATE TABLE IF NOT EXISTS market_check(
              id INTEGER PRIMARY KEY AUTOINCREMENT, finished_at TEXT NOT NULL, products INTEGER, found INTEGER);
            CREATE TABLE IF NOT EXISTS chain_catalog(
              chain TEXT NOT NULL, url TEXT NOT NULL, title TEXT NOT NULL, price REAL NOT NULL,
              by_weight INTEGER NOT NULL, seen_at TEXT NOT NULL, PRIMARY KEY(chain, url));
            CREATE TABLE IF NOT EXISTS invoice_pair(key TEXT PRIMARY KEY, arm_code TEXT NOT NULL,
              supplier TEXT, name TEXT, saved_at TEXT);
            CREATE TABLE IF NOT EXISTS invoice_made(
              id INTEGER PRIMARY KEY AUTOINCREMENT, supplier TEXT, number TEXT, date TEXT, total TEXT,
              file TEXT NOT NULL, made_at TEXT NOT NULL);
            """);
        // База, створена до появи списку пар, мала лише ключ і код.
        foreach (var column in new[] { "supplier", "name", "saved_at" })
            if (!HasColumn(c, "invoice_pair", column)) Exec(c, $"ALTER TABLE invoice_pair ADD COLUMN {column} TEXT");
    }

    static bool HasColumn(SqliteConnection c, string table, string column)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info($t) WHERE name=$n";
        cmd.Parameters.AddWithValue("$t", table);
        cmd.Parameters.AddWithValue("$n", column);
        return (long)cmd.ExecuteScalar()! > 0;
    }

    /// <summary>
    /// Зберігає зібраний каталог мережі (АТБ). Якщо обхід пройшов повністю (<paramref name="complete"/>),
    /// товари, яких більше немає на сайті, прибираються.
    /// </summary>
    public void SaveCatalog(string chain, IReadOnlyCollection<CatalogItem> items, DateTime seenAt, bool complete)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO chain_catalog(chain, url, title, price, by_weight, seen_at) VALUES($ch,$u,$t,$p,$w,$at)
            ON CONFLICT(chain, url) DO UPDATE SET title=$t, price=$p, by_weight=$w, seen_at=$at
            """;
        cmd.Parameters.AddWithValue("$ch", chain);
        cmd.Parameters.AddWithValue("$at", seenAt.ToString("o"));
        var pu = cmd.Parameters.Add("$u", SqliteType.Text);
        var pt = cmd.Parameters.Add("$t", SqliteType.Text);
        var pp = cmd.Parameters.Add("$p", SqliteType.Real);
        var pw = cmd.Parameters.Add("$w", SqliteType.Integer);
        foreach (var it in items)
        {
            pu.Value = it.Url; pt.Value = it.Title; pp.Value = (double)it.Price; pw.Value = it.ByWeight ? 1 : 0;
            cmd.ExecuteNonQuery();
        }
        if (complete && items.Count > 0)
        {
            using var del = c.CreateCommand();
            del.CommandText = "DELETE FROM chain_catalog WHERE chain=$ch AND seen_at<$at";
            del.Parameters.AddWithValue("$ch", chain);
            del.Parameters.AddWithValue("$at", seenAt.ToString("o"));
            del.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Каталог мережі, зібраний не раніше ніж <paramref name="since"/>.</summary>
    public List<CatalogItem> LoadCatalog(string chain, DateTime since)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT title, price, url, by_weight FROM chain_catalog WHERE chain=$ch AND seen_at>=$s";
        cmd.Parameters.AddWithValue("$ch", chain);
        cmd.Parameters.AddWithValue("$s", since.ToString("o"));
        using var r = cmd.ExecuteReader();
        var list = new List<CatalogItem>();
        while (r.Read()) list.Add(new CatalogItem(r.GetString(0), (decimal)r.GetDouble(1), r.GetString(2), r.GetInt64(3) == 1));
        return list;
    }

    /// <summary>Замінює всі ціни однієї мережі (для АТБ, де збіги перераховуються щоразу).</summary>
    public void ReplaceChainPrices(string chain, IEnumerable<MarketPrice> prices)
    {
        using (var c = Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM market_price WHERE chain=$ch";
            cmd.Parameters.AddWithValue("$ch", chain);
            cmd.ExecuteNonQuery();
        }
        SavePrices(prices);
    }

    SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); return c; }

    static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }

    public void SavePrices(IEnumerable<MarketPrice> prices)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO market_price(code, chain, title, price, url, checked_at) VALUES($c,$ch,$t,$p,$u,$at)
            ON CONFLICT(code, chain) DO UPDATE SET title=$t, price=$p, url=$u, checked_at=$at
            """;
        var pc = cmd.Parameters.Add("$c", SqliteType.Text);
        var pch = cmd.Parameters.Add("$ch", SqliteType.Text);
        var pt = cmd.Parameters.Add("$t", SqliteType.Text);
        var pp = cmd.Parameters.Add("$p", SqliteType.Real);
        var pu = cmd.Parameters.Add("$u", SqliteType.Text);
        var pat = cmd.Parameters.Add("$at", SqliteType.Text);
        foreach (var m in prices)
        {
            pc.Value = m.Code; pch.Value = m.Chain; pt.Value = m.Title; pp.Value = (double)m.Price;
            pu.Value = m.Url; pat.Value = m.CheckedAt.ToString("o");
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Перед новою перевіркою прибираємо старі ціни перевірених товарів, щоб не показувати застарілі.</summary>
    public void ClearPrices(IEnumerable<string> codes)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM market_price WHERE code=$c";
        var p = cmd.Parameters.Add("$c", SqliteType.Text);
        foreach (var code in codes) { p.Value = code; cmd.ExecuteNonQuery(); }
        tx.Commit();
    }

    /// <summary>Підтверджені пари «товар постачальника → код ARM» (ключі див. <see cref="InvoiceMatcher.PairKeys"/>).</summary>
    public Dictionary<string, string> LoadPairs()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, arm_code FROM invoice_pair";
        using var r = cmd.ExecuteReader();
        var d = new Dictionary<string, string>();
        while (r.Read()) d[r.GetString(0)] = r.GetString(1);
        return d;
    }

    /// <summary>Запам'ятовує пари. Постачальник і назва з накладної потрібні лише для показу у списку.</summary>
    public void SavePairs(IEnumerable<(string key, string armCode)> pairs, string? supplier = null, string? name = null)
    {
        var now = DateTime.Now;
        WritePairs(pairs.Select(p => new PairRow(p.key, p.armCode, supplier, name, now)), replace: true);
    }

    /// <summary>Список запам'ятованих пар: один запис на постачальника й товар ARM, найновіші перші.</summary>
    public List<SavedPair> LoadPairList()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key, arm_code, supplier, name, saved_at FROM invoice_pair ORDER BY rowid";
        using var r = cmd.ExecuteReader();
        var rows = new List<PairRow>();
        while (r.Read())
            rows.Add(new PairRow(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : DateTime.Parse(r.GetString(4))));
        return SavedPair.Group(rows);
    }

    /// <summary>Забуває пару повністю: за кодом постачальника, штрихкодом і всіма прочитаними назвами.</summary>
    public void DeletePair(SavedPair pair)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        // Код теж звіряємо: якщо ключ тим часом перепризначили на інший товар, нову пару не чіпаємо.
        cmd.CommandText = "DELETE FROM invoice_pair WHERE key=$k AND arm_code=$a";
        var k = cmd.Parameters.Add("$k", SqliteType.Text);
        cmd.Parameters.AddWithValue("$a", pair.ArmCode);
        foreach (var row in pair.Rows) { k.Value = row.Key; cmd.ExecuteNonQuery(); }
        tx.Commit();
    }

    /// <summary>Повертає щойно видалену пару. Новіший вибір людини не перезаписує.</summary>
    public void RestorePair(SavedPair pair) => WritePairs(pair.Rows, replace: false);

    void WritePairs(IEnumerable<PairRow> rows, bool replace)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO invoice_pair(key, arm_code, supplier, name, saved_at) VALUES($k,$a,$s,$n,$at) ON CONFLICT(key) DO "
            + (replace ? "UPDATE SET arm_code=$a, supplier=$s, name=$n, saved_at=$at" : "NOTHING");
        foreach (var row in rows)
        {
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$k", row.Key);
            cmd.Parameters.AddWithValue("$a", row.ArmCode);
            cmd.Parameters.AddWithValue("$s", (object?)row.Supplier ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$n", (object?)row.Name ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$at", (object?)row.SavedAt?.ToString("o") ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Запам'ятовує, що для накладної створено файл .UPM (див. <see cref="InvoiceHistory"/>).</summary>
    public void SaveMadeInvoice(MadeInvoice m)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO invoice_made(supplier, number, date, total, file, made_at) VALUES($s,$n,$d,$t,$f,$at)";
        cmd.Parameters.AddWithValue("$s", (object?)m.Supplier ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$n", (object?)m.Number ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$d", (object?)m.Date?.ToString("yyyy-MM-dd", Inv) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$t", (object?)m.Total?.ToString(Inv) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$f", m.File);
        cmd.Parameters.AddWithValue("$at", m.MadeAt.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public List<MadeInvoice> LoadMadeInvoices()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT supplier, number, date, total, file, made_at FROM invoice_made";
        using var r = cmd.ExecuteReader();
        string? Text(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        var list = new List<MadeInvoice>();
        while (r.Read())
            list.Add(new(Text(0), Text(1), Text(2) is { } d ? DateOnly.ParseExact(d, "yyyy-MM-dd", Inv) : null,
                Text(3) is { } t ? decimal.Parse(t, Inv) : null, r.GetString(4), DateTime.Parse(r.GetString(5))));
        return list;
    }

    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    public void LogCheck(int products, int found)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO market_check(finished_at, products, found) VALUES($at,$n,$f)";
        cmd.Parameters.AddWithValue("$at", DateTime.Now.ToString("o"));
        cmd.Parameters.AddWithValue("$n", products);
        cmd.Parameters.AddWithValue("$f", found);
        cmd.ExecuteNonQuery();
    }

    public DateTime? LastCheck()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT finished_at FROM market_check ORDER BY id DESC LIMIT 1";
        return cmd.ExecuteScalar() is string s ? DateTime.Parse(s) : null;
    }

    public List<MarketPrice> LoadPrices()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT code, chain, title, price, url, checked_at FROM market_price";
        using var r = cmd.ExecuteReader();
        var list = new List<MarketPrice>();
        while (r.Read())
            list.Add(new MarketPrice(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2),
                (decimal)r.GetDouble(3), r.IsDBNull(4) ? "" : r.GetString(4), DateTime.Parse(r.GetString(5))));
        return list;
    }
}
