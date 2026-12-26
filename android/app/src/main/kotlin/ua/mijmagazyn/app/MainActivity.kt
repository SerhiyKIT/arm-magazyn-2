package ua.mijmagazyn.app

import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.compose.material3.*
import androidx.compose.runtime.Composable
import androidx.compose.ui.platform.LocalContext
import androidx.core.content.FileProvider
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning
import java.io.File

class MainActivity : ComponentActivity() {
    private val vm: MainViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent { AppTheme { App(vm) } }
    }
}

@Composable
private fun App(vm: MainViewModel) {
    val context = LocalContext.current
    fun uriOf(file: File): Uri = FileProvider.getUriForFile(context, "${context.packageName}.files", file)
    fun photoFile() = File(context.cacheDir, "photo").apply { mkdirs() }.let { File(it, "invoice.jpg") }

    val camera = rememberLauncherForActivityResult(ActivityResultContracts.TakePicture()) { taken ->
        if (taken) vm.readPhoto(uriOf(photoFile()))
    }
    val gallery = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { it?.let(vm::readPhoto) }
    val document = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { it?.let(vm::importCatalog) }

    fun needKey(action: () -> Unit) {
        if (vm.hasKey) action() else { vm.message = "Спершу додайте ключ Gemini, він потрібен для читання фото."; vm.showSettings(true) }
    }
    val photo = PhotoActions(
        camera = { needKey { try { camera.launch(uriOf(photoFile())) } catch (e: ActivityNotFoundException) { vm.message = "На телефоні немає камери." } } },
        gallery = { needKey { gallery.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)) } },
    )
    fun scan(onCode: (String) -> Unit) {
        GmsBarcodeScanning.getClient(context).startScan()
            .addOnSuccessListener { code -> code.rawValue?.let(onCode) }
            .addOnFailureListener { vm.message = "Сканер штрихкодів зараз недоступний. Введіть код вручну." }
    }
    fun share() {
        val files = vm.exportFiles() ?: return
        val uris = ArrayList(files.map(::uriOf))
        val send = Intent(Intent.ACTION_SEND_MULTIPLE).apply {
            type = "*/*"
            putParcelableArrayListExtra(Intent.EXTRA_STREAM, uris)
            clipData = ClipData.newRawUri("", uris[0]).apply { uris.drop(1).forEach { addItem(ClipData.Item(it)) } }
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        context.startActivity(Intent.createChooser(send, "Передати накладну"))
    }

    val invoice = vm.current
    val line = invoice?.lines?.find { it.id == vm.openLine }
    when {
        !vm.loaded -> LoadingScreen()
        vm.settings -> {
            BackHandler { vm.showSettings(false) }
            SettingsScreen(vm.hasKey, vm.catalogSize, vm.catalogDate, vm::saveKey, vm::removeKey,
                onCatalog = { document.launch(arrayOf("*/*")) }, onBack = { vm.showSettings(false) })
        }
        line != null -> {
            BackHandler { vm.showLine(null) }
            LineScreen(line, vm.matcher, vm.catalogSize > 0, onSave = { vm.updateLine(it); vm.showLine(null) },
                onDelete = { vm.deleteLine(line.id) }, onScan = ::scan, onBack = { vm.showLine(null) })
        }
        invoice != null -> {
            BackHandler { vm.open(null) }
            InvoiceScreen(invoice, vm.duplicateOf(invoice), photo, onChange = { changed -> vm.update { changed } }, onLine = vm::updateLine,
                onOpenLine = vm::showLine, onNewLine = vm::newLine, onConfirmAll = vm::confirmAll,
                onDelete = { vm.deleteInvoice(invoice.id) }, onShare = ::share, onBack = { vm.open(null) })
        }
        else -> HomeScreen(vm.invoices, vm.hasKey, vm.catalogSize, photo, onManual = vm::newInvoice, onOpen = vm::open, onSettings = { vm.showSettings(true) })
    }

    vm.busy?.let { BusyDialog(it) }
    vm.message?.let { text ->
        AlertDialog(onDismissRequest = { vm.message = null }, text = { Text(text) },
            confirmButton = { TextButton({ vm.message = null }) { Text("Добре") } })
    }
}
