using System.Runtime.InteropServices;

namespace RaidAlert;

enum GameState { Ok, NotRunning, Minimized, NoImage }

/// <summary>Copia la imagen de la ventana de Rob Run, aunque otra la tape. No abre el proceso ni toca su memoria.</summary>
static class GameCapture
{
    public static (GameState State, Bitmap? Frame) Grab()
    {
        var h = FindWindow("UnityWndClass", "ROB RUN");
        if (h == 0) return (GameState.NotRunning, null);
        if (IsIconic(h)) return (GameState.Minimized, null);
        if (!GetClientRect(h, out var r) || r.Right < 300 || r.Bottom < 200) return (GameState.NoImage, null);

        var b = new Bitmap(r.Right, r.Bottom);
        using var g = Graphics.FromImage(b);
        var dc = g.GetHdc();
        PrintWindow(h, dc, 1 | 2); // solo el contenido + imagen compuesta por Windows (DirectX)
        g.ReleaseHdc(dc);
        if (!IsBlank(b)) return (GameState.Ok, b);
        if (GetForegroundWindow() == h) // pantalla completa exclusiva: copia la pantalla
        {
            var p = new Point();
            ClientToScreen(h, ref p);
            try { g.CopyFromScreen(p, Point.Empty, b.Size); } catch { }
            if (!IsBlank(b)) return (GameState.Ok, b);
        }
        b.Dispose();
        return (GameState.NoImage, null);
    }

    static bool IsBlank(Bitmap b)
    {
        for (int y = 1; y < 12; y++)
            for (int x = 1; x < 20; x++)
            {
                var c = b.GetPixel(b.Width * x / 20, b.Height * y / 12);
                if (c.R + c.G + c.B > 24) return false;
            }
        return true;
    }

    struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint h, out Rect r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint h, ref Point p);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool PrintWindow(nint h, nint dc, uint flags);
}
