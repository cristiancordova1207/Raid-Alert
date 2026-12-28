using System.Runtime.InteropServices;

namespace RaidAlert;

/// <summary>Bucle de vigilancia: mira el juego cada segundo y avisa.</summary>
sealed class Watcher(Phone phone, Func<(GameState State, Bitmap? Frame)>? grab = null)
{
    readonly Func<(GameState State, Bitmap? Frame)> grab = grab ?? GameCapture.Grab;
    CancellationTokenSource? stop;
    public bool Running => stop != null;
    public event Action<string, bool>? Status; // texto, ¿va bien?
    public event Action<string>? Log;

    public void Start()
    {
        if (stop != null) return;
        stop = new();
        var token = stop.Token;
        Task.Run(() => Loop(token));
    }

    public async Task Stop()
    {
        if (stop == null) return;
        stop.Cancel();
        stop = null;
        await phone.Send("off");
    }

    async Task Loop(CancellationToken token)
    {
        var lastSeen = DateTime.UtcNow;      // última vez que se vio el juego
        var lastBanner = new Dictionary<Raid, DateTime>(); // última vez que se vio cada cartel
        var lastBeat = DateTime.UtcNow;
        var lost = false;
        var chat = new List<(string Name, DateTime Seen)>(); // raideos del chat ya contados
        DateTime? chatRead = null;
        Log?.Invoke(await phone.Send("on") != null ? "Vigilancia activada" : "Sin internet: el móvil aún no sabe que vigilo");
        while (!token.IsCancellationRequested)
        {
            // Sin suspensión ni pantalla apagada mientras vigila (con el equipo dormido no hay nada que ver).
            SetThreadExecutionState(0x80000000 | 1 | 2);
            var now = DateTime.UtcNow;
            try
            {
                var (state, frame) = grab();
                using (frame)
                {
                    if (state == GameState.Ok)
                    {
                        lastSeen = now;
                        if (lost) { lost = false; Log?.Invoke("Vuelvo a ver el juego"); _ = phone.Send("back"); }
                        var (kind, text) = await Detector.Check(frame!);
                        if (kind != Raid.None)
                        {
                            // El mismo cartel dura varios segundos: solo avisa si llevaba 30 s sin verse.
                            if (now - lastBanner.GetValueOrDefault(kind) > TimeSpan.FromSeconds(30)) _ = Alert(kind, text);
                            lastBanner[kind] = now;
                        }
                        // El chat del clan avisa aunque no salga cartel.
                        if (chatRead == null || now - chatRead >= TimeSpan.FromSeconds(3))
                        {
                            foreach (var (who, place) in await Detector.ReadChat(frame!))
                            {
                                var i = chat.FindIndex(c => Detector.Same(c.Name, who));
                                // Los mensajes que ya estaban al empezar no cuentan, y uno ya contado no se repite mientras siga en pantalla.
                                var isNew = chatRead != null && (i < 0 || now - chat[i].Seen > TimeSpan.FromMinutes(10));
                                if (i >= 0) chat[i] = (chat[i].Name, now); else chat.Add((who, now));
                                if (!isNew || lastBanner.Values.Any(t => now - t <= TimeSpan.FromSeconds(30))) continue; // el cartel ya avisó
                                lastBanner[Raid.Clan] = now;
                                _ = Alert(Raid.Clan, "", who, place);
                            }
                            chatRead = now;
                        }
                        Status?.Invoke("Vigilando tu base", true);
                    }
                    else
                    {
                        Status?.Invoke(state switch
                        {
                            GameState.NotRunning => "Rob Run no está abierto",
                            GameState.Minimized => "Rob Run está minimizado: no puedo verlo",
                            _ => "No consigo ver la imagen del juego",
                        }, false);
                        if (!lost && now - lastSeen > TimeSpan.FromSeconds(45))
                        {
                            lost = true;
                            Log?.Invoke("No veo el juego: aviso al móvil");
                            _ = phone.SendConfirmed("lost", 3);
                        }
                    }
                }
            }
            catch (Exception e) { Status?.Invoke("Error al mirar el juego: " + e.Message, false); }
            // ponytail: latido cada 10 min; ntfy gratis admite 250 mensajes al día
            if (now - lastBeat > TimeSpan.FromMinutes(10)) { lastBeat = now; _ = phone.Send("hb"); }
            try { await Task.Delay(1000, token); } catch (OperationCanceledException) { }
        }
        Status?.Invoke("Vigilancia apagada", false);
    }

    async Task Alert(Raid kind, string text, string name = "", string place = "")
    {
        var mine = kind == Raid.Mine;
        if (!mine && name == "") name = Detector.ClanName(text);
        Log?.Invoke(mine ? "¡RAIDEO! Avisando al móvil…" : $"¡Raidean la base de {(name == "" ? "un aliado" : name)}! Avisando al móvil…");
        var discord = Post(kind, name, place);
        Log?.Invoke(await phone.SendConfirmed(mine ? "raid" : "clan", 6) ? "El móvil está sonando ✓" : "⚠ El móvil no ha confirmado el aviso");
        if (await discord) Log?.Invoke("Aviso publicado en Discord ✓");
    }

    async Task<bool> Post(Raid kind, string name, string place)
    {
        // El mensaje del chat puede salir un poco después que el cartel. El móvil no espera por esto.
        for (int i = 0; i < 3 && kind == Raid.Clan && name != "" && place == ""; i++)
        {
            if (i > 0) await Task.Delay(1000);
            try
            {
                var (_, frame) = grab();
                using (frame) if (frame != null) place = (await Detector.ReadChat(frame)).LastOrDefault(r => Detector.Same(r.Name, name)).Place ?? "";
            }
            catch { }
        }
        return await phone.Discord(kind, name, place);
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
}
