package ua.mijmagazyn.app

import android.app.Application
import android.graphics.Bitmap
import android.graphics.ImageDecoder
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import ua.mijmagazyn.core.*
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.util.UUID

class MainViewModel(app: Application, private val saved: SavedStateHandle) : AndroidViewModel(app) {
    private val storage = Storage(app)
    private val vault = KeyVault(app)
    private var memory = Memory()

    var loaded by mutableStateOf(false); private set
    var invoices by mutableStateOf(emptyList<Invoice>()); private set
    var matcher by mutableStateOf(Matcher(emptyList())); private set
    var catalogSize by mutableStateOf(0); private set
    var catalogDate by mutableStateOf<Long?>(null); private set
    var hasKey by mutableStateOf(vault.geminiKey.isNotEmpty()); private set
    var busy by mutableStateOf<String?>(null); private set
    var message by mutableStateOf<String?>(null)

    // Камера може витіснити додаток з пам'яті, тож відкритий екран зберігається окремо.
    var openId by mutableStateOf(saved.get<String>("open")); private set
    var openLine by mutableStateOf(saved.get<String>("line")); private set
    var settings by mutableStateOf(saved.get<Boolean>("settings") == true); private set

    val current: Invoice? get() = invoices.find { it.id == openId }

    init {
        viewModelScope.launch {
            val (list, items) = withContext(Dispatchers.IO) { memory = storage.loadMemory(); storage.loadInvoices() to storage.loadCatalog() }
            invoices = list
            useCatalog(items)
            loaded = true
        }
    }

    private suspend fun useCatalog(items: List<ArmItem>) {
        matcher = withContext(Dispatchers.Default) { Matcher(items) }
        catalogSize = items.size
        catalogDate = storage.catalogDate
    }

    fun open(id: String?) { openId = id; saved["open"] = id; showLine(null) }
    fun showLine(id: String?) { openLine = id; saved["line"] = id }
    fun showSettings(show: Boolean) { settings = show; saved["settings"] = show }

    private fun put(invoice: Invoice) {
        invoices = (invoices.filter { it.id != invoice.id } + invoice).sortedByDescending { it.createdAt }
        try { storage.save(invoice) } catch (e: IOException) { message = "Не вдалося зберегти: у телефоні закінчилося місце." }
    }

    fun update(change: (Invoice) -> Invoice) { current?.let { put(change(it)) } }
    fun updateLine(line: InvoiceLine) {
        update { inv -> inv.copy(lines = if (inv.lines.any { it.id == line.id }) inv.lines.map { if (it.id == line.id) line else it } else inv.lines + line) }
        if (line.confirmed && line.arm != null) remember(listOf(line))
    }
    fun deleteLine(id: String) { update { inv -> inv.copy(lines = inv.lines.filter { it.id != id }) }; showLine(null) }

    fun confirmAll() {
        val waiting = current?.lines.orEmpty().filter { it.included && !it.confirmed && it.arm != null }.map { it.copy(confirmed = true) }
        update { inv -> inv.copy(lines = inv.lines.map { l -> waiting.find { it.id == l.id } ?: l }) }
        remember(waiting)
    }

    private fun remember(lines: List<InvoiceLine>) {
        val supplier = current?.supplier.orEmpty()
        memory = lines.fold(memory) { m, l -> m.remember(supplier, l) }
        try { storage.saveMemory(memory) } catch (e: IOException) { message = "Не вдалося зберегти: у телефоні закінчилося місце." }
    }

    fun newInvoice() {
        val invoice = Invoice(UUID.randomUUID().toString(), System.currentTimeMillis())
        put(invoice); open(invoice.id)
    }
    fun newLine() { val line = InvoiceLine(UUID.randomUUID().toString()); updateLine(line); showLine(line.id) }
    fun deleteInvoice(id: String) { storage.delete(id); invoices = invoices.filter { it.id != id }; if (openId == id) open(null) }

    fun duplicateOf(invoice: Invoice): Boolean = invoice.number.isNotBlank() && invoices.any {
        it.id != invoice.id && it.number.equals(invoice.number, true) && it.supplier.trim().equals(invoice.supplier.trim(), true)
    }

