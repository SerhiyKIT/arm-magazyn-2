package ua.mijmagazyn.app

import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.unit.dp
import ua.mijmagazyn.core.*

private val Gap = Arrangement.spacedBy(12.dp)

@Composable
fun HomeScreen(
    invoices: List<Invoice>, hasKey: Boolean, catalogSize: Int, photo: PhotoActions,
    onManual: () -> Unit, onOpen: (String) -> Unit, onSettings: () -> Unit,
) = Page("Накладні", null, action = { TextButton(onSettings) { Text("Налаштування") } }) { pad ->
    LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(16.dp), verticalArrangement = Gap) {
        if (!hasKey) item { Notice("Щоб додаток читав фото, потрібен ключ Gemini. Він безкоштовний.", "Додати ключ", onSettings) }
        if (catalogSize == 0) item { Notice("Завантажте список товарів ARM, щоб додаток сам підбирав товар.", "Завантажити", onSettings) }
        item { Button(photo.camera, Modifier.fillMaxWidth().height(72.dp)) { Text("Сфотографувати накладну", style = MaterialTheme.typography.titleMedium) } }
        item {
            Row(horizontalArrangement = Gap) {
                OutlinedButton(photo.gallery, Modifier.weight(1f).height(52.dp)) { Text("Вибрати фото") }
                OutlinedButton(onManual, Modifier.weight(1f).height(52.dp)) { Text("Внести вручну") }
            }
        }
        if (invoices.isNotEmpty()) item { Text("Збережені накладні", Modifier.padding(top = 12.dp), style = MaterialTheme.typography.titleMedium) }
        items(invoices, { it.id }) { inv ->
            Card(Modifier.fillMaxWidth().clickable { onOpen(inv.id) }) {
                Column(Modifier.padding(16.dp)) {
                    Text(inv.supplier.ifBlank { "Без постачальника" }, fontWeight = FontWeight.SemiBold)
                    Text(listOf(if (inv.number.isBlank()) "" else "№ ${inv.number}", showDate(inv.date), rowsWord(inv.lines.size), money(inv.total ?: Checks.linesTotal(inv)) + " грн")
                        .filter { it.isNotBlank() }.joinToString(" · "), style = MaterialTheme.typography.bodyMedium)
                    val left = inv.lines.count(Checks::blocking)
                    val (text, color) = when {
                        inv.exportedAt != null -> "Файл створено ${showTime(inv.exportedAt!!)}" to Good
                        left > 0 -> "Перевірити: ${rowsWord(left)}" to Warn
                        else -> "Готова до передачі" to Good
                    }
                    if (inv.lines.isNotEmpty()) Text(text, color = color, style = MaterialTheme.typography.bodyMedium)
                }
            }
        }
    }
}

