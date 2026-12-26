package ua.mijmagazyn.app

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.AtomicFile
import android.util.Base64
import kotlinx.serialization.json.Json
import ua.mijmagazyn.core.*
import java.io.File
import java.security.GeneralSecurityException
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Усе зберігається лише в пам'яті додатка на телефоні. */
class Storage(context: Context) {
    private val root = context.filesDir
    private val invoices = File(root, "invoices").apply { mkdirs() }
    private val json = Json { ignoreUnknownKeys = true }

    // AtomicFile: якщо телефон вимкнеться під час запису, лишиться попередня версія.
    private fun write(file: File, text: String) = AtomicFile(file).run {
        val out = startWrite()
        try { out.write(text.toByteArray()); finishWrite(out) } catch (e: Exception) { failWrite(out); throw e }
    }
    private fun read(file: File): String? = if (file.exists()) AtomicFile(file).readFully().decodeToString() else null

    fun loadInvoices(): List<Invoice> = invoices.listFiles { f -> f.extension == "json" }.orEmpty()
        .mapNotNull { f -> runCatching { json.decodeFromString(Invoice.serializer(), read(f)!!) }.getOrNull() }
        .sortedByDescending { it.createdAt }

    fun save(invoice: Invoice) = write(File(invoices, "${invoice.id}.json"), json.encodeToString(Invoice.serializer(), invoice))
    fun delete(id: String) { File(invoices, "$id.json").delete() }

    private val catalogFile = File(root, "catalog.tsv")
    val catalogDate: Long? get() = if (catalogFile.exists()) catalogFile.lastModified() else null
    fun loadCatalog(): List<ArmItem> = read(catalogFile)?.let(CatalogFile::decode).orEmpty()
    fun saveCatalog(items: List<ArmItem>) = write(catalogFile, CatalogFile.encode(items))

    private val memoryFile = File(root, "memory.json")
    fun loadMemory(): Memory = read(memoryFile)?.let { runCatching { json.decodeFromString(Memory.serializer(), it) }.getOrNull() } ?: Memory()
    fun saveMemory(memory: Memory) = write(memoryFile, json.encodeToString(Memory.serializer(), memory))
}

/** Ключ ШІ, зашифрований ключем зі сховища Android. */
class KeyVault(context: Context) {
    private val prefs = context.getSharedPreferences("vault", Context.MODE_PRIVATE)

    private fun secret(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").run {
            init(
                KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build(),
            )
            generateKey()
        }
    }

    var geminiKey: String
        get() {
            val stored = prefs.getString("gemini", null) ?: return ""
            return try {
                val (iv, data) = stored.split(':').map { Base64.decode(it, Base64.NO_WRAP) }
                Cipher.getInstance(MODE).run { init(Cipher.DECRYPT_MODE, secret(), GCMParameterSpec(128, iv)); doFinal(data).decodeToString() }
            } catch (e: GeneralSecurityException) {
                "" // ключ шифрування втрачено (наприклад, скидання телефону): попросимо ввести знову
            }
        }
        set(value) {
            if (value.isBlank()) { prefs.edit().remove("gemini").apply(); return }
            val stored = Cipher.getInstance(MODE).run {
                init(Cipher.ENCRYPT_MODE, secret())
                val data = doFinal(value.trim().toByteArray())
                Base64.encodeToString(iv, Base64.NO_WRAP) + ":" + Base64.encodeToString(data, Base64.NO_WRAP)
            }
            prefs.edit().putString("gemini", stored).apply()
        }

    private companion object { const val ALIAS = "gemini-key"; const val MODE = "AES/GCM/NoPadding" }
}
