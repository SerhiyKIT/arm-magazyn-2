package ua.mijmagazyn.core

import java.io.InputStream
import java.math.BigDecimal
import kotlin.math.abs
import kotlin.math.ln

data class ArmItem(val code: String, val name: String, val cost: BigDecimal, val price: BigDecimal)

class CatalogFormatException(message: String) : Exception(message)

/** Файл «Сервіс → Експорт номенклатури» з ARM (XLS). */
object ArmExportReader {
    fun read(input: InputStream): List<ArmItem> {
        val rows = try {
            Xls.firstSheet(input.readBytes())
        } catch (e: RuntimeException) { // пошкоджений або зовсім інший файл
            throw CatalogFormatException("Файл не читається. Потрібен «Експорт номенклатури» з ARM у форматі XLS.")
        }
        val head = rows.firstOrNull() ?: throw CatalogFormatException("Файл порожній.")
        // ARM дописує номер колонки в кінці назви: «Код_1», «Ціна_5».
        fun column(name: String): Int =
            head.entries.filter { (_, h) -> h.trim() == name || h.trim().startsWith(name + "_") }.minOfOrNull { it.key }
                ?: throw CatalogFormatException("У файлі немає колонки «$name». Це точно експорт номенклатури з ARM?")
        val code = column("Код"); val name = column("Найменування")
        val cost = column("С_врт"); val price = column("Ціна")
        return rows.drop(1).mapNotNull { row ->
            fun cell(i: Int) = row[i]?.trim().orEmpty()
            if (cell(code).isEmpty()) null
            else ArmItem(cell(code), cell(name), parseDecimal(cell(cost)) ?: BigDecimal.ZERO, parseDecimal(cell(price)) ?: BigDecimal.ZERO)
        }
    }
}

/** Простий текстовий формат для зберігання списку товарів у телефоні. */
object CatalogFile {
    private fun clean(s: String) = s.replace('\t', ' ').replace('\n', ' ').replace('\r', ' ')
    fun encode(items: List<ArmItem>): String =
        items.joinToString("\n") { "${clean(it.code)}\t${clean(it.name)}\t${it.cost.toPlainString()}\t${it.price.toPlainString()}" }

    fun decode(text: String): List<ArmItem> = text.lineSequence().mapNotNull { line ->
        val p = line.split('\t')
        if (p.size != 4) null else ArmItem(p[0], p[1], BigDecimal(p[2]), BigDecimal(p[3]))
    }.toList()
}

data class Candidate(val item: ArmItem, val score: Double)

/** Пошук товару ARM для рядка накладної: за штрихкодом, а якщо його немає, за назвою і закупкою. */
class Matcher(private val items: List<ArmItem>) {
    private class Entry(val item: ArmItem, val tokens: List<String>)

    private val byCode = items.associateBy { it.code }
    private val entries = items.map { Entry(it, tokens(it.name)) }
    private val frequency = entries.flatMap { it.tokens }.groupingBy { key(it) }.eachCount()

    private fun weight(token: String) = ln((entries.size + 1.0) / ((frequency[key(token)] ?: 0) + 1.0)) + 0.5

    fun byCode(code: String): ArmItem? = byCode[code.trim()]

    /** Найкращі варіанти, найімовірніший перший. */
    fun suggest(name: String, cost: BigDecimal?, limit: Int = 5): List<Candidate> {
        val wanted = tokens(name)
        if (wanted.isEmpty()) return emptyList()
        return entries.mapNotNull { e ->
            val s = nameScore(wanted, e.tokens)
            if (s < 0.2) null else Candidate(e.item, NAME_SHARE * s + (1 - NAME_SHARE) * costScore(cost, e.item.cost))
        }.sortedByDescending { it.score }.take(limit)
    }

    /** Ручний пошук: кожне слово запиту має бути в назві або коді. */
    fun search(query: String, limit: Int = 50): List<ArmItem> {
        val words = query.lowercase().split(Regex("\\s+")).filter { it.isNotEmpty() }
        if (words.isEmpty()) return emptyList()
        return items.asSequence()
            .filter { i -> val n = i.name.lowercase(); words.all { n.contains(it) || i.code.contains(it) } }
            .sortedBy { it.name.length }.take(limit).toList()
    }

    private fun nameScore(a: List<String>, b: List<String>): Double {
        if (b.isEmpty()) return 0.0
        fun side(x: List<String>, y: List<String>): Double {
            var hit = 0.0; var all = 0.0
            for (t in x) {
                val w = weight(t); all += w
                if (y.any { same(t, it) }) hit += w
            }
            return hit / all
        }
        // Назви в ARM короткі, у накладній довгі, тож збіг слів ARM важливіший.
        return 0.35 * side(a, b) + 0.65 * side(b, a)
    }

    /** 1, якщо закупка та сама; 0, якщо відрізняється більш ніж приблизно в півтора раза. */
    private fun costScore(a: BigDecimal?, b: BigDecimal): Double {
        if (a == null || a.signum() <= 0 || b.signum() <= 0) return 0.0
        return (1 - 2.5 * abs(ln(a.toDouble() / b.toDouble()))).coerceAtLeast(0.0)
    }

    companion object {
        private const val NAME_SHARE = 0.7
        private val WORD = Regex("\\p{L}+")
        private val STOP = setOf("та", "із", "зі", "на", "для", "без", "по", "до", "от", "со", "кг", "гр", "мл", "шт", "уп", "тм", "ваговий", "вагова", "вагові", "розвісна", "короб")
        private val LATIN = mapOf(
            'а' to "a", 'б' to "b", 'в' to "v", 'г' to "g", 'ґ' to "g", 'д' to "d", 'е' to "e", 'є' to "e", 'ё' to "e",
            'ж' to "zh", 'з' to "z", 'и' to "i", 'і' to "i", 'ї' to "i", 'й' to "i", 'к' to "k", 'л' to "l", 'м' to "m",
            'н' to "n", 'о' to "o", 'п' to "p", 'р' to "r", 'с' to "s", 'т' to "t", 'у' to "u", 'ф' to "f", 'х' to "h",
            'ц' to "k", 'ч' to "ch", 'ш' to "sh", 'щ' to "sh", 'ь' to "", 'ъ' to "", 'ы' to "i", 'э' to "e", 'ю' to "u", 'я' to "a",
            'c' to "k", 'y' to "i", 'w' to "v", 'q' to "k", 'x' to "h",
        )

        /** Слова «за звучанням» латиницею, щоб Veladis і Веладіс збігалися. */
        internal fun tokens(name: String): List<String> = WORD.findAll(name.lowercase()).map { it.value }
            .filter { it.length >= 3 && it !in STOP }
            .map { w ->
                buildString {
                    for (ch in w) for (c in LATIN[ch] ?: ch.toString()) if (isEmpty() || last() != c) append(c)
                }
            }.filter { it.length >= 2 }.distinct().toList()

        private fun key(token: String) = token.take(5)

        /** Відмінкові закінчення не важливі: «креветка» = «креветки». */
        private fun same(a: String, b: String): Boolean {
            if (a == b) return true
            val short = minOf(a.length, b.length)
            if (short < 4) return false
            val common = a.commonPrefixWith(b).length
            return common >= 4 && common >= short - 2 && maxOf(a.length, b.length) - common <= 3
        }
    }
}
