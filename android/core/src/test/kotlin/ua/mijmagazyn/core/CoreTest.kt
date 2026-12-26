package ua.mijmagazyn.core

import kotlinx.serialization.json.*
import org.junit.jupiter.api.Assumptions.assumeTrue
import java.io.ByteArrayInputStream
import java.io.File
import java.math.BigDecimal
import java.util.zip.ZipInputStream
import kotlin.test.*

private fun d(s: String) = BigDecimal(s)
private fun line(name: String, barcode: String, unit: String, q: String, cost: String, sum: String) =
    InvoiceLine(name, name, barcode, unit = unit, quantity = d(q), cost = d(cost), sum = d(sum), supplierCode = supplierCodeOf(name))

/** Накладна за зразком справжньої: ціни, постачальник і покупець вигадані. */
private val sample = listOf(
    line("7178 Хек тушка св/м 300-500 15кг IQF (Okean gold)", "2001000205806", "кг", "15", "157.27", "2359.05"),
    line("7029 Суповий набір лосося (13шт по 1кг)", "2001000180003", "кг", "13", "44.36", "576.68"),
    line("3038 Мойва з/г 6*0,7кг /Veladis/", "4823097902189", "шт", "6", "141.46", "848.76"),
    line("7054 Пангасіус філе б/ш 220+ короб 5кг(Klion group)", "2001000106646", "кг", "5", "125.01", "625.05"),
    line("7337 Креветка в панцирі з/г в/м 90-120 5кг (Полар)", "2001000168712", "кг", "5", "403.51", "2017.55"),
    line("8333 Вареники з картоплею Пан-Вареник (великі) 2*3кг (СХ) (1028)", "4820268713032", "кг", "3", "78.77", "236.31"),
    line("8342 Пельмені Преміум руч ліпка 2*3кг (СХ)(1020)", "2001000206025", "кг", "3", "176.09", "528.27"),
    line("8343 Вареники з лівером (великі) 2*3кг (СХ) (1036)", "4820268713193", "кг", "3", "100.28", "300.84"),
    line("1649 Крабові палички 2000г Aqua Vita/Водний Світ/", "4820088413112", "кг", "2", "208.80", "417.60"),
)

class CoreTest {
    private val catalog = listOf(
        ArmItem("4823097902189", "Мойва 0,7", d("118.76"), d("152.25")),
        ArmItem("482002670843", "мойва вагова заморожена", d("62.64"), d("108.75")),
        ArmItem("8733768779", "креветки в панцирі", d("389.80"), d("473.28")),
        ArmItem("4820004661467", "закуска з креветками", d("27.04"), d("33.93")),
        ArmItem("4820171995143", "Вареники з картоплею", d("60.55"), d("75.69")),
        ArmItem("9016", "вареники з картоплею еліка", d("49.42"), d("61.77")),
    )

    @Test fun decimals() {
        assertEquals(d("1234.56"), parseDecimal("1 234,56"))
        assertEquals(d("15.000"), parseDecimal("15.000"))
        for (bad in listOf("", "-", "abc", "1.2.3", "1e999999999")) assertNull(parseDecimal(bad), bad)
        assertEquals("15", plain(d("15.000"))); assertEquals("100", plain(d("100"))); assertEquals("0", plain(d("0.00")))
    }

    @Test fun ean() {
        // На папері один штрихкод надруковано з помилкою, програма має це помітити.
        assertEquals(listOf("2001000180003"), sample.map { it.barcode }.filterNot(Ean::isValid))
        assertFalse(Ean.isValid("4823097902188")); assertFalse(Ean.isValid("9016"))
    }

    @Test fun sampleAddsUp() {
        val inv = Invoice("1", 0, total = d("7910.11"), lines = sample)
        assertEquals(listOf("Штрихкод має помилку"), sample.flatMap(Checks::lineProblems))
        assertEquals(0, Checks.totalDifference(inv)!!.signum())
        assertEquals(d("-417.60"), Checks.totalDifference(inv.copy(lines = sample.dropLast(1))))
    }

