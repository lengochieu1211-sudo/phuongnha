plugins {
    id("com.android.application") version "8.10.1"
    id("org.jetbrains.kotlin.android") version "2.1.21"
}
dependencyLocking { lockAllConfigurations() }
val huaweiEnabled = providers.gradleProperty("huaweiHealthKit").orNull == "true"
val auditParallel = providers.gradleProperty("auditParallel").orNull == "true"
require(!(auditParallel && huaweiEnabled)) { "Parallel Safe and Huawei registered builds must stay separate." }
val huaweiAppId = providers.environmentVariable("ANTAM_HUAWEI_APP_ID").orNull.orEmpty().trim()
val huaweiRegistered = huaweiEnabled && huaweiAppId.isNotEmpty()
val huaweiSpo2 = huaweiRegistered && providers.gradleProperty("huaweiSpo2Approved").orNull == "true"
if (huaweiRegistered) require(huaweiAppId.matches(Regex("[0-9]+"))) { "Huawei app ID must be numeric." }
android {
    namespace = "com.antam.seniorcare"
    compileSdk = 36
    defaultConfig {
        applicationId = "com.antam.seniorcare.safe.hcpublictest"
        // Legacy provider APK supports 9+, this TEST is not an upgrade target for Android <=8.
        minSdk = 28
        targetSdk = 34
        versionCode = 9
        versionName = "1.3.4-hc-public-test"
        manifestPlaceholders["antamAppLabel"] = "An Tâm PUBLIC TEST HC 9+"
        if (auditParallel) {
            applicationId = "com.antam.seniorcare.safe.hcpublictest.audit28"
            versionCode = 10
            versionName = "1.3.5-audit28-parallel-test"
            manifestPlaceholders["antamAppLabel"] = "An Tâm AUDIT TEST 28"
        }
    }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    kotlinOptions { jvmTarget = "17" }
    sourceSets.getByName("test").java.srcDir("test")
    if (huaweiEnabled) {
        buildFeatures { buildConfig = true }
        if (huaweiRegistered) {
            signingConfigs.create("huaweiRegistered") {
                fun requiredEnv(name: String): String = providers.environmentVariable(name).orNull
                    ?.takeIf { it.isNotBlank() } ?: error("Missing local Huawei signing configuration: " + name)
                storeFile = file(requiredEnv("ANTAM_HUAWEI_KEYSTORE"))
                storePassword = requiredEnv("ANTAM_HUAWEI_STORE_PASSWORD")
                keyAlias = requiredEnv("ANTAM_HUAWEI_KEY_ALIAS")
                keyPassword = requiredEnv("ANTAM_HUAWEI_KEY_PASSWORD")
            }
        }
    }
    buildTypes {
        release { isMinifyEnabled = false }
        if (huaweiEnabled) create("huaweiDebug") {
            initWith(getByName("debug"))
            applicationIdSuffix = ".huawei"
            versionNameSuffix = "-huawei-test"
            matchingFallbacks += listOf("debug")
            // Compile-only uses a debug key and cannot authorize. Registered build must use its own stable key.
            if (huaweiRegistered) signingConfig = signingConfigs.getByName("huaweiRegistered")
            manifestPlaceholders["huaweiAppId"] = huaweiAppId
            buildConfigField("boolean", "HUAWEI_CONFIGURED", huaweiRegistered.toString())
            buildConfigField("boolean", "HUAWEI_SPO2", huaweiSpo2.toString())
        }
    }
}
dependencies {
    if (huaweiEnabled) add("huaweiDebugImplementation", "com.huawei.hms:health:6.11.0.300")
    implementation("androidx.health.connect:connect-client:1.1.0")
    implementation("androidx.activity:activity-ktx:1.10.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    testImplementation("junit:junit:4.13.2")
}
