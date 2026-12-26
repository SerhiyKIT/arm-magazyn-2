package ua.mijmagazyn.app

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import java.text.SimpleDateFormat
import java.time.LocalDate
import java.time.format.DateTimeFormatter
import java.util.Date
import java.util.Locale

class PhotoActions(val camera: () -> Unit, val gallery: () -> Unit)

val Warn = Color(0xFF8A4200)
val WarnBack = Color(0xFFFFF1E0)
val Good = Color(0xFF0B6A0B)

@Composable
fun AppTheme(content: @Composable () -> Unit) = MaterialTheme(
    lightColorScheme(
        primary = Color(0xFF0F6CBD), onPrimary = Color.White, primaryContainer = Color(0xFFE3EDF9), onPrimaryContainer = Color(0xFF0B4F8A),
        secondaryContainer = Color(0xFFE3EDF9), onSecondaryContainer = Color(0xFF0B4F8A),
        background = Color(0xFFF5F5F5), surface = Color(0xFFF5F5F5), surfaceContainerHighest = Color.White, surfaceContainerLow = Color.White,
        surfaceContainer = Color.White, surfaceContainerHigh = Color.White,
        onBackground = Color(0xFF1B1B1B), onSurface = Color(0xFF1B1B1B), onSurfaceVariant = Color(0xFF555555), outline = Color(0xFF8A8A8A),
    ),
    content = content,
)

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun Page(title: String, onBack: (() -> Unit)?, action: @Composable RowScope.() -> Unit = {}, bottom: @Composable () -> Unit = {}, content: @Composable (PaddingValues) -> Unit) =
    Scaffold(
        modifier = Modifier.imePadding(),
        topBar = {
            TopAppBar(title = { Text(title, maxLines = 1) }, actions = action,
                navigationIcon = { if (onBack != null) TextButton(onBack) { Text("‹ Назад") } })
        },
        bottomBar = bottom, content = content,
    )

/** Нижня панель з однією головною дією. */
@Composable
fun BottomAction(text: String, enabled: Boolean = true, onClick: () -> Unit) = Surface(color = Color.White, shadowElevation = 8.dp) {
    Button(onClick, Modifier.fillMaxWidth().navigationBarsPadding().padding(16.dp).heightIn(min = 52.dp), enabled) { Text(text) }
}

@Composable
fun Notice(text: String, action: String? = null, onClick: () -> Unit = {}) =
    Surface(color = WarnBack, contentColor = Warn, shape = RoundedCornerShape(12.dp), modifier = Modifier.fillMaxWidth()) {
        Column(Modifier.padding(horizontal = 16.dp, vertical = 12.dp)) {
            Text(text, style = MaterialTheme.typography.bodyMedium)
            if (action != null) TextButton(onClick, contentPadding = PaddingValues(0.dp)) { Text(action) }
        }
    }

@Composable
fun Field(label: String, value: String, modifier: Modifier = Modifier, number: Boolean = false, error: Boolean = false, trailing: @Composable (() -> Unit)? = null, onChange: (String) -> Unit) =
    OutlinedTextField(value, onChange, modifier.fillMaxWidth(), label = { Text(label) }, isError = error, singleLine = number, trailingIcon = trailing,
        keyboardOptions = if (number) KeyboardOptions(keyboardType = KeyboardType.Decimal) else KeyboardOptions.Default)

@Composable
fun ConfirmDialog(title: String, text: String, confirm: String, onConfirm: () -> Unit, onDismiss: () -> Unit) = AlertDialog(
    onDismissRequest = onDismiss, title = { Text(title) }, text = { Text(text) },
    confirmButton = { TextButton({ onDismiss(); onConfirm() }) { Text(confirm) } },
    dismissButton = { TextButton(onDismiss) { Text("Скасувати") } },
)

@Composable
fun BusyDialog(text: String) = AlertDialog(onDismissRequest = {}, confirmButton = {}, text = {
    Row(verticalAlignment = Alignment.CenterVertically) {
        CircularProgressIndicator(Modifier.size(32.dp)); Spacer(Modifier.width(16.dp)); Text(text)
    }
})

@Composable
fun LoadingScreen() = Surface(Modifier.fillMaxSize()) { Box(contentAlignment = Alignment.Center) { CircularProgressIndicator() } }

private val dayFormat = DateTimeFormatter.ofPattern("dd.MM.yyyy")
fun showDate(iso: String): String = runCatching { LocalDate.parse(iso).format(dayFormat) }.getOrDefault("")
fun parseDate(text: String): String? = runCatching { LocalDate.parse(text.trim(), dayFormat).toString() }.getOrNull()
fun showTime(millis: Long): String = SimpleDateFormat("dd.MM.yyyy HH:mm", Locale.ROOT).format(Date(millis))
fun rowsWord(n: Int): String = when {
    n % 10 == 1 && n % 100 != 11 -> "$n рядок"
    n % 10 in 2..4 && n % 100 !in 12..14 -> "$n рядки"
    else -> "$n рядків"
}
