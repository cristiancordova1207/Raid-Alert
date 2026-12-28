using System.Security.Cryptography;
using System.Text.Json;

namespace RaidAlert;

/// <summary>%APPDATA%\Raid Alert\config.json. El canal es secreto: quien lo tenga puede hacer sonar el móvil.</summary>
sealed class Config
{
    public string Topic { get; set; } = "ra-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
    public string Theme { get; set; } = "Cozy Night";
    public string DiscordWebhook { get; set; } = "";
    public string Server { get; set; } = "";
    public string DiscordMention { get; set; } = "";

    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Raid Alert");
    static readonly string FilePath = Path.Combine(Dir, "config.json");

    public static Config Load()
    {
        Config? c = null;
        try { c = JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath)); } catch { }
        if (c != null) return c;
        c = new Config();
        c.Save();
        return c;
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(FilePath + ".tmp", FilePath, true);
    }
}
