package ua.mijmagazyn.app

import android.content.Intent
import android.net.Uri
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.core.content.IntentCompat
import com.github.takahirom.roborazzi.captureRoboImage
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import ua.mijmagazyn.core.*
import java.math.BigDecimal

private fun d(s: String) = BigDecimal(s)

/** Вигаданий постачальник; товари такі, як у справжніх накладних. */
private val catalog = listOf(
    ArmItem("2716343006156", "хек ваговий", d("154.58"), d("195.75")),
    ArmItem("4823097902189", "Мойва 0,7", d("141.46"), d("177.48")),
    ArmItem("8733768779", "креветки в панцирі", d("389.80"), d("489.81")),
    ArmItem("4820171994368", "вареники з сиром", d("94.83"), d("128.76")),
)
private fun line(id: String, name: String, code: String, unit: String, q: String, c: String, s: String) =
    InvoiceLine(id, name, code, supplierCodeOf(name), unit, d(q), d(c), d(s))
private val invoice = Invoice(
    "i1", 1_798_285_000_000, "Приклад постачальника", "ПР000123", "2026-12-09", d("5225.36"),
    listOf(
        line("1", "7178 Хек тушка св/м 300-500 15кг IQF", "2001000205806", "кг", "15", "157.27", "2359.05"),
        line("2", "3038 Мойва з/г 6*0,7кг /Veladis/", "4823097902189", "шт", "6", "141.46", "848.76"),
        line("3", "7337 Креветка в панцирі з/г в/м 90-120 5кг", "2001000168712", "кг", "5", "403.51", "2017.55"),
    ).map { Linker.link("Приклад постачальника", it, Matcher(catalog), Memory()) },
)

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [36], qualifiers = "uk-w411dp-h891dp-420dpi")
class AppTest {
    @get:Rule val rule = createAndroidComposeRule<MainActivity>()
    private val app get() = rule.activity.application
    private fun shot(name: String) = rule.onRoot().captureRoboImage("build/shots/$name.png")
    private fun click(text: String) = rule.onNodeWithText(text).performScrollTo().performClick()

    @Test fun emptyHome() {
        rule.onNodeWithText("Сфотографувати накладну").assertIsDisplayed()
        shot("1-home-empty")
        click("Сфотографувати накладну") // без ключа веде в налаштування
        rule.onNodeWithText("Спершу додайте ключ Gemini, він потрібен для читання фото.").assertIsDisplayed()
        rule.onNodeWithText("Добре").performClick()
        rule.onNodeWithText("Ключ Gemini", useUnmergedTree = true).assertExists()
        shot("5-settings")
    }

    @Test fun manualInvoiceToShare() {
        rule.onNodeWithText("Внести вручну").performClick()
        rule.onNodeWithText("Номер накладної").performTextInput("77")
        rule.onNodeWithText("Дата").performTextInput("26.12.2026")
        click("Додати рядок")
        rule.onNodeWithText("Назва в накладній").performTextInput("Хек")
        rule.onNodeWithText("Кількість").performTextInput("2,5")
        rule.onNodeWithText("Закупка, грн").performTextInput("100")
        rule.onNode(hasScrollAction()).performScrollToNode(hasText("Цього товару немає в ARM"))
        rule.onNodeWithText("Цього товару немає в ARM").performClick()
        rule.onNodeWithText("Зберегти").performClick()
        rule.onNodeWithText("Новий товар, в ARM його немає").assertExists()
        rule.onNodeWithText("Передати на комп'ютер").assertIsEnabled().performClick()

        val chooser = shadowOf(rule.activity).nextStartedActivity
        val send = IntentCompat.getParcelableExtra(chooser, Intent.EXTRA_INTENT, Intent::class.java)!!
        val uris = IntentCompat.getParcelableArrayListExtra(send, Intent.EXTRA_STREAM, Uri::class.java)!!
        val json = app.contentResolver.openInputStream(uris[1])!!.use { it.readBytes().decodeToString() }
        assertTrue(json, "\"quantity\": 2.5" in json && "\"date\": \"2026-12-26\"" in json && "\"armCode\": null" in json)
        // Накладна збереглася у пам'яті телефону.
        assertEquals("77", Storage(app).loadInvoices().single().number)
    }
}

/** Екрани з даними: накладна з підібраними товарами, вибір товару, список. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [36], qualifiers = "uk-w411dp-h1100dp-420dpi")
class ScreensTest {
    @get:Rule val rule = createAndroidComposeRule<androidx.activity.ComponentActivity>()
    private val photo = PhotoActions({}, {})
    private fun shot(name: String) = rule.onRoot().captureRoboImage("build/shots/$name.png")

    @Test fun home() {
        val done = invoice.copy(id = "i2", number = "ПР000101", exportedAt = 1_798_200_000_000, lines = invoice.lines.map { it.copy(confirmed = true) })
        rule.setContent { AppTheme { HomeScreen(listOf(invoice, done), true, 8701, photo, {}, {}, {}) } }
        rule.onNodeWithText("Перевірити: 2 рядки").assertExists()
        shot("2-home")
    }

    @Test fun invoiceScreen() {
        val changed = mutableListOf<InvoiceLine>()
        rule.setContent { AppTheme { InvoiceScreen(invoice, false, photo, {}, { changed += it }, {}, {}, {}, {}, {}, {}) } }
        rule.onNodeWithText("✓ ARM: Мойва 0,7").assertExists() // знайдено за штрихкодом
        rule.onNodeWithText("Схоже, в ARM це: хек ваговий").assertExists()
        rule.onNodeWithText("Ще перевірити: 2 рядки").assertIsNotEnabled()
        shot("3-invoice")
        rule.onAllNodesWithText("Так, це він")[0].performScrollTo().performClick()
        assertTrue(changed.single().confirmed)
    }

    @Test fun lineScreen() {
        var saved: InvoiceLine? = null
        rule.setContent { AppTheme { LineScreen(invoice.lines[2], Matcher(catalog), true, { saved = it }, {}, {}, {}) } }
        shot("4-line")
        rule.onNode(hasScrollAction()).performScrollToNode(hasText("Пошук за назвою або кодом"))
        rule.onNodeWithText("Пошук за назвою або кодом").performTextInput("сиром")
        rule.onNode(hasScrollAction()).performScrollToNode(hasText("вареники з сиром"))
        rule.onNodeWithText("вареники з сиром").performClick()
        rule.onNodeWithText("Зберегти").performClick()
        assertEquals("4820171994368", saved!!.arm!!.code)
        assertTrue(saved!!.confirmed)
        assertEquals(0, d("403.51").compareTo(saved!!.cost)) // ціна закупівлі не змінилася
    }
}
