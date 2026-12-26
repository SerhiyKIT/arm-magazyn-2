package ua.mijmagazyn.core

import kotlinx.serialization.json.*
import java.io.ByteArrayOutputStream
import java.math.BigDecimal
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/**
 * Файли для передачі накладної на комп'ютер.
 * Ціни продажу в них немає навмисно: накладна не повинна її змінювати.
 */
object Export {
    fun fileName(invoice: Invoice): String {
        val id = invoice.number.ifBlank { invoice.date }.ifBlank { invoice.id.take(8) }
        return "Накладна " + id.replace(Regex("[^\\p{L}\\p{N}._-]+"), "-")
    }

    private fun lines(invoice: Invoice) = invoice.lines.filter { it.included }

    /** Дані для програми «Мій магазин» на комп'ютері. */
    fun json(invoice: Invoice): String {
        fun JsonObjectBuilder.text(name: String, v: String?) = put(name, v?.ifBlank { null })
        fun JsonObjectBuilder.number(name: String, v: BigDecimal?) = put(name, v?.let { JsonPrimitive(it) } ?: JsonNull)
        return pretty.encodeToString(JsonObject.serializer(), buildJsonObject {
            put("format", "arm-invoice")
            put("version", 1)
            text("supplier", invoice.supplier)
            text("number", invoice.number)
            text("date", invoice.date)
            number("total", invoice.total)
            putJsonArray("lines") {
                for (l in lines(invoice)) addJsonObject {
                    text("armCode", l.arm?.code)
                    text("armName", l.arm?.name)
                    put("matchConfirmed", l.arm != null && l.confirmed)
                    text("supplierName", l.name)
                    text("supplierCode", l.supplierCode)
                    text("barcode", l.barcode)
                    text("unit", l.unit)
                    number("quantity", l.quantity)
                    number("cost", l.cost)
                    number("sum", l.effectiveSum)
                }
            }
        })
    }

    /** Таблиця Excel. Коди записані текстом, щоб не губилися нулі на початку. */
    fun xlsx(invoice: Invoice): ByteArray {
        val rows = buildList<List<Any?>> {
            add(listOf("Код в ARM", "Назва в ARM", "Од.", "Кількість", "Закупка", "Сума", "Назва в накладній", "Штрихкод у накладній"))
            for (l in lines(invoice)) add(listOf(l.arm?.code, l.arm?.name, l.unit, l.quantity, l.cost, l.effectiveSum, l.name, l.barcode))
        }
        val sheet = buildString {
            append(HEAD).append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><cols>""")
            listOf(18, 42, 6, 11, 11, 12, 52, 18).forEachIndexed { i, w -> append("""<col min="${i + 1}" max="${i + 1}" width="$w" customWidth="1"/>""") }
            append("</cols><sheetData>")
            rows.forEachIndexed { r, row ->
                append("""<row r="${r + 1}">""")
                row.forEachIndexed { c, v ->
                    val ref = "${'A' + c}${r + 1}"
                    when (v) {
                        null, "" -> {}
                        is BigDecimal -> append("""<c r="$ref"><v>${v.toPlainString()}</v></c>""")
                        else -> append("""<c r="$ref" t="inlineStr"><is><t xml:space="preserve">${escape(v.toString())}</t></is></c>""")
                    }
                }
                append("</row>")
            }
            append("</sheetData></worksheet>")
        }
        val out = ByteArrayOutputStream()
        ZipOutputStream(out).use { zip ->
            fun file(name: String, text: String) { zip.putNextEntry(ZipEntry(name)); zip.write(text.toByteArray()); zip.closeEntry() }
            file("[Content_Types].xml", HEAD + """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/></Types>""")
            file("_rels/.rels", HEAD + """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""")
            file("xl/workbook.xml", HEAD + """<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="Накладна" sheetId="1" r:id="rId1"/></sheets></workbook>""")
            file("xl/_rels/workbook.xml.rels", HEAD + """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>""")
            file("xl/worksheets/sheet1.xml", sheet)
        }
        return out.toByteArray()
    }

    private val pretty = Json { prettyPrint = true }

    private const val HEAD = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>"""

    private fun escape(s: String) = s
        .filter { it >= ' ' || it == '\t' || it == '\n' }
        .replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
}
