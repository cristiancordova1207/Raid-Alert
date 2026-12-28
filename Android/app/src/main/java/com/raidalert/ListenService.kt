package com.raidalert

import android.app.*
import android.content.*
import android.media.*
import android.os.*
import android.provider.Settings
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

val Context.prefs: SharedPreferences get() = getSharedPreferences("raid", Context.MODE_PRIVATE)
val TOPIC = Regex("ra-[0-9a-f]{32}")

/** Mantiene abierta la conexión con ntfy.sh, muestra las notificaciones y hace sonar la alarma. */
class ListenService : Service() {
    companion object {
        const val STOP = "com.raidalert.STOP"
        const val BEAT_LIMIT = 25 * 60_000L // el PC late cada 10 min
        @Volatile var connected = false
        @Volatile var ringing = false
        var kind = "raid" // lo que está sonando: raid, clan o test
        fun start(c: Context) {
            if (c.prefs.getString("topic", null) != null) c.startForegroundService(Intent(c, ListenService::class.java))
        }
        fun stopAlarm(c: Context) { c.startForegroundService(Intent(c, ListenService::class.java).setAction(STOP)) }
    }

    private val main = Handler(Looper.getMainLooper())
    private lateinit var nm: NotificationManager
    private lateinit var wake: PowerManager.WakeLock
    private var player: MediaPlayer? = null
    private var oldVolume = -1
    @Volatile private var http: HttpURLConnection? = null
    @Volatile private var alive = true
    private var topic = ""
    private val autoStop = Runnable { stopSound() }

    override fun onBind(i: Intent?) = null

