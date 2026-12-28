plugins {
    id("com.android.application")
}

android {
    namespace = "com.raidalert"
    compileSdk { version = release(37) { minorApiLevel = 2 } }
    defaultConfig {
        applicationId = "com.raidalert"
        minSdk = 26
        targetSdk = 36
        versionCode = (findProperty("appCode") as String?)?.toInt() ?: 1
        versionName = (findProperty("appVersion") as String?) ?: "dev"
    }
    buildTypes {
        release {
            isMinifyEnabled = false // R8 rompe el escáner de ML Kit
            // ponytail: firmada con la clave debug local; clave propia si algún día va a Play Store
            signingConfig = signingConfigs.getByName("debug")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    implementation("com.google.android.gms:play-services-code-scanner:16.1.0")
}