@Composable
fun InvoiceScreen(
    invoice: Invoice, duplicate: Boolean, photo: PhotoActions, onChange: (Invoice) -> Unit, onLine: (InvoiceLine) -> Unit,
    onOpenLine: (String) -> Unit, onNewLine: () -> Unit, onConfirmAll: () -> Unit, onDelete: () -> Unit, onShare: () -> Unit, onBack: () -> Unit,
) {
    val left = invoice.lines.count(Checks::blocking)
    val suggested = invoice.lines.count { it.included && !it.confirmed && it.arm != null }
    val difference = Checks.totalDifference(invoice)?.takeIf { it.signum() != 0 }
    var ask by remember { mutableStateOf<String?>(null) }

    Page("Накладна", onBack, action = { TextButton({ ask = "delete" }) { Text("Видалити") } }, bottom = {
        BottomAction(
            when {
                invoice.lines.none { it.included } -> "Немає рядків для передачі"
                left > 0 -> "Ще перевірити: ${rowsWord(left)}"
                else -> "Передати на комп'ютер"
            },
            enabled = left == 0 && invoice.lines.any { it.included },
        ) { if (difference != null || duplicate) ask = "share" else onShare() }
    }) { pad ->
        LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(16.dp), verticalArrangement = Gap) {
            item { HeaderFields(invoice, onChange) }
            if (duplicate) item { Notice("Накладна з таким номером від цього постачальника вже є у списку.") }
            if (difference != null) item {
                Notice("Сума рядків ${money(Checks.linesTotal(invoice))} грн, а в накладній ${money(invoice.total!!)} грн. Різниця ${money(difference.abs())} грн. Перевірте, чи всі рядки на місці.")
            }
            if (suggested > 0) item {
                OutlinedButton({ ask = "confirm" }, Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("Підтвердити всі підібрані товари ($suggested)") }
            }
            items(invoice.lines, { it.id }) { LineCard(it, onLine) { onOpenLine(it.id) } }
            item {
                Row(horizontalArrangement = Gap) {
                    OutlinedButton(onNewLine, Modifier.weight(1f).height(52.dp)) { Text("Додати рядок") }
                    OutlinedButton(photo.camera, Modifier.weight(1f).height(52.dp)) { Text("Ще сторінка") }
                }
            }
        }
    }
    when (ask) {
        "delete" -> ConfirmDialog("Видалити накладну?", "Її буде видалено з телефону.", "Видалити", onDelete) { ask = null }
        "confirm" -> ConfirmDialog("Підтвердити всі?", "Перегляньте пари у списку. Додаток запам'ятає їх і наступного разу підставить сам.", "Підтвердити", onConfirmAll) { ask = null }
        "share" -> ConfirmDialog("Передати накладну?",
            if (duplicate) "Накладна з таким номером уже є у списку. Перевірте, щоб не внести її двічі." else "Сума рядків не збігається з підсумком накладної.",
            "Усе одно передати", onShare) { ask = null }
    }
}

@Composable
private fun HeaderFields(invoice: Invoice, onChange: (Invoice) -> Unit) = Card(Modifier.fillMaxWidth()) {
    // Текст полів тримаємо окремо, щоб можна було вводити неповну дату чи число.
    var date by rememberSaveable(invoice.id, invoice.date) { mutableStateOf(showDate(invoice.date)) }
    var total by rememberSaveable(invoice.id) { mutableStateOf(invoice.total?.let(::plain).orEmpty()) }
    // Підсумок міг змінитися не з клавіатури: його прочитано з наступної сторінки.
    LaunchedEffect(invoice.total) { invoice.total?.let { if (parseDecimal(total)?.compareTo(it) != 0) total = plain(it) } }
    Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Field("Постачальник", invoice.supplier) { onChange(invoice.copy(supplier = it)) }
        Field("Номер накладної", invoice.number) { onChange(invoice.copy(number = it)) }
        Row(horizontalArrangement = Gap) {
            Field("Дата", date, Modifier.weight(1f), error = date.isNotBlank() && parseDate(date) == null) { text ->
                date = text
                if (text.isBlank()) onChange(invoice.copy(date = "")) else parseDate(text)?.let { onChange(invoice.copy(date = it)) }
            }
            Field("Сума, грн", total, Modifier.weight(1f), number = true, error = total.isNotBlank() && parseDecimal(total) == null) { text ->
                total = text
                if (text.isBlank()) onChange(invoice.copy(total = null)) else parseDecimal(text)?.let { onChange(invoice.copy(total = it)) }
            }
        }
    }
}

