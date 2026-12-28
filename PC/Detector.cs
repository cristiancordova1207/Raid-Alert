using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace RaidAlert;

enum Raid { None, Mine, Clan }

/// <summary>
/// Lee los avisos del juego en sus seis idiomas (es, en, fr, de, pt, ru): los carteles de «tu base» y «la base de X», y el chat del clan.
/// El ruso se lee también sin su paquete de idioma: el OCR latino confunde sus letras siempre igual (АТАКОВАНА → ATAKOBAHA).
/// </summary>
static class Detector
{
    // Frase completa + palabra clave, con los errores de lectura que se perdonan: «under protection» se parece a la frase pero no a la palabra.
    static readonly (Raid Kind, string Phrase, int Errors, string Key, int KeyErrors)[] Banners =
    [
        (Raid.Mine, "TUBASEESTABAJOATAQUE", 6, "ATAQUE", 1), (Raid.Clan, "ESTAENPELIGRO", 3, "PELIGRO", 2),
        (Raid.Mine, "YOURBASEISUNDERATTACK", 6, "ATTACK", 1), (Raid.Clan, "SBASEISINDANGER", 3, "DANGER", 2),
        (Raid.Mine, "VOTREBASEESTATTAQUEE", 6, "ATTAQUEE", 1), (Raid.Clan, "ESTENDANGER", 2, "DANGER", 2),
        (Raid.Mine, "DEINEBASISWIRDANGEGRIFFEN", 7, "ANGEGRIFFEN", 2), (Raid.Clan, "ISTINGEFAHR", 2, "GEFAHR", 1),
        (Raid.Mine, "SUABASEESTASOBATAQUE", 6, "ATAQUE", 1), (Raid.Clan, "ESTAEMPERIGO", 3, "PERIGO", 1),
        (Raid.Mine, "ВАШАБАЗАБЫЛААТАКОВАНА", 6, "АТАКОВАНА", 2), (Raid.Clan, "ПОДУГРОЗОИ", 3, "УГРОЗОИ", 2),
        (Raid.Mine, "ATAKOBAHA", 2, "OBAHA", 1),
    ];

    static readonly OcrEngine[] Engines = OcrEngine.AvailableRecognizerLanguages
        .GroupBy(l => l.LanguageTag[..2]).Where(g => g.Key is "es" or "en" or "fr" or "de" or "pt" or "ru").Select(g => g.First())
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
        var t = new string(Letters(text).Where(char.IsLetter).ToArray());
        var hit = Banners.FirstOrDefault(b => Distance(b.Phrase, t) <= b.Errors && Distance(b.Key, t) <= b.KeyErrors).Kind;
        if (hit != Raid.None) return hit;
        // «БАЗА X ПОД УГРОЗОЙ» leído con letras latinas: «6A3A X non yrp030h».
        var ru = Letters(text).Replace('0', 'O');
        return ru.Contains("A3A") && Distance("YRPO", ru[(ru.IndexOf("A3A") + 3)..]) <= 1 ? Raid.Clan : Raid.None;
    }

    const RegexOptions Any = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex Name = new(@"BASE DE\s+(?<n>.+?)\s+EST|APPARTENANT(?:\s+[AÀÁÄÅ])?\s+(?<n>.+?)\s+EST\s+EN|BASIS\s+VO\S+\s+(?<n>.+?)\s+\S?ST\s+IN|(?:БАЗА|[6B5]A3A)\s+(?<n>.+?)\s+(?:ПОД|N[O0]\S)\s|^\W*(?<n>.+?)\s*['’´`]?\s*S BASE", Any);

    /// <summary>Nombre del aliado en el cartel del clan, si se lee.</summary>
    public static string ClanName(string text) => Name.Match(text).Groups["n"].Value.Trim();

    // «La base de [TAG] X en LUGAR está siendo vulnerada». N y P no cruzan de un mensaje al siguiente.
    const string N = @"(?<n>(?:(?!BAS[EI]|БАЗА|[6B]A3A)[^!]){1,40}?)", P = @"(?<p>(?:(?!BAS[EI]|БАЗА|[6B]A3A)[^!]){2,40}?)";
    static readonly Regex Chat = new(string.Join('|',
        $@"BASE DE\s+{N}\s+EN\s+{P}\s+EST.\s+SIENDO", $@"BASE DE\s+{N}\s+EM\s+{P}\s+EST.\s+SENDO",
        $@"(?<n>(?:\[[^\]]{{1,8}}\]\s*)?[^\s!]+)\s?['’´`]\s?S BASE IN\s+{P}\s+IS BEING", $@"APPARTENANT(?:\s+[AÀÁÄÅ])?\s+{N}\s*\({P}\)\s+EST\s+EN",
        $@"BASIS VO\S+\s+{N}\s+[IL1]N\s+{P}\s+WIRD ANGE", $@"(?:БАЗА|[6B]A3A)\s+{N}\s+[ВB8]\s+{P}\s+[ВB8][З3]"), Any);

    /// <summary>Raideos que cuenta el chat del clan, del más viejo al más nuevo.</summary>
    public static List<(string Name, string Place)> ChatRaids(string chat) => Chat.Matches(chat)
        // El OCR lee a veces «[ABC]» como «[ABCI».
        .Select(m => (Regex.Replace(m.Groups["n"].Value, @"^\s*[\[(|](?:[^\])]{1,8}[\])]|\S{1,6}?[IlJ|1])\s*", "").Trim(), m.Groups["p"].Value.Trim()))
        .Where(r => r.Item1 != "").ToList();

    /// <summary>Lee el chat (abajo a la izquierda).</summary>
    public static async Task<List<(string Name, string Place)>> ReadChat(Bitmap f)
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
            if (ChatRaids((await engine.RecognizeAsync(soft)).Text) is { Count: > 0 } raids) return raids;
        return [];
    }

    /// <summary>¿Es el mismo nombre, perdonando alguna letra mal leída?</summary>
    public static bool Same(string a, string b)
    {
        a = Letters(a); b = Letters(b);
        if (a.Length > b.Length) (a, b) = (b, a);
        return a.Length > 0 && b.Length - a.Length <= b.Length / 4 && Distance(a, b) <= a.Length / 4;
    }

    static string Letters(string s) => new(s.Normalize(NormalizationForm.FormD).ToUpperInvariant()
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)).ToArray());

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
