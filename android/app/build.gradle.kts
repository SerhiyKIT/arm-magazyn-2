plugins {
    id("com.android.application")
    kotlin("plugin.compose")
    id("io.github.takahirom.roborazzi")
}

android {
    namespace = "ua.mijmagazyn.app"
    compileSdk { version = release(37) { minorApiLevel = 1 } }
    defaultConfig {
        applicationId = "ua.mijmagazyn.nakladni"
        minSdk = 28 // Android 9
        targetSdk = 36
        versionCode = 1
        versionName = "0.1"
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    // Постійний ключ підпису, щоб нова версія ставилася поверх старої. Файл і пароль у git не лежать.
    val signing = System.getenv("NAKLADNI_KEYSTORE")
    if (signing != null) signingConfigs.create("release") {
        storeFile = file(signing)
        storePassword = System.getenv("NAKLADNI_KEYSTORE_PASSWORD")
        keyAlias = "nakladni"
        keyPassword = storePassword
    }
    buildTypes.getByName("release") { signingConfig = signingConfigs.findByName("release") }
    buildFeatures { compose = true }
    testOptions { unitTests.isIncludeAndroidResources = true }
}

dependencies {
    implementation(project(":core"))
    implementation(platform("androidx.compose:compose-bom:2026.12.00"))
    implementation("androidx.compose.material3:material3")
    implementation("androidx.activity:activity-compose:1.13.1")
    implementation("androidx.core:core-ktx:1.20.0")
    implementation("androidx.lifecycle:lifecycle-viewmodel-savedstate:2.11.1")
    implementation("com.google.android.gms:play-services-code-scanner:16.1.0")

    testImplementation(kotlin("test-junit"))
    testImplementation("org.robolectric:robolectric:4.18.1")
    testImplementation("androidx.test.ext:junit:1.3.0")
    testImplementation("androidx.compose.ui:ui-test-junit4")
    debugImplementation("androidx.compose.ui:ui-test-manifest")
    testImplementation("io.github.takahirom.roborazzi:roborazzi:1.84.0")
    testImplementation("io.github.takahirom.roborazzi:roborazzi-compose:1.84.0")
}