    override fun onCreate() {
        super.onCreate()
        nm = getSystemService(NotificationManager::class.java)
        // El sonido lo pone MediaPlayer por el canal de alarma; las notificaciones van mudas para no pisarlo.
        fun channel(id: String, name: String, level: Int) = nm.createNotificationChannel(NotificationChannel(id, name, level).apply {
            setSound(null, null); lockscreenVisibility = Notification.VISIBILITY_PUBLIC
        })
        channel("listen", "Escuchando", NotificationManager.IMPORTANCE_LOW)
        channel("raid", "Raideos", NotificationManager.IMPORTANCE_HIGH)
        channel("info", "Estado del PC", NotificationManager.IMPORTANCE_HIGH)
        wake = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "raidalert:listen").apply { setReferenceCounted(false) }
        foreground()
        thread(name = "ntfy") { loop() }
    }

    override fun onStartCommand(i: Intent?, flags: Int, id: Int): Int {
        foreground()
        if (i?.action == STOP) stopSound()
        val t = prefs.getString("topic", "") ?: ""
        if (t != topic) { topic = t; thread { http?.disconnect() } } // móvil emparejado con otro PC: reconecta
        return START_STICKY
    }

    override fun onDestroy() { alive = false; thread { http?.disconnect() }; stopSound(); wake.release(); super.onDestroy() }

    private val armed get() = prefs.getBoolean("armed", false)

    private fun foreground() {
        val text = when {
            !connected -> "Sin conexión, reintentando…"
            armed -> "Tu PC está vigilando la base"
            else -> "Conectado. El PC no está vigilando"
        }
        val n = Notification.Builder(this, "listen").setSmallIcon(R.drawable.ic_raid).setContentTitle("Raid Alert").setContentText(text)
            .setOngoing(true).setContentIntent(open(MainActivity::class.java)).build()
        startForeground(1, n)
    }

    private fun open(c: Class<*>) = PendingIntent.getActivity(this, 0, Intent(this, c).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE)

    private fun loop() {
        while (alive) {
            val t = prefs.getString("topic", "") ?: ""
            if (!TOPIC.matches(t)) { SystemClock.sleep(1000); continue }
            if (armed) wake.acquire(30 * 60_000L)
            try {
                val since = prefs.getString("last", null) ?: (System.currentTimeMillis() / 1000).toString()
                val c = URL("https://ntfy.sh/$t/json?since=$since").openConnection() as HttpURLConnection
                http = c
                c.connectTimeout = 15_000
                c.readTimeout = 90_000 // ntfy manda un keepalive cada 45 s
                c.inputStream.bufferedReader().forEachLine { line ->
                    if (t != prefs.getString("topic", "")) throw InterruptedException()
                    val m = JSONObject(line)
                    if (!connected) { connected = true; main.post { foreground() } }
                    if (m.optString("event") == "message") {
                        prefs.edit().putString("last", m.getString("id")).apply()
                        handle(t, m.getString("id"), m.optString("message"), m.optLong("time") * 1000)
                    }
                    checkBeat()
                }
            } catch (_: Exception) {
            } finally { http?.disconnect() }
            if (connected) { connected = false; main.post { foreground() } }
            checkBeat()
            SystemClock.sleep(4000)
        }
    }

    /** El PC dejó de latir (apagado, colgado, sin internet): avisa una vez. */
    private fun checkBeat() {
        if (armed) wake.acquire(30 * 60_000L)
        if (armed && System.currentTimeMillis() - prefs.getLong("beat", 0) > BEAT_LIMIT) {
            arm(false)
            warn("Tu PC ha dejado de responder", "Puede estar apagado o sin internet. Tu base NO está vigilada.")
        }
    }

    private fun arm(on: Boolean) {
        prefs.edit().putBoolean("armed", on).putLong("beat", System.currentTimeMillis()).apply()
        if (!on && wake.isHeld && !ringing) wake.release()
        main.post { foreground() }
    }

    private fun handle(t: String, id: String, code: String, time: Long) {
        val fresh = System.currentTimeMillis() - time < 10 * 60_000
        when (code) {
            "on" -> { arm(true); notify(3, "info", "Vigilancia activada", "Tu PC está mirando la base.") }
            "off" -> { arm(false); notify(3, "info", "Vigilancia apagada", "Tu base ya no está vigilada.") }
            "hb" -> if (fresh) arm(true)
            "back" -> { arm(true); notify(3, "info", "Todo en orden", "El PC vuelve a ver Rob Run.") }
            "lost" -> { ack(t, id); if (fresh) warn("El PC no ve Rob Run", "El juego se ha cerrado o está minimizado. Tu base NO está vigilada.") }
            "raid", "clan", "test" -> {
                ack(t, id)
                if (fresh) main.post { ring(code) }
                else notify(2, "raid", if (code == "clan") "Atacaron una base del clan sin conexión" else "Te atacaron mientras no había conexión", android.text.format.DateFormat.getTimeFormat(this).format(time))
            }
        }
    }

    private fun ack(t: String, id: String) = thread {
        repeat(3) {
            try {
                val c = URL("https://ntfy.sh/$t").openConnection() as HttpURLConnection
                c.requestMethod = "POST"; c.doOutput = true; c.connectTimeout = 10_000; c.readTimeout = 10_000
                c.outputStream.use { o -> o.write("ack:$id".toByteArray()) }
                val ok = c.responseCode == 200
                c.disconnect()
                if (ok) return@thread
            } catch (_: Exception) { }
            SystemClock.sleep(2000)
        }
    }

    private fun notify(id: Int, ch: String, title: String, text: String) = nm.notify(id, Notification.Builder(this, ch)
        .setSmallIcon(R.drawable.ic_raid).setContentTitle(title).setContentText(text).setStyle(Notification.BigTextStyle().bigText(text))
        .setAutoCancel(true).setContentIntent(open(MainActivity::class.java)).build())

    private fun warn(title: String, text: String) {
        notify(3, "info", title, text)
        main.post { if (!ringing) play(R.raw.aviso, 12_000L) }
    }

    private fun ring(code: String) {
        if (ringing && !(code == "raid" && kind != "raid")) return // tu base manda sobre la del clan
        kind = code
        ringing = true
        val stop = PendingIntent.getForegroundService(this, 1, Intent(this, ListenService::class.java).setAction(STOP), PendingIntent.FLAG_IMMUTABLE)
        val full = PendingIntent.getActivity(this, 2, Intent(this, AlarmActivity::class.java).putExtra("kind", code)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val n = Notification.Builder(this, "raid").setSmallIcon(R.drawable.ic_raid).setColor(0xFFE4202C.toInt())
            .setContentTitle(when (code) { "test" -> "Prueba de alarma"; "clan" -> "⚠️ ¡Una base del clan está en peligro!"; else -> "🚨 ¡TU BASE ESTÁ BAJO ATAQUE!" })
            .setContentText(when (code) { "test" -> "Así sonará cuando te raideen."; "clan" -> "Están raideando a alguien de tu clan en Rob Run."; else -> "Te están raideando en Rob Run." })
            .setCategory(Notification.CATEGORY_ALARM).setVisibility(Notification.VISIBILITY_PUBLIC).setOngoing(true)
            .setContentIntent(full).setFullScreenIntent(full, true)
            .addAction(Notification.Action.Builder(null, "APAGAR ALARMA", stop).build()).build()
        nm.notify(2, n)
        // Con la pantalla encendida Android solo enseña un aviso arriba; con este permiso la ventana salta sobre cualquier app.
        if (Settings.canDrawOverlays(this)) startActivity(Intent(this, AlarmActivity::class.java).putExtra("kind", code).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        vibrator().vibrate(VibrationEffect.createWaveform(longArrayOf(0, 700, 300), 0),
            AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_ALARM).build())
        play(if (code == "clan") R.raw.clan else R.raw.sirena, if (code == "test") 8_000L else prefs.getInt("minutes", 5) * 60_000L)
    }

    private fun play(sound: Int, millis: Long) {
        val am = getSystemService(AudioManager::class.java)
        if (oldVolume < 0) oldVolume = am.getStreamVolume(AudioManager.STREAM_ALARM)
        try { am.setStreamVolume(AudioManager.STREAM_ALARM, am.getStreamMaxVolume(AudioManager.STREAM_ALARM), 0) } catch (_: SecurityException) { }
        wake.acquire(millis + 60_000)
        player?.release()
        player = MediaPlayer.create(this, sound, AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_ALARM)
            .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build(), am.generateAudioSessionId())?.apply { isLooping = true; start() }
        main.removeCallbacks(autoStop)
        main.postDelayed(autoStop, millis)
    }

    private fun stopSound() {
        main.removeCallbacks(autoStop)
        player?.release(); player = null
        vibrator().cancel()
        if (oldVolume >= 0) try { getSystemService(AudioManager::class.java).setStreamVolume(AudioManager.STREAM_ALARM, oldVolume, 0) } catch (_: SecurityException) { }
        oldVolume = -1
        if (ringing) {
            ringing = false
            nm.cancel(2)
            if (kind != "test") notify(2, "raid", if (kind == "clan") "Han atacado una base del clan" else "Te han atacado la base", "La alarma sonó a las " + android.text.format.DateFormat.getTimeFormat(this).format(System.currentTimeMillis()))
        }
        AlarmActivity.current?.finishAndRemoveTask()
    }

    @Suppress("DEPRECATION")
    private fun vibrator() = getSystemService(Context.VIBRATOR_SERVICE) as Vibrator
}

class BootReceiver : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) = ListenService.start(c)
}
