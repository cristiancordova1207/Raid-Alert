using System.Diagnostics;

namespace RaidAlert;

/// <summary>«Raid Alert.exe» --test informe.txt [capturas con cartel…]: comprueba el detector.</summary>
static class SelfTest
{
    /// <summary>--circuito informe.txt captura canal: vigila un juego falso (vacío 3 s y luego el cartel) y avisa de verdad.</summary>
    public static int Circuit(string[] args)
    {
        var start = DateTime.UtcNow;
        var log = new List<string>();
        var watcher = new Watcher(new Phone(new Config { Topic = args[2] }), () =>
            (GameState.Ok, DateTime.UtcNow - start < TimeSpan.FromSeconds(3) ? new Bitmap(1920, 1080) : new Bitmap(args[1])));
        watcher.Log += s => { lock (log) log.Add($"{(DateTime.UtcNow - start).TotalSeconds:0.0}s {s}"); };
        watcher.Start();
        Thread.Sleep(28000);
        watcher.Stop().Wait();
        File.WriteAllLines(args[0], log);
        return log.Count(l => l.Contains("Avisando")) == 1 && log.Any(l => l.Contains("sonando")) ? 0 : 1;
    }

    public static int Run(string[] args)
    {
        var log = new List<string>();
        var ok = true;
        void Expect(string name, object want, object got, string info = "")
        {
            ok &= want.Equals(got);
            log.Add($"{(want.Equals(got) ? "OK   " : "FALLO")} {name} {info} → {got}");
        }

        foreach (var (s, want) in new[]
        {
            ("iTU BASE ESTÁ BAJO ATAQUE!", Raid.Mine), ("iTlJ BASE ESTÅ BAJO ATAQUE!", Raid.Mine), ("BASE BAJO ATAQUE!", Raid.Mine),
            ("YOUR BASE IS UNDER ATTACK!", Raid.Mine), ("Y0UR BASE lS UNDER ATTACK", Raid.Mine),
            ("iLA BASE DE LIKOLIKO ESTÁ EN PELIGRO!", Raid.Clan), ("LIKOLIKO'S BASE IS IN DANGER!", Raid.Clan), ("iLA BASE DE X_99 ESTÅ EN PEUGRO!", Raid.Clan),
            ("", Raid.None), ("YOUR BASE IS UNDER PROTECTION", Raid.None), ("BECOME A CRIMINAL", Raid.None), ("TU BASE ESTÁ A SALVO", Raid.None),
            ("The museum exhibit has been stolen!", Raid.None), ("UNDER ATTACK", Raid.None), ("PELIGRO", Raid.None), ("DANGER", Raid.None),
            ("LIKOLIKO ESTÁ EN BUSCA Y CAPTURA", Raid.None), ("¡ATENCIÓN! ¡LA ARMERÍA DE LA POLICÍA HA SIDO VULNERADA!", Raid.None),
        })
            Expect($"texto «{s}»", want, Detector.Match(s));
        Expect("nombre es", "LIKOLIKO", Detector.ClanName("iLA BASE DE LIKOLIKO ESTÁ EN PELIGRO!"));
        Expect("nombre en", "LIKOLIKO", Detector.ClanName("LIKOLIKO'S BASE IS IN DANGER!"));

        foreach (var (chat, ally, want) in new[]
        {
            ("iLa base de [ABC] Kaka en Looty Bay #12 está siendo vulnerada!", "KAKA", "Looty Bay #12"),
            ("Kaka's base in Looty Bay #12 is being breached!", "KAKA", "Looty Bay #12"),
            ("La base de Kaka en Norte #1 está siendo vulnerada! hola La base de Kaka en Sur #2 estå siendo vulnerada!", "KAKA", "Sur #2"),
            ("La base de Pepe en Norte #1 está siendo vulnerada!", "KAKA", ""), ("Chat de Kaka hola", "KAKA", ""), ("La base de X en Y #1 está siendo vulnerada", "", ""),
        })
            Expect($"lugar «{chat}»", want, Detector.ChatPlace(chat, ally));
        using (var fake = new Bitmap(1920, 1080))
        {
            using (var g = Graphics.FromImage(fake))
            {
                g.Clear(Color.FromArgb(150, 135, 120));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                using var font = new Font("Arial Narrow", 17, FontStyle.Bold, GraphicsUnit.Pixel);
                g.DrawString("¡La base de Kaka en Looty Bay #12 está siendo\nvulnerada!", font, Brushes.White, 40, 790);
            }
            Expect("lugar en imagen (simulada)", "Looty Bay #12", Task.Run(() => Detector.FindPlace(fake, "KAKA")).Result);
        }

        foreach (var file in args.Skip(1))
        {
            using var raw = new Bitmap(file);
            foreach (var height in new[] { 720, 900, 1080, 1440 })
            {
                // Pantalla 16:9 con la captura centrada, por si está recortada por los lados.
                using var full = new Bitmap(height * 16 / 9, height);
                using (var g = Graphics.FromImage(full))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    var w = height * raw.Width / (float)raw.Height;
                    g.DrawImage(raw, (full.Width - w) / 2, 0, w, height);
                }
                var t = Stopwatch.StartNew();
                var (hit, text) = Task.Run(() => Detector.Check(full)).Result;
                Expect($"{Path.GetFileName(file)[..Math.Min(8, Path.GetFileName(file).Length)]} {height}p", Path.GetFileName(file).StartsWith("clan") ? Raid.Clan : Raid.Mine, hit, $"{t.ElapsedMilliseconds} ms «{text}»");
            }
        }

        var sw = Stopwatch.StartNew();
        var (state, frame) = GameCapture.Grab();
        log.Add($"Juego: {state} {frame?.Size} captura {sw.ElapsedMilliseconds} ms");
        if (frame != null)
        {
            var (hit, text) = Task.Run(() => Detector.Check(frame)).Result;
            log.Add($"Juego: cartel={hit} «{text}»");
            frame.Save(Path.ChangeExtension(args[0], ".png"));
        }
        File.WriteAllLines(args[0], log);
        return ok ? 0 : 1;
    }
}