    /** Читає фото. Якщо накладна відкрита, рядки додаються до неї як наступна сторінка. */
    fun readPhoto(uri: Uri) {
        if (busy != null) return
        busy = "Читаю накладну… Зазвичай це до хвилини."
        viewModelScope.launch {
            try {
                val read = withContext(Dispatchers.IO) { GeminiReader(vault.geminiKey).read(jpeg(uri)) }
                val target = current ?: Invoice(UUID.randomUUID().toString(), System.currentTimeMillis())
                val supplier = target.supplier.ifBlank { read.supplier }
                val lines = withContext(Dispatchers.Default) { read.lines.map { Linker.link(supplier, it, matcher, memory) } }
                put(target.copy(
                    supplier = supplier, number = target.number.ifBlank { read.number }, date = target.date.ifBlank { read.date },
                    total = target.total ?: read.total, lines = target.lines + lines,
                ))
                open(target.id)
            } catch (e: ReadException) {
                message = e.message
            } catch (e: IOException) {
                message = "Не вдалося відкрити фото. Спробуйте ще раз."
            } finally {
                busy = null
            }
        }
    }

    /** Повертає фото рівно, зменшує його і відкидає службові дані, зокрема місце зйомки. */
    private fun jpeg(uri: Uri): ByteArray {
        val source = ImageDecoder.createSource(getApplication<Application>().contentResolver, uri)
        val bitmap = ImageDecoder.decodeBitmap(source) { decoder, info, _ ->
            decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
            val scale = MAX_SIDE.toFloat() / maxOf(info.size.width, info.size.height)
            if (scale < 1) decoder.setTargetSize((info.size.width * scale).toInt().coerceAtLeast(1), (info.size.height * scale).toInt().coerceAtLeast(1))
        }
        return ByteArrayOutputStream().also { bitmap.compress(Bitmap.CompressFormat.JPEG, 90, it); bitmap.recycle() }.toByteArray()
    }

    fun importCatalog(uri: Uri) {
        if (busy != null) return
        busy = "Завантажую товари ARM…"
        viewModelScope.launch {
            try {
                val items = withContext(Dispatchers.IO) {
                    val input = getApplication<Application>().contentResolver.openInputStream(uri) ?: throw IOException()
                    input.use(ArmExportReader::read).also {
                        if (it.isEmpty()) throw CatalogFormatException("У файлі немає товарів.")
                        storage.saveCatalog(it)
                    }
                }
                useCatalog(items)
                relink()
                message = "Завантажено товарів: ${items.size}"
            } catch (e: CatalogFormatException) {
                message = e.message
            } catch (e: IOException) {
                message = "Не вдалося відкрити файл."
            } finally {
                busy = null
            }
        }
    }

    /** Після оновлення списку товарів наново підбирає пари в накладних, які ще не передано. */
    private suspend fun relink() {
        val updated = withContext(Dispatchers.Default) {
            invoices.filter { it.exportedAt == null }.map { inv -> inv.copy(lines = inv.lines.map { Linker.link(inv.supplier, it, matcher, memory) }) }
        }
        updated.forEach(::put)
    }

    fun saveKey(key: String) {
        if (busy != null) return
        busy = "Перевіряю ключ…"
        viewModelScope.launch {
            try {
                withContext(Dispatchers.IO) { GeminiReader(key.trim()).checkKey() }
                vault.geminiKey = key; hasKey = true
                message = "Ключ працює, збережено."
            } catch (e: ReadException) {
                message = e.message
            } finally {
                busy = null
            }
        }
    }
    fun removeKey() { vault.geminiKey = ""; hasKey = false }

    /** Готує файли для передачі: таблицю для людини і дані для «Мій магазин». */
    fun exportFiles(): List<File>? {
        val invoice = current ?: return null
        return try {
            val dir = File(getApplication<Application>().cacheDir, "share").apply { deleteRecursively(); mkdirs() }
            val name = Export.fileName(invoice)
            listOf(
                File(dir, "$name.xlsx").apply { writeBytes(Export.xlsx(invoice)) },
                File(dir, "$name.json").apply { writeText(Export.json(invoice)) },
            ).also { put(invoice.copy(exportedAt = System.currentTimeMillis())) }
        } catch (e: IOException) {
            message = "Не вдалося створити файл: у телефоні закінчилося місце."
            null
        }
    }

    private companion object { const val MAX_SIDE = 3000 }
}
