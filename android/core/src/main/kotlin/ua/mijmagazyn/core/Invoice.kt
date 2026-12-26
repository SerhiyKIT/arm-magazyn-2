package ua.mijmagazyn.core

import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.descriptors.PrimitiveKind
import kotlinx.serialization.descriptors.PrimitiveSerialDescriptor
import kotlinx.serialization.encoding.Decoder
import kotlinx.serialization.encoding.Encoder
import java.math.BigDecimal
import java.math.RoundingMode

object DecimalSerializer : KSerializer<BigDecimal> {
    override val descriptor = PrimitiveSerialDescriptor("Decimal", PrimitiveKind.STRING)
    override fun serialize(encoder: Encoder, value: BigDecimal) = encoder.encodeString(value.toPlainString())
    override fun deserialize(decoder: Decoder): BigDecimal = BigDecimal(decoder.decodeString())
}

typealias Decimal = @Serializable(DecimalSerializer::class) BigDecimal

/** Товар, вибраний в ARM для рядка накладної. */
@Serializable
data class ArmLink(val code: String, val name: String)

@Serializable
data class InvoiceLine(
    val id: String,
    val name: String = "",
    val barcode: String = "",
    /** Код товару в постачальника, наприклад 7178 у «7178 Хек тушка». */
    val supplierCode: String = "",
    val unit: String = "",
    val quantity: Decimal? = null,
    /** Закупівельна ціна за одиницю. */
    val cost: Decimal? = null,
    /** Сума з паперової накладної. Потрібна для звірки. */
    val sum: Decimal? = null,
    val arm: ArmLink? = null,
    /**
     * true, якщо пару підтвердила людина або її знайдено за штрихкодом чи пам'яттю.
     * Якщо при цьому arm порожній, людина сказала, що такого товару в ARM ще немає.
     */
    val confirmed: Boolean = false,
    /** Чи передавати рядок у файл. */
    val included: Boolean = true,
) {
    val computedSum: BigDecimal?
        get() = if (quantity == null || cost == null) null
        else quantity.multiply(cost).setScale(2, RoundingMode.HALF_UP)

    /** Сума рядка: з паперу, а якщо її немає, то порахована. */
    val effectiveSum: BigDecimal? get() = sum ?: computedSum
}

@Serializable
data class Invoice(
    val id: String,
    val createdAt: Long,
    val supplier: String = "",
    val number: String = "",
    /** YYYY-MM-DD або порожньо. */
    val date: String = "",
    val total: Decimal? = null,
    val lines: List<InvoiceLine> = emptyList(),
    val exportedAt: Long? = null,
)

/** Перевірки, які ловлять помилки розпізнавання. */
object Checks {
    /** Постачальники округлюють ціну до копійки, тож сума може трохи відрізнятися. */
    private fun tolerance(quantity: BigDecimal): BigDecimal =
        quantity.abs().multiply(BigDecimal("0.005")).max(BigDecimal("0.02"))

    fun lineProblems(line: InvoiceLine): List<String> = buildList {
        if (line.name.isBlank()) add("Немає назви")
        if (line.quantity == null || line.quantity.signum() <= 0) add("Немає кількості")
        if (line.cost == null || line.cost.signum() < 0) add("Немає ціни закупівлі")
        val computed = line.computedSum
        if (computed != null && line.sum != null && line.quantity != null &&
            (computed - line.sum).abs() > tolerance(line.quantity)
        ) add("Кількість × ціна = ${money(computed)}, а в накладній ${money(line.sum)}")
        if (line.barcode.isNotBlank() && !Ean.isValid(line.barcode)) add("Штрихкод має помилку")
    }

    fun linesTotal(invoice: Invoice): BigDecimal =
        invoice.lines.mapNotNull { it.effectiveSum }.fold(BigDecimal.ZERO, BigDecimal::add)

    /** Різниця між підсумком накладної та сумою всіх рядків; null, якщо підсумку немає. */
    fun totalDifference(invoice: Invoice): BigDecimal? =
        invoice.total?.let { linesTotal(invoice) - it }?.setScale(2, RoundingMode.HALF_UP)

    /** Рядки, з якими накладну ще не можна передати. */
    fun blocking(line: InvoiceLine): Boolean =
        line.included && (!line.confirmed ||
            line.quantity == null || line.quantity.signum() <= 0 || line.cost == null || line.cost.signum() < 0)
}

/** Код постачальника на початку назви: «7178 Хек…» → 7178. */
fun supplierCodeOf(name: String): String =
    Regex("^\\s*(\\d{3,8})\\s+\\p{L}").find(name)?.groupValues?.get(1).orEmpty()

object Ean {
    /** EAN-8, UPC-A, EAN-13, GTIN-14 з правильною контрольною цифрою. */
    fun isValid(code: String): Boolean {
        if (code.length !in setOf(8, 12, 13, 14) || code.any { it !in '0'..'9' }) return false
        val sum = code.dropLast(1).reversed().foldIndexed(0) { i, acc, c -> acc + (c - '0') * if (i % 2 == 0) 3 else 1 }
        return (10 - sum % 10) % 10 == code.last() - '0'
    }
}

/** «1 234,56» → 1234.56. Повертає null, якщо це не число. */
fun parseDecimal(text: String): BigDecimal? {
    val clean = text.filterNot { it.isWhitespace() || it == '\u00A0' || it == '\u202F' }.replace(',', '.')
    if (!Regex("-?\\d{1,12}(\\.\\d{0,6})?|-?\\.\\d{1,6}").matches(clean)) return null
    return clean.toBigDecimalOrNull()
}

fun money(value: BigDecimal): String = value.setScale(2, RoundingMode.HALF_UP).toPlainString().replace('.', ',')

fun plain(value: BigDecimal): String =
    (if (value.signum() == 0) BigDecimal.ZERO else value.stripTrailingZeros()).toPlainString().replace('.', ',')