@Composable
private fun LineCard(line: InvoiceLine, onLine: (InvoiceLine) -> Unit, onOpen: () -> Unit) {
    val problems = Checks.lineProblems(line)
    val attention = line.included && (problems.isNotEmpty() || Checks.blocking(line))
    Card(Modifier.fillMaxWidth().clickable(onClick = onOpen), border = if (attention) BorderStroke(1.dp, Warn) else null) {
        Row(Modifier.padding(start = 4.dp, end = 16.dp, top = 12.dp, bottom = 12.dp)) {
            Checkbox(line.included, { onLine(line.copy(included = it)) })
            Column(Modifier.weight(1f).alpha(if (line.included) 1f else 0.5f), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Text(line.name.ifBlank { "Новий рядок" }, fontWeight = FontWeight.SemiBold)
                Text("${line.quantity?.let(::plain) ?: "?"} ${line.unit} × ${line.cost?.let(::money) ?: "?"} = ${line.effectiveSum?.let(::money) ?: "?"} грн")
                problems.forEach { Text(it, color = Warn, style = MaterialTheme.typography.bodyMedium) }
                val arm = line.arm
                when {
                    arm != null && line.confirmed -> Text("✓ ARM: ${arm.name}", color = Good)
                    arm != null -> {
                        Text("Схоже, в ARM це: ${arm.name}", color = Warn)
                        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                            FilledTonalButton({ onLine(line.copy(confirmed = true)) }) { Text("Так, це він") }
                            TextButton(onOpen) { Text("Інший") }
                        }
                    }
                    line.confirmed -> Text("Новий товар, в ARM його немає", color = Good)
                    else -> TextButton(onOpen, contentPadding = PaddingValues(0.dp)) { Text("Вибрати товар ARM") }
                }
            }
        }
    }
}

@Composable
fun LineScreen(
    line: InvoiceLine, matcher: Matcher, hasCatalog: Boolean, onSave: (InvoiceLine) -> Unit, onDelete: () -> Unit,
    onScan: ((String) -> Unit) -> Unit, onBack: () -> Unit,
) {
    var name by rememberSaveable(line.id) { mutableStateOf(line.name) }
    var barcode by rememberSaveable(line.id) { mutableStateOf(line.barcode) }
    var unit by rememberSaveable(line.id) { mutableStateOf(line.unit) }
    var quantity by rememberSaveable(line.id) { mutableStateOf(line.quantity?.let(::plain).orEmpty()) }
    var cost by rememberSaveable(line.id) { mutableStateOf(line.cost?.let(::plain).orEmpty()) }
    var sum by rememberSaveable(line.id) { mutableStateOf(line.sum?.let(::plain).orEmpty()) }
    var armCode by rememberSaveable(line.id) { mutableStateOf(line.arm?.code) }
    var armName by rememberSaveable(line.id) { mutableStateOf(line.arm?.name.orEmpty()) }
    var confirmed by rememberSaveable(line.id) { mutableStateOf(line.confirmed) }
    var query by rememberSaveable(line.id) { mutableStateOf("") }

    val numbers = listOf(quantity, cost, sum)
    val valid = numbers.all { it.isBlank() || parseDecimal(it) != null }
    val edited = line.copy(
        name = name.trim(), barcode = barcode.trim(), supplierCode = supplierCodeOf(name), unit = unit.trim(),
        quantity = parseDecimal(quantity), cost = parseDecimal(cost), sum = parseDecimal(sum),
        arm = armCode?.let { ArmLink(it, armName) }, confirmed = confirmed,
    )
    val options = remember(query, name, cost, matcher) {
        if (query.isBlank()) matcher.suggest(name, parseDecimal(cost)).map { it.item } else matcher.search(query)
    }
    fun choose(item: ArmItem) { armCode = item.code; armName = item.name; confirmed = true }

    Page("Рядок накладної", onBack, action = { TextButton(onDelete) { Text("Видалити") } }, bottom = { BottomAction("Зберегти", valid) { onSave(edited) } }) { pad ->
        LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(16.dp), verticalArrangement = Gap) {
            item {
                Card(Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        Field("Назва в накладній", name) { name = it }
                        Row(horizontalArrangement = Gap) {
                            Field("Кількість", quantity, Modifier.weight(1f), true, quantity.isNotBlank() && parseDecimal(quantity) == null) { quantity = it }
                            Field("Одиниця", unit, Modifier.weight(1f)) { unit = it }
                        }
                        Row(horizontalArrangement = Gap) {
                            Field("Закупка, грн", cost, Modifier.weight(1f), true, cost.isNotBlank() && parseDecimal(cost) == null) { cost = it }
                            Field("Сума, грн", sum, Modifier.weight(1f), true, sum.isNotBlank() && parseDecimal(sum) == null) { sum = it }
                        }
                        Field("Штрихкод", barcode, number = true, trailing = {
                            TextButton({ onScan { code -> barcode = code; matcher.byCode(code)?.let(::choose) } }) { Text("Сканувати") }
                        }) { barcode = it }
                        Checks.lineProblems(edited).forEach { Text(it, color = Warn, style = MaterialTheme.typography.bodyMedium) }
                    }
                }
            }
            item {
                Text("Товар в ARM", style = MaterialTheme.typography.titleMedium)
                when {
                    armCode != null -> Text((if (confirmed) "✓ " else "Схоже, це: ") + armName, color = if (confirmed) Good else Warn)
                    confirmed -> Text("Новий товар, в ARM його немає", color = Good)
                    else -> Text("Ще не вибрано", color = Warn)
                }
            }
            if (hasCatalog) {
                item { Field("Пошук за назвою або кодом", query) { query = it } }
                items(options, { it.code }) { item ->
                    Card(Modifier.fillMaxWidth().clickable { choose(item) }) {
                        Row(Modifier.padding(end = 16.dp, top = 8.dp, bottom = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                            RadioButton(confirmed && armCode == item.code, { choose(item) })
                            Column {
                                Text(item.name)
                                Text("Код ${item.code} · закупка ${money(item.cost)} · продаж ${money(item.price)}", style = MaterialTheme.typography.bodySmall)
                            }
                        }
                    }
                }
                if (options.isEmpty()) item { Text("Нічого не знайдено.") }
            } else item { Notice("Список товарів ARM ще не завантажено. Це можна зробити в налаштуваннях.") }
            item { OutlinedButton({ armCode = null; armName = ""; confirmed = true }, Modifier.fillMaxWidth()) { Text("Цього товару немає в ARM") } }
        }
    }
}

