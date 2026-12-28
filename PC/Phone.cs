using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace RaidAlert;

/// <summary>
/// Avisos al móvil por ntfy.sh (relé público, sin cuenta). Solo viajan palabras clave por un canal aleatorio de 128 bits.
/// on/off = vigilancia, hb = sigo vivo, raid = mi base, clan = base de un aliado, lost = no veo el juego, back = lo vuelvo a ver, test. El móvil contesta ack:id.
/// </summary>
sealed class Phone(Config cfg)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<string?> Send(string code)
    {
        try
        {
            using var r = await Http.PostAsync($"https://ntfy.sh/{cfg.Topic}", new StringContent(code, Encoding.UTF8, "text/plain"));
            if (!r.IsSuccessStatusCode) return null;
            return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        }
        catch { return null; }
    }

    /// <summary>Envía e insiste hasta que el móvil confirma. Devuelve si confirmó.</summary>
    public async Task<bool> SendConfirmed(string code, int tries)
    {
        for (int i = 0; i < tries; i++)
        {
            var id = await Send(code);
            if (id == null) { await Task.Delay(3000); continue; }
            for (int j = 0; j < 5; j++)
            {
                await Task.Delay(2000);
                try
                {
                    var log = await Http.GetStringAsync($"https://ntfy.sh/{cfg.Topic}/json?poll=1&since={id}");
                    if (log.Contains("ack:" + id)) return true;
                }
                catch { }
            }
        }
        return false;
    }

    public async Task<bool> Discord(string text)
    {
        if (cfg.DiscordWebhook == "") return false;
        for (int i = 0; i < 3; i++)
        {
            try
            {
                using var r = await Http.PostAsJsonAsync(cfg.DiscordWebhook, new
                {
                    username = "Coreus BOT", avatar_url = "https://coreus-shop.pages.dev/logo.png",
                    content = $"{cfg.DiscordMention} {text}".Trim(),
                    allowed_mentions = new { parse = cfg.DiscordMention == "" ? Array.Empty<string>() : ["users", "roles", "everyone"] },
                });
                if (r.IsSuccessStatusCode) return true;
            }
            catch { }
            await Task.Delay(3000);
        }
        return false;
    }
}
