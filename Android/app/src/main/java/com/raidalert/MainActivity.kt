package com.raidalert

import android.Manifest
import android.app.Activity
import android.app.NotificationManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.*
import android.provider.Settings
import android.view.Gravity
import android.view.View
import android.widget.*
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning

const val BACK = 0xFF121016.toInt()
const val TEXT = 0xFFF6EFE9.toInt()
val LENGTHS = listOf(1, 2, 3, 5, 10, 15, 30)
const val SOFT = 0xFFA79FB0.toInt()

fun Context.dp(v: Int) = (v * resources.displayMetrics.density).toInt()

fun Context.label(s: String, size: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
    text = s; textSize = size; setTextColor(color); gravity = Gravity.CENTER
    if (bold) typeface = Typeface.create("sans-serif-medium", Typeface.BOLD)
}

fun Context.pill(s: String, primary: Boolean, click: () -> Unit) = Button(this).apply {
    text = s; isAllCaps = false; textSize = 17f; stateListAnimator = null
    setTextColor(if (primary) 0xFF22182C.toInt() else TEXT)
    background = GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT,
        if (primary) intArrayOf(0xFFB9A6F6.toInt(), 0xFFF6B8D1.toInt()) else intArrayOf(0xFF1E1A24.toInt(), 0xFF1E1A24.toInt())).apply {
        cornerRadius = dp(18).toFloat(); if (!primary) setStroke(dp(1), 0x66B9A6F6)
    }
    setOnClickListener { click() }
}

class MainActivity : Activity() {
    private lateinit var status: TextView
    private lateinit var detail: TextView
    private lateinit var fixes: LinearLayout
    private lateinit var length: Button
    private var shown = ""
    private val ui = Handler(Looper.getMainLooper())
    private val tick = object : Runnable { override fun run() { refresh(); ui.postDelayed(this, 1000) } }

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        status = label("", 22f, TEXT, true)
        detail = label("", 15f, SOFT)
        length = pill(lengthText(), false) {
            val m = prefs.getInt("minutes", 5)
            prefs.edit().putInt("minutes", LENGTHS[(LENGTHS.indexOf(m) + 1) % LENGTHS.size]).apply()
            length.text = lengthText()
        }
        fixes = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val col = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; gravity = Gravity.CENTER; setPadding(dp(28), dp(48), dp(28), dp(48))
            addView(ImageView(context).apply { setImageResource(R.mipmap.ic_launcher) }, LinearLayout.LayoutParams(dp(110), dp(110)))
            addView(status, box(24)); addView(detail, box(8))
            addView(fixes, box(20))
            addView(pill("Escanear código del PC", true) { scan() }, box(12, 60))
            addView(length, box(12, 54))
        }
        setContentView(ScrollView(this).apply { isFillViewport = true; setBackgroundColor(BACK); addView(col) })
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
    }

    private fun lengthText() = "⏱ La alarma dura ${prefs.getInt("minutes", 5)} min · tocar para cambiar"

    private fun box(top: Int, height: Int = 0) = LinearLayout.LayoutParams(-1, if (height == 0) -2 else dp(height)).apply { topMargin = dp(top) }

    override fun onResume() { super.onResume(); ListenService.start(this); shown = ""; ui.post(tick) }
    override fun onPause() { super.onPause(); ui.removeCallbacks(tick) }

    private fun refresh() {
        val paired = prefs.getString("topic", null) != null
        val armed = prefs.getBoolean("armed", false)
        status.text = when {
            !paired -> "Conecta tu PC"
            !ListenService.connected -> "Conectando…"
            armed -> "Tu base está vigilada"
            else -> "Listo. El PC no está vigilando"
        }
        status.setTextColor(if (paired && armed && ListenService.connected) 0xFF9EE6DF.toInt() else TEXT)
        detail.text = if (!paired) "En el PC abre Raid Alert, pulsa «Conectar móvil» y escanea el código."
            else "Si os atacan a ti o a tu clan, sonará a todo volumen, aunque el móvil esté en silencio."

        val todo = buildList {
            if (!getSystemService(NotificationManager::class.java).areNotificationsEnabled()) add("Permitir notificaciones" to
                Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, packageName))
            if (!getSystemService(PowerManager::class.java).isIgnoringBatteryOptimizations(packageName)) add("Permitir en segundo plano" to
                Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName")))
            if (!Settings.canDrawOverlays(this@MainActivity)) add("Mostrar «Apagar alarma» sobre otras apps" to
                Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:$packageName")))
            if (Build.VERSION.SDK_INT >= 34 && !getSystemService(NotificationManager::class.java).canUseFullScreenIntent()) add("Permitir alarma en pantalla completa" to
                Intent(Settings.ACTION_MANAGE_APP_USE_FULL_SCREEN_INTENT, Uri.parse("package:$packageName")))
        }
        val key = todo.joinToString { it.first } + "."
        if (key == shown) return
        shown = key
        fixes.removeAllViews()
        if (todo.isNotEmpty()) fixes.addView(label("⚠ Falta esto para que la alarma no falle:", 15f, 0xFFF7D48B.toInt()))
        todo.forEach { (name, intent) -> fixes.addView(pill(name, false) { startActivity(intent) }, box(10, 54)) }
    }

    private fun scan() {
        GmsBarcodeScanning.getClient(this, GmsBarcodeScannerOptions.Builder().setBarcodeFormats(Barcode.FORMAT_QR_CODE).build()).startScan()
            .addOnSuccessListener { code ->
                val t = code.rawValue.orEmpty().removePrefix("raidalert:")
                if (!TOPIC.matches(t)) { Toast.makeText(this, "Ese código no es de Raid Alert", Toast.LENGTH_LONG).show(); return@addOnSuccessListener }
                prefs.edit().remove("last").remove("armed").remove("beat").putString("topic", t).apply()
                ListenService.start(this)
                Toast.makeText(this, "PC conectado. Pulsa «Probar alarma» en el PC", Toast.LENGTH_LONG).show()
            }
            .addOnFailureListener { Toast.makeText(this, "No se pudo abrir el escáner: ${it.message}", Toast.LENGTH_LONG).show() }
    }
}

/** Pantalla roja sobre el bloqueo con el botón PARAR. */
class AlarmActivity : Activity() {
    companion object { var current: AlarmActivity? = null }

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        current = this
        window.addFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        draw()
    }

    override fun onNewIntent(i: Intent) { super.onNewIntent(i); intent = i; draw() }

    private fun draw() {
        val kind = intent.getStringExtra("kind")
        setContentView(LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; gravity = Gravity.CENTER; setPadding(dp(28), dp(28), dp(28), dp(28))
            setBackgroundColor(if (kind == "clan") 0xFFB35A00.toInt() else 0xFFC2101E.toInt())
            addView(label(when (kind) { "test" -> "Prueba de alarma"; "clan" -> "¡UNA BASE DEL CLAN ESTÁ EN PELIGRO!"; else -> "¡TU BASE ESTÁ BAJO ATAQUE!" }, 36f, Color.WHITE, true))
            addView(label(when (kind) { "test" -> "Así sonará cuando te raideen"; "clan" -> "Están raideando a alguien de tu clan"; else -> "Te están raideando en Rob Run" }, 18f, Color.WHITE), LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(16) })
            addView(pill("APAGAR ALARMA", true) { ListenService.stopAlarm(this@AlarmActivity) }.apply { textSize = 26f; typeface = Typeface.DEFAULT_BOLD },
                LinearLayout.LayoutParams(-1, dp(120)).apply { topMargin = dp(56) })
        })
    }

    override fun onDestroy() { if (current === this) current = null; super.onDestroy() }
}