@Composable
fun SettingsScreen(
    hasKey: Boolean, catalogSize: Int, catalogDate: Long?, onSaveKey: (String) -> Unit, onRemoveKey: () -> Unit, onCatalog: () -> Unit, onBack: () -> Unit,
) = Page("Налаштування", onBack) { pad ->
    var key by remember { mutableStateOf("") } // не зберігаємо в стані екрана: це секрет
    Column(Modifier.padding(pad).verticalScroll(rememberScrollState()).padding(16.dp), verticalArrangement = Gap) {
        Card(Modifier.fillMaxWidth()) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("Товари ARM", style = MaterialTheme.typography.titleMedium)
                Text(if (catalogSize == 0) "Список ще не завантажено." else "Товарів: $catalogSize. Завантажено ${catalogDate?.let(::showTime)}.")
                Text("В ARM відкрийте «Сервіс → Експорт» і збережіть номенклатуру у форматі XLS. Перешліть файл на телефон і виберіть його тут. Оновлюйте список, коли в ARM з'являються нові товари.", style = MaterialTheme.typography.bodyMedium)
                Button(onCatalog, Modifier.fillMaxWidth().height(48.dp)) { Text("Вибрати файл XLS") }
            }
        }
        Card(Modifier.fillMaxWidth()) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Text("Читання фото", style = MaterialTheme.typography.titleMedium)
                Text(if (hasKey) "Ключ Gemini збережено." else "Ключа Gemini ще немає.", color = if (hasKey) Good else Warn)
                Text("Безкоштовний ключ можна створити на aistudio.google.com («Get API key»). Фото накладної надсилається в Google для читання. На безкоштовному тарифі Google може використовувати його для покращення своїх сервісів.", style = MaterialTheme.typography.bodyMedium)
                OutlinedTextField(key, { key = it }, Modifier.fillMaxWidth(), label = { Text(if (hasKey) "Новий ключ" else "Ключ Gemini") }, singleLine = true, visualTransformation = PasswordVisualTransformation())
                Button({ onSaveKey(key); key = "" }, Modifier.fillMaxWidth().height(48.dp), key.isNotBlank()) { Text("Перевірити і зберегти") }
                if (hasKey) TextButton(onRemoveKey) { Text("Видалити ключ з телефону") }
            }
        }
        Text("Додаток не змінює нічого в ARM сам і не передає цін продажу.", style = MaterialTheme.typography.bodyMedium)
    }
}
