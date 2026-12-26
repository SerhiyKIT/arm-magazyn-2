# «Накладні»: Android-додаток

Продавець фотографує накладну постачальника, перевіряє рядки, підтверджує товари ARM і передає файл на комп'ютер.
Сам додаток в ARM нічого не записує. Цін продажу у файлах немає, щоб накладна їх не змінила.

- `core`: логіка без Android (читання експорту ARM, підбір товару, звірка сум, запит до Gemini, файли).
- `app`: екрани (Jetpack Compose), Android 9 і новіші.

## Збирання

Потрібні JDK 17+ і Android SDK (`ANDROID_HOME`).

    ./gradlew :core:test :app:testDebugUnitTest
    ./gradlew :app:assembleRelease

Для `assembleRelease` задайте `NAKLADNI_KEYSTORE` (файл ключа підпису) і `NAKLADNI_KEYSTORE_PASSWORD`.
Ключ у git не лежить. Без того самого ключа нову версію не можна поставити поверх старої.
Щоб перевірити справжній експорт ARM, передайте його шлях у змінній `ARM_EXPORT`.

## Файл `arm-invoice` версії 1

JSON з полями `format`, `version`, `supplier`, `number`, `date` (YYYY-MM-DD), `total`, `lines`. У рядку:
`armCode`, `armName`, `matchConfirmed`, `supplierName`, `supplierCode`, `barcode`, `unit`, `quantity`, `cost`, `sum`.
Коди є рядками, порожнє значення завжди `null`. `armCode: null` означає, що товару в ARM ще немає.
