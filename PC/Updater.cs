using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RaidAlert;

/// <summary>Mismo sistema que Coreus Games y Orbit: manifest.json, zip con sha256 y un PowerShell que reemplaza y reabre.</summary>
static class Updater
{
    const string Repo = "cristiancordova1207/Raid-Alert-Releases";
    static readonly string[] Sources =
    [
        $"https://api.github.com/repos/{Repo}/contents/manifest.json", // al momento; raw tarda unos minutos
        $"https://raw.githubusercontent.com/{Repo}/main/manifest.json",
    ];
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Raid Alert Update");
    const string Script = """
        param($WaitId, $Src, $Dst, $Exe)
        Wait-Process -Id $WaitId -ErrorAction SilentlyContinue
        robocopy $Src $Dst /MIR /XF "Uninstall.exe" /R:20 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
        Start-Process (Join-Path $Dst $Exe)
        """;

    public static Version Current => typeof(Updater).Assembly.GetName().Version!;
    static bool Installed => File.Exists(Path.Combine(AppContext.BaseDirectory, "Uninstall.exe"));

    /// <summary>true si hay que cerrar el programa para instalar.</summary>
    public static async Task<bool> Run(Action<string, int> progress)
    {
        if (!Installed) return false; // en desarrollo no se actualiza
        try
        {
            if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RaidAlert");
            if (await Manifest(http) is not { } m) return false;
            var version = Version.Parse(m.GetProperty("version").GetString()!);
            if (version <= new Version(Current.Major, Current.Minor, Current.Build)) return false;

            progress($"Actualizando a la {version}…", 0);
            var files = Path.Combine(Dir, "files");
            Directory.CreateDirectory(files);
            var zip = Path.Combine(Dir, "update.zip");
            using (var res = await http.GetAsync(m.GetProperty("url").GetString(), HttpCompletionOption.ResponseHeadersRead))
            {
                res.EnsureSuccessStatusCode();
                var total = res.Content.Headers.ContentLength ?? m.GetProperty("size").GetInt64();
                await using var input = await res.Content.ReadAsStreamAsync();
                await using var output = File.Create(zip);
                var buf = new byte[1 << 17];
                long done = 0;
                for (int n; (n = await input.ReadAsync(buf)) > 0;)
                {
                    await output.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    progress($"Actualizando a la {version}…", (int)(done * 100 / Math.Max(1, total)));
                }
            }
            using (var f = File.OpenRead(zip))
                if (!Convert.ToHexString(await SHA256.HashDataAsync(f)).Equals(m.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("descarga dañada");
            ZipFile.ExtractToDirectory(zip, files);
            var exe = Path.GetFileName(Environment.ProcessPath!);
            if (!File.Exists(Path.Combine(files, exe))) throw new InvalidDataException("paquete incompleto");
            var script = Path.Combine(Dir, "update.ps1");
            File.WriteAllText(script, Script, new UTF8Encoding(true));
            var psi = new ProcessStartInfo("powershell") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script,
                "-WaitId", Environment.ProcessId.ToString(), "-Src", files, "-Dst", AppContext.BaseDirectory.TrimEnd('\\'), "-Exe", exe }) psi.ArgumentList.Add(a);
            Process.Start(psi);
            return true;
        }
        catch { return false; } // sin internet o descarga rota: se abre la versión actual
    }

    static async Task<JsonElement?> Manifest(HttpClient http)
    {
        foreach (var u in Sources)
        {
            try
            {
                var j = JsonDocument.Parse(await http.GetStringAsync(u + "?t=" + DateTimeOffset.UtcNow.ToUnixTimeSeconds())).RootElement;
                if (j.TryGetProperty("content", out var c))
                    j = JsonDocument.Parse(Convert.FromBase64String(c.GetString()!.Replace("\n", ""))).RootElement;
                return j.GetProperty("launcher");
            }
            catch { }
        }
        return null;
    }
}