    @Test fun misreadQuantityIsReported() {
        // Кількість ящиків замість кілограмів.
        assertTrue(Checks.lineProblems(sample[0].copy(quantity = d("1"))).single().startsWith("Кількість"))
    }

    @Test fun matching() {
        val m = Matcher(catalog)
        val byBarcode = Linker.link("Рибний світ", sample[2], m, Memory())
        assertEquals("4823097902189", byBarcode.arm?.code); assertTrue(byBarcode.confirmed)

        val byName = Linker.link("Рибний світ", sample[4], m, Memory())
        assertEquals("8733768779", byName.arm?.code); assertFalse(byName.confirmed)
        assertTrue(Checks.blocking(byName))

        // Людина вибрала інший товар: далі він підставляється сам.
        val chosen = sample[5].copy(arm = ArmLink("9016", "вареники з картоплею еліка"), confirmed = true)
        val memory = Memory().remember("Рибний світ", chosen)
        val again = Linker.link("Рибний світ", sample[5].copy(id = "new"), m, memory)
        assertEquals("9016", again.arm?.code); assertTrue(again.confirmed)
        // Назву прочитано інакше, але код постачальника той самий.
        assertEquals("9016", Linker.link("Рибний світ", sample[5].copy(name = "8333 Варен.", barcode = ""), m, memory).arm?.code)
        // Якщо товару в ARM вже немає, пам'ять не використовується.
        assertFalse(Linker.link("Рибний світ", sample[5], Matcher(catalog.dropLast(1)), memory).confirmed)
    }

    @Test fun parsesGemini() {
        val payload = """{"supplier":"П","number":"ШТ1","date":"2026-12-09","total":7910.11,"lines":[
            {"name":"Хек","barcode":"2001000205806","unit":"кг","quantity":15.0,"cost":157.27,"sum":2359.05},
            {"name":"Без ціни","barcode":null,"unit":null,"quantity":2,"cost":null,"sum":null}]}"""
        fun wrap(text: String, finish: String = "STOP") = buildJsonObject {
            putJsonArray("candidates") { addJsonObject {
                put("finishReason", finish)
                putJsonObject("content") { putJsonArray("parts") {
                    addJsonObject { put("text", "думки"); put("thought", true) }
                    addJsonObject { put("text", text) }
                } }
            } }
        }.toString()
        val r = GeminiReader.parseResponse(wrap(payload))
        assertEquals(d("7910.11"), r.total); assertEquals("2026-12-09", r.date)
        assertEquals(d("15.0"), r.lines[0].quantity); assertNull(r.lines[1].cost); assertEquals("", r.lines[1].barcode)
        assertFailsWith<ReadException> { GeminiReader.parseResponse(wrap(payload, "MAX_TOKENS")) }
        assertFailsWith<ReadException> { GeminiReader.parseResponse(wrap("не json")) }
        assertFailsWith<ReadException> { GeminiReader.parseResponse("{}") }
        assertTrue(GeminiReader.httpError(429, "").retryOther)
        assertFalse(GeminiReader.httpError(400, "API_KEY_INVALID").retryOther)
    }

    /** Перша модель перевантажена, друга відповідає; ключ іде в заголовку, а не в адресі. */
    @Test fun fallsBackToNextModel() {
        val seen = mutableListOf<String>()
        val server = com.sun.net.httpserver.HttpServer.create(java.net.InetSocketAddress("127.0.0.1", 0), 0)
        server.createContext("/") { x ->
            seen += "${x.requestURI} ${x.requestHeaders.getFirst("x-goog-api-key")}"
            x.requestBody.readBytes()
            val ok = "second" in x.requestURI.path
            val body = """{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"{\"number\":\"5\",\"lines\":[{\"name\":\"Хек\"}]}"}]}}]}""".toByteArray()
            x.sendResponseHeaders(if (ok) 200 else 429, body.size.toLong()); x.responseBody.use { it.write(body) }
        }
        server.start()
        try {
            val r = GeminiReader("k", "http://127.0.0.1:${server.address.port}", listOf("first", "second")).read(byteArrayOf(1, 2))
            assertEquals("5", r.number); assertEquals("Хек", r.lines.single().name)
            assertEquals(listOf("/models/first:generateContent k", "/models/second:generateContent k"), seen)
        } finally { server.stop(0) }
    }

