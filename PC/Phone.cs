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
    const string Logo = "https://raw.githubusercontent.com/cristiancordova1207/Raid-Alert/main/PC/robrun.png";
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

    /// <summary>Quita lo que Discord tomaría por formato o menciones.</summary>
    static string Plain(string s) => new string(s.Where(c => !"*_`~|<>@[]()\\".Contains(c)).ToArray()).Trim();

    /// <summary>Tarjeta en #raid-alert. kind None = prueba.</summary>
    public async Task<bool> Discord(Raid kind, string ally = "", string place = "")
    {
        if (cfg.DiscordWebhook == "") return false;
        var now = DateTimeOffset.UtcNow;
        var who = ally == "" ? "un aliado" : Plain(ally);
        var (title, text, color, target) = kind switch
        {
            Raid.Mine => ("🚨 ¡TU BASE ESTÁ BAJO ATAQUE!", "**Te están raideando ahora mismo.** ¡Entra a defenderla!\n*Your base is under attack!*", 0xE4202C, "🏠 Tu base"),
            Raid.Clan => ("⚠️ ¡BASE DEL CLAN EN PELIGRO!", $"**Están raideando la base de {who}.** ¡Échale una mano!\n*A clan base is in danger!*", 0xF59E0B, $"🛡️ {who}"),
            _ => ("✅ Prueba de Raid Alert", "Todo funciona. Los avisos de raideo llegarán a este canal.\n*Test alert, everything works.*", 0x9EE6DF, "🔔 Prueba"),
        };
        var fields = new List<object>
        {
            new { name = "Objetivo", value = target, inline = true },
            new { name = "Hora", value = $"<t:{now.ToUnixTimeSeconds()}:T>", inline = true }, // cada uno la ve en su zona horaria
            new { name = "Hace", value = $"<t:{now.ToUnixTimeSeconds()}:R>", inline = true },
        };
        // Discord pone tres por fila: estos dos caen en la segunda.
        if (Plain(place) != "") fields.Add(new { name = "Lugar", value = "📍 " + Plain(place), inline = true });
        if (Plain(cfg.Server) != "") fields.Add(new { name = "Servidor", value = "🌐 " + Plain(cfg.Server), inline = true });
        var body = new
        {
            username = "Coreus BOT",
            avatar_url = Logo,
            content = kind == Raid.None ? "" : cfg.DiscordMention,
            allowed_mentions = new { parse = cfg.DiscordMention == "" ? Array.Empty<string>() : ["users", "roles", "everyone"] },
            embeds = new[]
            {
                new
                {
                    title, color, description = text,
                    thumbnail = new { url = Logo },
                    fields,
                    footer = new { text = "Raid Alert · Rob Run", icon_url = Logo },
                    timestamp = now.ToString("O"),
                },
            },
        };
        for (int i = 0; i < 3; i++)
        {
            try
            {
                using var r = await Http.PostAsJsonAsync(cfg.DiscordWebhook, body);
                if (r.IsSuccessStatusCode) return true;
            }
            catch { }
            await Task.Delay(3000);
        }
        return false;
    }
}
