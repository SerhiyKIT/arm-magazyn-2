using System.Globalization;
using System.Text;
using ArmHelper.Core.Models;

namespace ArmHelper.Core.Services;

/// <summary>Додаткові поля картки товару, які ARM пише в рядок накладної.</summary>
public sealed record ArmCard(int Storage, int Category, int NoDiscount);

/// <summary>
/// Файл накладної ARM (.UPM), формат знято зі справжнього «Експорту накладної» (ARM 3.1401):
/// два масиви рядків UTF-16 у записі MFC CArchive. Перший — рядки накладної по 12 полів,
/// другий — картки товарів по 15 полів. Картки лишаємо порожніми: усі товари вже є в ARM.
/// </summary>
public static class UpmFile
{
    public const int LineFields = 12;

    /// <summary>
    /// Рядки для ARM. Під час проведення ARM записує ціну з накладної в картку товару,
    /// тому тут стоїть поточна ціна продажу: так вона не зміниться.
    /// </summary>
    public static List<string[]> Lines(IEnumerable<(InvoiceLine line, Product product)> rows, IReadOnlyDictionary<string, ArmCard> cards)
    {
        var list = new List<string[]>();
        // ARM шукає рядок накладної за кодом, тож один товар має бути в накладній один раз.
        foreach (var g in rows.GroupBy(r => r.product.Code))
        {
            var p = g.First().product;
            if (g.Any(r => r.line is not { Quantity: > 0, Cost: >= 0 }))
                throw new InvalidDataException($"Немає кількості або закупки: {p.Name}.");
            if (p.Price <= 0) throw new InvalidDataException($"В ARM немає ціни продажу: {p.Name}.");
            var quantity = g.Sum(r => r.line.Quantity!.Value);
            var cost = Math.Round(g.Sum(r => r.line.Quantity!.Value * r.line.Cost!.Value) / quantity, 2, MidpointRounding.AwayFromZero);
            var markup = cost > 0 ? (p.Price / cost - 1) * 100 : 0;
            var card = cards.GetValueOrDefault(p.Code) ?? new ArmCard(0, 0, 0);
            list.Add(new[]
            {
                p.Code, p.Name, F(cost, "0.00"), F(markup, "0.00"), F(p.Price, "0.00"), p.ByWeight ? "1" : "0", F(quantity, "0.000"),
                F(card.Storage, "0"), F(card.Category, "0"), F(card.NoDiscount, "0"), "0", F(p.Quantity, "0.000"),
            });
        }
        return list;
    }

    public static byte[] Write(IEnumerable<string[]> lines) => WriteArrays(lines.SelectMany(l => l).ToArray(), Array.Empty<string>());

    public static byte[] WriteArrays(params string[][] arrays)
    {
        var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        foreach (var a in arrays)
        {
            w.Write(checked((ushort)a.Length));
            foreach (var s in a)
            {
                w.Write(new byte[] { 0xFF, 0xFE, 0xFF });
                if (s.Length < 255) w.Write((byte)s.Length);
                else { w.Write((byte)255); w.Write(checked((ushort)s.Length)); }
                w.Write(Encoding.Unicode.GetBytes(s));
            }
        }
        w.Flush();
        return ms.ToArray();
    }

    public static List<string[]> Read(byte[] data)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        var arrays = new List<string[]>();
        try
        {
            while (r.BaseStream.Position < data.Length)
            {
                var a = new string[r.ReadUInt16()];
                for (var i = 0; i < a.Length; i++)
                {
                    if (r.ReadByte() != 0xFF || r.ReadByte() != 0xFE || r.ReadByte() != 0xFF) throw new InvalidDataException("Це не файл накладної ARM.");
                    int n = r.ReadByte();
                    if (n == 255) n = r.ReadUInt16();
                    var b = r.ReadBytes(n * 2);
                    if (b.Length != n * 2) throw new EndOfStreamException();
                    a[i] = Encoding.Unicode.GetString(b);
                }
                arrays.Add(a);
            }
        }
        catch (EndOfStreamException) { throw new InvalidDataException("Файл накладної ARM обрізаний."); }
        return arrays;
    }

    static string F(decimal v, string format) => v.ToString(format, CultureInfo.InvariantCulture);
}
