plugins {
    id("com.android.application") version "8.10.1"
    id("org.jetbrains.kotlin.android") version "2.1.21"
}
dependencyLocking { lockAllConfigurations() }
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
    }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    kotlinOptions { jvmTarget = "17" }
    sourceSets.getByName("test").java.srcDir("test")
    buildTypes { release { isMinifyEnabled = false } }
}
dependencies {
    implementation("androidx.health.connect:connect-client:1.1.0")
    implementation("androidx.activity:activity-ktx:1.10.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    testImplementation("junit:junit:4.13.2")
}
