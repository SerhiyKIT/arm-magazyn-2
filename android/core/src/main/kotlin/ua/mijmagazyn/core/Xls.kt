package ua.mijmagazyn.core

import java.io.ByteArrayOutputStream
import java.math.BigDecimal
import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * Мінімальне читання першого аркуша XLS (BIFF8, Excel 97–2003): лише текст і числа.
 * Готові бібліотеки або не відкривають файл, який створює ARM, або завеликі для телефону.
 */
internal object Xls {
    /** Рядки аркуша: номер колонки → текст. */
    fun firstSheet(file: ByteArray): List<Map<Int, String>> {
        val records = records(workbookStream(file))
        val strings = sharedStrings(records)
        val rows = sortedMapOf<Int, MutableMap<Int, String>>()
        fun put(row: Int, col: Int, value: String) { rows.getOrPut(row) { HashMap() }[col] = value }

        val offset = records.first { it.type == BOUNDSHEET }.data.int(0)
        for (r in records.dropWhile { it.offset < offset }) {
            val d = r.data
            when (r.type) {
                EOF -> break
                LABELSST -> put(d.u16(0), d.u16(2), strings[d.int(6)])
                LABEL -> put(d.u16(0), d.u16(2), StringReader(listOf(d), 6).read())
                NUMBER -> put(d.u16(0), d.u16(2), number(d.double(6)))
                RK -> put(d.u16(0), d.u16(2), number(rk(d.int(6))))
                MULRK -> for (i in 0 until (d.size - 6) / 6) put(d.u16(0), d.u16(2) + i, number(rk(d.int(6 + 6 * i))))
            }
        }
        return rows.values.toList()
    }

    private const val EOF = 0x0A
    private const val CONTINUE = 0x3C
    private const val BOUNDSHEET = 0x85
    private const val MULRK = 0xBD
    private const val SST = 0xFC
    private const val LABELSST = 0xFD
    private const val NUMBER = 0x203
    private const val LABEL = 0x204
    private const val RK = 0x27E

    private class Record(val type: Int, val offset: Int, val data: ByteArray)

    private fun ByteArray.u8(i: Int) = this[i].toInt() and 0xFF
    private fun ByteArray.u16(i: Int) = u8(i) or (u8(i + 1) shl 8)
    private fun ByteArray.int(i: Int) = u16(i) or (u16(i + 2) shl 16)
    private fun ByteArray.double(i: Int) = ByteBuffer.wrap(this, i, 8).order(ByteOrder.LITTLE_ENDIAN).double

    private fun number(v: Double): String = BigDecimal.valueOf(v).stripTrailingZeros().toPlainString()

    private fun rk(v: Int): Double {
        val x = if (v and 2 != 0) (v shr 2).toDouble() else Double.fromBits((v and 3.inv()).toLong() shl 32)
        return if (v and 1 != 0) x / 100 else x
    }

    private fun records(s: ByteArray): List<Record> = buildList {
        var p = 0
        while (p + 4 <= s.size) {
            val type = s.u16(p); val size = s.u16(p + 2)
            if (p + 4 + size > s.size) break
            if (type != 0 || size != 0) add(Record(type, p, s.copyOfRange(p + 4, p + 4 + size)))
            p += 4 + size
        }
    }

    private fun sharedStrings(records: List<Record>): List<String> {
        val i = records.indexOfFirst { it.type == SST }
        if (i < 0) return emptyList()
        val parts = listOf(records[i].data) + records.drop(i + 1).takeWhile { it.type == CONTINUE }.map { it.data }
        val reader = StringReader(parts, 8)
        return List(parts[0].int(4)) { reader.read() }
    }

    /** Рядки Unicode BIFF8. Довгий список розбито на записи CONTINUE, і рядок може перейти в наступний запис. */
    private class StringReader(private val parts: List<ByteArray>, private var pos: Int) {
        private var part = 0
        private fun next() { while (pos >= parts[part].size) { part++; pos = 0 } }
        private fun u8(): Int { next(); return parts[part].u8(pos++) }
        private fun u16() = u8() or (u8() shl 8)

        fun read(): String {
            val length = u16()
            val flags = u8()
            val runs = if (flags and 8 != 0) u16() else 0
            val extra = if (flags and 4 != 0) u16() or (u16() shl 16) else 0
            var wide = flags and 1 != 0
            val text = StringBuilder(length)
            while (text.length < length) {
                if (pos >= parts[part].size) { next(); wide = u8() and 1 != 0 } // після розриву ширина символів задана заново
                text.append((if (wide) u16() else u8()).toChar())
            }
            repeat(runs * 4 + extra) { u8() }
            return text.toString()
        }
    }

    /** Дістає потік Workbook з контейнера OLE2. */
    private fun workbookStream(f: ByteArray): ByteArray {
        require(f.size >= 512 && f.int(0) == 0xE011CFD0.toInt()) { "Не XLS" }
        val sector = 1 shl f.u16(30)
        val miniSector = 1 shl f.u16(32)
        fun at(id: Int) = (id + 1) * sector
        fun sectorInts(id: Int) = List(sector / 4) { f.int(at(id) + it * 4) }

        val fatSectors = (0 until 109).map { f.int(76 + it * 4) }.filter { it >= 0 }.toMutableList()
        var dif = f.int(68)
        repeat(f.int(72)) {
            if (dif >= 0) { val s = sectorInts(dif); fatSectors += s.dropLast(1).filter { it >= 0 }; dif = s.last() }
        }
        val fat = fatSectors.take(f.int(44)).flatMap(::sectorInts)

        fun chain(start: Int, table: List<Int>): List<Int> = buildList {
            var s = start
            while (s >= 0) { require(size <= table.size) { "Пошкоджений файл" }; add(s); s = table[s] }
        }
        fun stream(start: Int): ByteArray = ByteArrayOutputStream().apply {
            for (s in chain(start, fat)) write(f, at(s), minOf(sector, f.size - at(s)))
        }.toByteArray()

        val directory = stream(f.int(48))
        fun entryName(e: Int) = String(directory, e, (directory.u16(e + 64) - 2).coerceIn(0, 64), Charsets.UTF_16LE)
        val entry = (0 until directory.size / 128).map { it * 128 }.first { entryName(it) == "Workbook" }
        val start = directory.int(entry + 116); val size = directory.int(entry + 120)
        if (size >= f.int(56)) return stream(start).copyOf(size)

        // Малі файли лежать у «міні-потоці» всередині кореневого запису.
        val mini = stream(directory.int(116))
        val miniFat = stream(f.int(60)).let { b -> List(b.size / 4) { b.int(it * 4) } }
        return ByteArrayOutputStream().apply { for (s in chain(start, miniFat)) write(mini, s * miniSector, miniSector) }.toByteArray().copyOf(size)
    }
}
