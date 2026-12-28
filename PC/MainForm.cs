using System.Drawing.Drawing2D;
using QRCoder;

namespace RaidAlert;

sealed record Theme(string Name, Color Back, Color Panel, Color Text, Color Soft, Color A, Color B, Color Good, Color Bad)
{
    static Color H(string s) => ColorTranslator.FromHtml(s);
    public static readonly Theme[] All =
    [
        new("Cozy Night", H("#121016"), H("#1e1a24"), H("#f6efe9"), H("#a79fb0"), H("#b9a6f6"), H("#f6b8d1"), H("#9ee6df"), H("#f7d48b")),
        new("Cozy Day", H("#f7f1e8"), H("#fffdf9"), H("#2e2733"), H("#756b7c"), H("#a994f0"), H("#f0a0bf"), H("#2f8f86"), H("#b5562f")),
        new("Midnight", H("#0b1020"), H("#151c33"), H("#e8f0ff"), H("#93a1c4"), H("#7fd6ff"), H("#b08cff"), H("#7ff0d0"), H("#ffcf70")),
    ];
}

/// <summary>Botón redondeado: degradado (principal) o con borde.</summary>
sealed class PillButton : Button
{
    public bool Primary;
    public Theme Theme = Theme.All[0];
    bool hover;
    public PillButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); Cursor = Cursors.Hand; }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent!.BackColor);
        var r = new Rectangle(1, 1, Width - 3, Height - 3);
        using var path = MainForm.Round(r, Height / 3);
        if (Primary)
        {
            using var fill = new LinearGradientBrush(ClientRectangle, hover ? ControlPaint.Light(Theme.A, .3f) : Theme.A, Theme.B, 15f);
            g.FillPath(fill, path);
        }
        else
        {
            using var fill = new SolidBrush(hover ? Color.FromArgb(50, Theme.A) : Theme.Panel);
            using var pen = new Pen(Color.FromArgb(110, Theme.A));
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        if (Focused) { using var f = new Pen(Theme.Text, 2); g.DrawPath(f, path); }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Primary ? Color.FromArgb(34, 24, 44) : Theme.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

sealed class MainForm : Form
{
    readonly Config cfg = Config.Load();
    readonly Phone phone;
    readonly Watcher watcher;
    readonly Label title = new() { Text = "Raid Alert", Font = new Font("Segoe UI", 20, FontStyle.Bold) };
    readonly Label status = new() { Text = "Vigilancia apagada", Font = new Font("Segoe UI Semibold", 13) };
    readonly Label hint = new() { Text = "Deja Rob Run abierto (puede estar tapado, pero no minimizado).\nSi raidean tu base o la de alguien de tu clan, tu móvil sonará.", Font = new Font("Segoe UI", 9.5f) };
    readonly PillButton watch = new() { Text = "Empezar a vigilar", Primary = true, Font = new Font("Segoe UI", 13, FontStyle.Bold) };
    readonly PillButton test = new() { Text = "Probar alarma", Font = new Font("Segoe UI Semibold", 10) };
    readonly PillButton pair = new() { Text = "Conectar móvil", Font = new Font("Segoe UI Semibold", 10) };
    readonly PillButton theme = new() { Font = new Font("Segoe UI", 9) };
    readonly Label serverLabel = new() { Text = "Servidor", Font = new Font("Segoe UI Semibold", 10), TextAlign = ContentAlignment.MiddleLeft };
    readonly TextBox server = new() { PlaceholderText = "Ej.: Silver Valley 123 (sale en Discord)", MaxLength = 60, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10) };
    readonly ListBox log = new() { BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9.5f), IntegralHeight = false };
    readonly NotifyIcon tray = new() { Text = "Raid Alert", Visible = true };
    bool good, quitting;
    Theme T => Theme.All.FirstOrDefault(t => t.Name == cfg.Theme) ?? Theme.All[0];

    public MainForm()
    {
        phone = new(cfg);
        watcher = new(phone);
        Text = "Raid Alert";
        Icon = tray.Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(460, 520);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        title.SetBounds(28, 22, 260, 44);
        theme.SetBounds(312, 28, 120, 32);
        status.SetBounds(28, 82, 404, 30);
        hint.SetBounds(28, 114, 404, 44);
        watch.SetBounds(28, 172, 404, 62);
        test.SetBounds(28, 248, 196, 44);
        pair.SetBounds(236, 248, 196, 44);
        serverLabel.SetBounds(28, 306, 76, 27);
        server.SetBounds(108, 306, 324, 27);
        log.SetBounds(28, 348, 404, 148);
        Controls.AddRange([title, theme, status, hint, watch, test, pair, serverLabel, server, log]);
        server.Text = cfg.Server;
        server.TextChanged += (_, _) => { cfg.Server = server.Text.Trim(); cfg.Save(); };

        watch.Click += async (_, _) => await Toggle();
        test.Click += async (_, _) =>
        {
            test.Enabled = false;
            Add("Enviando prueba…");
            var toDiscord = phone.Discord(Raid.None);
            Add(await phone.SendConfirmed("test", 2) ? "Prueba recibida en el móvil ✓" : "⚠ El móvil no contesta. ¿Está conectado y con internet?");
            if (cfg.DiscordWebhook != "") Add(await toDiscord ? "Prueba publicada en Discord ✓" : "⚠ Discord no ha aceptado la prueba");
            test.Enabled = true;
        };
        pair.Click += (_, _) => ShowQr();
        theme.Click += (_, _) =>
        {
            cfg.Theme = Theme.All[(Array.IndexOf(Theme.All, T) + 1) % Theme.All.Length].Name;
            cfg.Save();
            ApplyTheme();
        };
        watcher.Log += s => Ui(() => Add(s));
        watcher.Status += (s, ok) => Ui(() => { status.Text = (ok ? "● " : "○ ") + s; good = ok; status.ForeColor = ok ? T.Good : T.Bad; });

        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, (_, _) => Open());
        menu.Items.Add("Salir", null, async (_, _) => { quitting = true; tray.Visible = false; await watcher.Stop(); Application.Exit(); });
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Open();
        FormClosing += (_, e) =>
        {
            if (quitting || e.CloseReason != CloseReason.UserClosing || !watcher.Running) { tray.Visible = false; return; }
            e.Cancel = true; // vigilando: se esconde junto al reloj en vez de cerrarse
            Hide();
            tray.ShowBalloonTip(4000, "Raid Alert sigue vigilando", "Para cerrarlo: clic derecho en este icono → Salir.", ToolTipIcon.Info);
        };
        if (!Detector.Available) Add("⚠ Falta el lector de texto de Windows en español o inglés (Configuración → Idioma)");
        ApplyTheme();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (await Updater.Run((s, pct) => Ui(() => { watch.Enabled = test.Enabled = pair.Enabled = false; status.Text = $"{s} {pct} %"; })))
        {
            quitting = true;
            Application.Exit();
        }
    }

    async Task Toggle()
    {
        if (watcher.Running)
        {
            watch.Text = "Empezar a vigilar";
            Add("Vigilancia apagada");
            await watcher.Stop();
        }
        else
        {
            watch.Text = "Dejar de vigilar";
            watcher.Start();
        }
    }

    void Open() { Show(); WindowState = FormWindowState.Normal; Activate(); }
    void Ui(Action a) { if (!IsDisposed && IsHandleCreated) BeginInvoke(a); }
    void Add(string s)
    {
        log.Items.Insert(0, $"{DateTime.Now:HH:mm:ss}  {s}");
        while (log.Items.Count > 200) log.Items.RemoveAt(200);
    }

    void ApplyTheme()
    {
        BackColor = T.Back;
        title.ForeColor = T.Text;
        hint.ForeColor = T.Soft;
        status.ForeColor = good ? T.Good : T.Bad;
        serverLabel.ForeColor = server.ForeColor = T.Text;
        server.BackColor = T.Panel;
        log.BackColor = T.Back;
        log.ForeColor = T.Soft;
        theme.Text = T.Name;
        foreach (var b in Controls.OfType<PillButton>()) { b.Theme = T; b.Invalidate(); }
    }

    void ShowQr()
    {
        using var data = QRCodeGenerator.GenerateQrCode("raidalert:" + cfg.Topic, QRCodeGenerator.ECCLevel.M);
        using var img = new Bitmap(new MemoryStream(new PngByteQRCode(data).GetGraphic(12)));
        using var f = new Form
        {
            Text = "Conectar móvil", ClientSize = new Size(400, 470), StartPosition = FormStartPosition.CenterParent, Icon = Icon,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, BackColor = T.Back,
        };
        f.Controls.Add(new PictureBox { Image = img, SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(30, 20, 340, 340), BackColor = Color.White });
        f.Controls.Add(new Label
        {
            Text = "En el móvil: abre Raid Alert → «Escanear código del PC».\nNo compartas este código: quien lo tenga puede hacer sonar tu alarma.",
            Bounds = new Rectangle(30, 376, 340, 80), ForeColor = T.Text, Font = new Font("Segoe UI", 10), TextAlign = ContentAlignment.TopCenter,
        });
        f.ShowDialog(this);
    }

    internal static GraphicsPath Round(Rectangle r, int d)
    {
        var p = new GraphicsPath();
        d *= 2;
        d = Math.Min(d, r.Height);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
