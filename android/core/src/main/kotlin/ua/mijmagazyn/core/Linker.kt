package ua.mijmagazyn.core

import kotlinx.serialization.Serializable

/** Пари «товар постачальника → товар ARM», які людина вже підтвердила. */
@Serializable
data class Memory(val pairs: Map<String, ArmLink> = emptyMap()) {
    private fun norm(s: String) = s.lowercase().replace(Regex("[^\\p{L}\\p{N}]+"), " ").trim()

    /** Код постачальника надійніший за назву: її ШІ може прочитати трохи інакше. */
    private fun keys(supplier: String, line: InvoiceLine): List<String> = buildList {
        if (norm(supplier).isNotEmpty() && line.supplierCode.isNotEmpty()) add("c:${norm(supplier)}:${line.supplierCode}")
        if (Ean.isValid(line.barcode)) add("b:${line.barcode}")
        if (norm(line.name).isNotEmpty()) add("n:${norm(line.name)}")
    }

    fun find(supplier: String, line: InvoiceLine): ArmLink? = keys(supplier, line).firstNotNullOfOrNull { pairs[it] }

    fun remember(supplier: String, line: InvoiceLine): Memory {
        val arm = line.arm ?: return this
        return copy(pairs = pairs + keys(supplier, line).associateWith { arm })
    }
}

object Linker {
    /** Слабші збіги видно у списку варіантів, але самі вони не підставляються. */
    private const val MIN_SCORE = 0.62

    /**
     * Підбирає товар ARM. Підтвердженими одразу вважаються лише пари з пам'яті
     * та точний збіг штрихкоду. Схожі за назвою лишаються пропозицією.
     */
    fun link(supplier: String, line: InvoiceLine, matcher: Matcher, memory: Memory): InvoiceLine {
        if (line.confirmed) return line
        memory.find(supplier, line)?.let { known ->
            // Товар могли видалити або перейменувати в ARM після останнього експорту.
            matcher.byCode(known.code)?.let { return line.copy(arm = ArmLink(it.code, it.name), confirmed = true) }
        }
        if (Ean.isValid(line.barcode)) matcher.byCode(line.barcode)?.let {
            return line.copy(arm = ArmLink(it.code, it.name), confirmed = true)
        }
        val best = matcher.suggest(line.name, line.cost, 1).firstOrNull()?.takeIf { it.score >= MIN_SCORE }
        return line.copy(arm = best?.let { ArmLink(it.item.code, it.item.name) }, confirmed = false)
    }
}
