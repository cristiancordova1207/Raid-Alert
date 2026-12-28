using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace RaidAlert;

enum Raid { None, Mine, Clan }

/// <summary>
/// Lee los carteles del juego: «¡Tu base está bajo ataque!» / «Your base is under attack!» (tuya) y
/// «¡La base de X está en peligro!» / «X's base is in danger!» (del clan).
/// </summary>
static class Detector
{
    // Frase completa + palabra clave: «under protection» se parece a la frase pero no a la palabra.
    static readonly (Raid Kind, string Phrase, int Errors, string Key)[] Banners =
    [
        (Raid.Mine, "TUBASEESTABAJOATAQUE", 6, "ATAQUE"), (Raid.Mine, "YOURBASEISUNDERATTACK", 6, "ATTACK"),
        (Raid.Clan, "ESTAENPELIGRO", 3, "PELIGRO"), (Raid.Clan, "SBASEISINDANGER", 3, "DANGER"),
    ];

    static readonly OcrEngine[] Engines = OcrEngine.AvailableRecognizerLanguages
        .Where(l => l.LanguageTag.StartsWith("es") || l.LanguageTag.StartsWith("en"))
        .Select(OcrEngine.TryCreateFromLanguage).Where(e => e != null).ToArray()!;

    public static bool Available => Engines.Length > 0;

    public static async Task<(Raid Kind, string Text)> Check(Bitmap frame)
    {
        using var strip = Straighten(frame);
        using var soft = ToSoftware(strip);
        var all = "";
        foreach (var engine in Engines)
        {
            var text = (await engine.RecognizeAsync(soft)).Text;
            if (Match(text) is var kind and not Raid.None) return (kind, text);
            all += text + " | ";
        }
        return (Raid.None, all);
    }

    /// <summary>Recorta la zona del cartel, la amplía y endereza la cursiva: sin eso el OCR no lee esa letra.</summary>
    static Bitmap Straighten(Bitmap f)
    {
        const float shear = 0.18f;
        // El cartel escala con la altura y va centrado (igual en 16:9 y ultrapanorámico).
        float h = f.Height * 0.14f, w = Math.Min(f.Width, f.Height * 0.8f);
        var src = new RectangleF((f.Width - w) / 2, f.Height * 0.20f, w, h);
        float sy = 300 / h, sx = sy * 1.3f;
        var b = new Bitmap((int)(w * sx + 300 * shear * 1.3f), 300, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.FromArgb(240, 236, 226));
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Transform = new Matrix(sx, 0, shear * sx, sy, 0, 0);
        g.DrawImage(f, new RectangleF(0, 0, w, h), src, GraphicsUnit.Pixel);
        return b;
    }

    static SoftwareBitmap ToSoftware(Bitmap b)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        var bytes = new byte[d.Stride * d.Height];
        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, bytes, 0, bytes.Length);
        b.UnlockBits(d);
        return SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, b.Width, b.Height, BitmapAlphaMode.Premultiplied);
    }

    public static Raid Match(string text)
    {
        var t = new string(text.Normalize(NormalizationForm.FormD).ToUpperInvariant()
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsAsciiLetter(c)).ToArray());
        return Banners.FirstOrDefault(b => Distance(b.Phrase, t) <= b.Errors && Distance(b.Key, t) <= (b.Kind == Raid.Clan ? 2 : 1)).Kind;
    }

    /// <summary>Nombre del aliado en el cartel del clan, si se lee.</summary>
    public static string ClanName(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text, @"BASE DE\s+(.+?)\s+EST|^\W*(.+?)\s*['’´`]?\s*S BASE", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return (m.Groups[1].Value + m.Groups[2].Value).Trim();
    }

    /// <summary>Lugar de la base del aliado, si el chat (abajo a la izquierda) dice «La base de X en LUGAR está siendo vulnerada».</summary>
    public static async Task<string> FindPlace(Bitmap f, string ally)
    {
        var src = new RectangleF(0, f.Height * 0.45f, Math.Min(f.Width, f.Height * 0.8f), f.Height * 0.38f);
        var k = 2400 / src.Width;
        using var b = new Bitmap(2400, (int)(src.Height * k), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(f, new RectangleF(0, 0, b.Width, b.Height), src, GraphicsUnit.Pixel);
        }
        using var soft = ToSoftware(b);
        foreach (var engine in Engines)
            if (ChatPlace((await engine.RecognizeAsync(soft)).Text, ally) is var place and not "") return place;
        return "";
    }

    /// <summary>El último mensaje manda, y solo si habla del mismo aliado: el chat guarda raideos viejos.</summary>
    public static string ChatPlace(string chat, string ally)
    {
        if (Letters(ally).Length < 2) return "";
        foreach (var m in System.Text.RegularExpressions.Regex.Matches(chat,
            @"BASE DE\s+(?<n>(?:(?!BASE DE).){1,40}?)\s+EN\s+(?<p>(?:(?!BASE DE).){2,40}?)\s+EST.\s+SIENDO|(?<n>\S+)\s?['’´`]\s?S BASE IN\s+(?<p>.{2,40}?)\s+IS BEING",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Reverse())
            if (Distance(Letters(ally), Letters(m.Groups["n"].Value)) <= Letters(ally).Length / 4) return m.Groups["p"].Value.Trim();
        return "";
    }

    static string Letters(string s) => new(s.Normalize(NormalizationForm.FormD).ToUpperInvariant()
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsAsciiLetterOrDigit(c)).ToArray());

    /// <summary>Errores mínimos para encontrar <paramref name="p"/> en cualquier parte del texto.</summary>
    static int Distance(string p, string t)
    {
        var prev = new int[t.Length + 1];
        for (int i = 1; i <= p.Length; i++)
        {
            var cur = new int[t.Length + 1];
            cur[0] = i;
            for (int j = 1; j <= t.Length; j++)
                cur[j] = Math.Min(Math.Min(prev[j], cur[j - 1]) + 1, prev[j - 1] + (p[i - 1] == t[j - 1] ? 0 : 1));
            prev = cur;
        }
        return prev.Min();
    }
}