    @Test fun exports() {
        val lines = listOf(sample[0].copy(arm = ArmLink("00056", "Хек <вага> & ін."), confirmed = true), sample[1].copy(included = false))
        val inv = Invoice("1", 0, number = "ШТ/77", total = d("7910.11"), lines = lines)
        val o = Json.parseToJsonElement(Export.json(inv)).jsonObject
        val l = o["lines"]!!.jsonArray.single().jsonObject
        assertEquals("00056", l["armCode"]!!.jsonPrimitive.content); assertEquals("157.27", l["cost"]!!.jsonPrimitive.content)
        assertEquals("7178", l["supplierCode"]!!.jsonPrimitive.content); assertTrue(l["matchConfirmed"]!!.jsonPrimitive.boolean)
        assertEquals(JsonNull, o["supplier"]); assertFalse("price" in l)
        assertEquals("Накладна ШТ-77", Export.fileName(inv))
        val files = HashMap<String, String>()
        ZipInputStream(ByteArrayInputStream(Export.xlsx(inv))).use { z -> generateSequence { z.nextEntry }.forEach { files[it.name] = z.readBytes().decodeToString() } }
        assertTrue("Хек &lt;вага&gt; &amp; ін." in files["xl/worksheets/sheet1.xml"]!!)
    }

    @Test fun storage() {
        val inv = Invoice("1", 5, lines = sample)
        assertEquals(inv, Json.decodeFromString(Invoice.serializer(), Json.encodeToString(Invoice.serializer(), inv)))
        assertEquals(catalog, CatalogFile.decode(CatalogFile.encode(catalog)))
    }

    /** Вигадані товари; великий файл перевіряє рядки, розбиті між записами. */
    @Test fun readsXls() {
        for ((file, count) in mapOf("small.xls" to 3, "big.xls" to 600)) {
            val items = javaClass.getResourceAsStream("/$file")!!.use { ArmExportReader.read(it) }
            assertEquals(count, items.size)
            items.forEachIndexed { n, item ->
                val i = n + 1
                assertEquals("%05d".format(i), item.code)
                assertEquals(if (i % 7 == 0) "Item $i" else "Вигаданий товар № $i для перевірки", item.name)
                assertEquals(0, (if (i % 2 == 1) d("0.25") * i.toBigDecimal() else d("$i.50")).compareTo(item.cost))
                assertEquals(0, i.toBigDecimal().compareTo(item.price))
            }
        }
    }

    @Test fun wrongFile() {
        assertFailsWith<CatalogFormatException> { ArmExportReader.read(ByteArrayInputStream("текст".toByteArray())) }
    }

    /** Запускається лише з ARM_EXPORT=шлях до справжнього експорту. */
    @Test fun realExport() {
        val path = System.getProperty("armExport").orEmpty()
        assumeTrue(path.isNotEmpty())
        val items = File(path).inputStream().use { ArmExportReader.read(it) }
        println("Товарів: ${items.size}")
        File(System.getProperty("java.io.tmpdir"), "catalog.tsv").writeText(CatalogFile.encode(items))
        val m = Matcher(items)
        for (l in sample) {
            println(l.name)
            m.suggest(l.name, l.cost).forEach { println("   %.2f %s %s %s".format(it.score, it.item.code, it.item.name, it.item.cost)) }
        }
    }
}
