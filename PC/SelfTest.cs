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

    /// <summary>Pantalla inventada con el cartel (cursiva estrecha sobre franja clara) y un mensaje de chat.</summary>
    public static Bitmap Draw(int h, string banner, string chat)
    {
        var b = new Bitmap(h * 16 / 9, h);
        using var g = Graphics.FromImage(b);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.Clear(Color.FromArgb(130, 125, 115));
        if (banner != "")
        {
            using var paper = new SolidBrush(Color.FromArgb(240, 236, 226));
            g.FillRectangle(paper, 0, h * .23f, b.Width, h * .06f);
            using var family = new FontFamily(FontFamily.Families.Any(f => f.Name == "Oswald") ? "Oswald" : "Arial Narrow");
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddString(banner.ToUpperInvariant(), family, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
            var r = path.GetBounds();
            var k = h * .034f / r.Height;
            using var m = new System.Drawing.Drawing2D.Matrix();
            m.Translate(b.Width / 2f, h * .26f);
            m.Shear(-.18f, 0);
            m.Scale(k * .8f, k);
            m.Translate(-r.X - r.Width / 2, -r.Y - r.Height / 2);
            path.Transform(m);
            g.FillPath(Brushes.Black, path);
        }
        using var font = new Font("Arial Narrow", h * .0157f, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString(chat, font, Brushes.White, new RectangleF(h * .037f, h * .73f, h * .4f, h * .1f));
        return b;
    }

    /// <summary>--chat informe.txt canal: el chat ya trae un raideo viejo (no debe avisar) y a los 5 s llega otro (debe avisar una vez).</summary>
    public static int ChatCircuit(string[] args)
    {
        var start = DateTime.UtcNow;
        var log = new List<string>();
        const string old = "¡La base de Pepe en Sur #2 está siendo vulnerada! ";
        var watcher = new Watcher(new Phone(new Config { Topic = args[1] }), () =>
            (GameState.Ok, Draw(1080, "", DateTime.UtcNow - start < TimeSpan.FromSeconds(5) ? old : old + "¡La base de Kaka en Looty Bay #12 está siendo vulnerada!")));
        watcher.Log += s => { lock (log) log.Add($"{(DateTime.UtcNow - start).TotalSeconds:0.0}s {s}"); };
        watcher.Start();
        Thread.Sleep(20000);
        watcher.Stop().Wait();
        File.WriteAllLines(args[0], log);
        return log.Count(l => l.Contains("Avisando")) == 1 && log.Any(l => l.Contains("base de Kaka")) ? 0 : 1;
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

        // Los seis idiomas del juego: cartel propio, cartel del clan y chat, dibujados como en el juego.
        foreach (var (lang, mine, clan, chat) in new[]
        {
            ("es", "¡Tu base está bajo ataque!", "¡La base de {0} está en peligro!", "¡La base de [ABC] {0} en {1} está siendo vulnerada!"),
            ("en", "Your base is under attack!", "{0}'s base is in danger!", "[ABC]{0}'s base in {1} is being breached!"),
            ("fr", "Votre base est attaquée\u00A0!", "La base appartenant à {0} est en danger\u00A0!", "La base appartenant à [ABC]{0} ({1}) est en train d'être piratée\u00A0!"),
            ("de", "Deine Basis wird angegriffen!", "Die Basis von {0} ist in Gefahr!", "Die Basis von [ABC]{0} in {1} wird angegriffen!"),
            ("pt", "Sua base está sob ataque!", "A base de {0} está em perigo!", "A base de [ABC]{0} em {1} está sendo invadida!"),
            ("ru", "Ваша база была атакована!", "База {0} под угрозой!", "База [ABC]{0} в {1} взламывается!"),
        })
        {
            Expect($"{lang} texto", (Raid.Mine, Raid.Clan, "KAKA"), (Detector.Match(mine), Detector.Match(string.Format(clan, "KAKA")), Detector.ClanName(string.Format(clan, "KAKA"))));
            var said = string.Format(chat, "Kaka", "Looty Bay #12");
            Expect($"{lang} chat texto", "Kaka|Looty Bay #12", string.Join(";", Detector.ChatRaids($"hola {string.Format(chat, "Pepe", "Sur #2")} ok {said} Chat de Kaka").Select(r => r.Name + "|" + r.Place).Skip(1)));
            foreach (var h in new[] { 720, 1080, 1440 })
            {
                using var a = Draw(h, mine, "");
                var (k1, t1) = Task.Run(() => Detector.Check(a)).Result;
                Expect($"{lang} propio {h}p", Raid.Mine, k1, $"«{t1}»");
                using var c = Draw(h, string.Format(clan, "LikoLiko"), "");
                var (k2, t2) = Task.Run(() => Detector.Check(c)).Result;
                Expect($"{lang} clan {h}p", (Raid.Clan, true), (k2, Detector.Same(Detector.ClanName(t2), "LikoLiko")), $"«{t2}»");
            }
            using var d = Draw(1080, "", said);
            var watch = Stopwatch.StartNew();
            var raids = Task.Run(() => Detector.ReadChat(d)).Result;
            Expect($"{lang} chat imagen", true, raids.Count == 1 && Detector.Same(raids[0].Name, "Kaka") && Detector.Same(raids[0].Place, "Looty Bay #12"), $"{watch.ElapsedMilliseconds} ms «{string.Join(";", raids)}»");
        }
        foreach (var no in new[] { "Die Basis ist geschützt", "Votre base est protégée", "Sua base está segura", "Ваша база в безопасности", "BAUIA 6A3A B 6E3OnACHOCTH", "Gefahr", "Угроза", "Entschärft: Bombe in Gefahr" })
            Expect($"texto «{no}»", Raid.None, Detector.Match(no));
        foreach (var no in new[] { "Chat de Kaka hola", "La base de Kaka está siendo vulnerada!", "raidean la base de Kaka en Sur" })
            Expect($"chat «{no}»", 0, Detector.ChatRaids(no).Count);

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
