using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SignTower;

/// <summary>Cherche les nouvelles versions, au démarrage puis toutes les 6 heures. L'installation se lance depuis la fenêtre d'état.</summary>
class News(GitHub github, bool docker, ILoggerFactory logs) : BackgroundService
{
    static readonly Version Current = new(typeof(News).Assembly.GetName().Version!.ToString(3));
    readonly SemaphoreSlim one = new(1); readonly ILogger log = logs.CreateLogger("SignTower");
    public Version? Newer { get; private set; }
    public bool Failed { get; private set; }
    public DateTimeOffset? At { get; private set; }
    public string Text { get; private set; } = "";
    public object State => new { ready = github.Ready, docker, newer = Newer?.ToString(), failed = Failed, at = At, text = github.Ready ? Text : "La recherche automatique n'est pas configurée." };

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (true) { await Check(null, stop); await Task.Delay(TimeSpan.FromHours(6), stop); }
    }

    /// <summary>Avec une nouvelle clé : elle n'est gardée que si GitHub l'accepte ou ne répond pas. Rend la raison d'un refus.</summary>
    public async Task<string?> Check(string? fresh = null, CancellationToken stop = default)
    {
        await one.WaitAsync(stop);
        try
        {
            if (fresh is null && !github.Ready) { Newer = null; Failed = false; return null; }
            try
            {
                var e = await github.Latest(fresh ?? github.Load(), stop);
                if (fresh is not null) github.Save(fresh);
                At = DateTimeOffset.UtcNow; Failed = false; Newer = e is not null && e.Version > Current ? e.Version : null;
                Text = Newer is not null ? $"La version {Newer} est disponible." : e is null ? docker ? "Aucune version n'est encore publiée." : "La clé fonctionne. Aucune version n'est encore publiée." : "SignTower est à jour.";
            }
            catch (KeyRefused e) { if (fresh is not null) return e.Message; Newer = null; Failed = true; Text = e.Message; log.LogWarning("Mises à jour : {Raison}", e.Message); }
            catch (CryptographicException) { Newer = null; Failed = true; Text = "La clé enregistrée n'est plus lisible sur ce serveur. Entrez-la à nouveau."; }
            catch (Exception e) when (e is HttpRequestException or JsonException or IOException or KeyNotFoundException or OperationCanceledException && !stop.IsCancellationRequested)
            {
                if (fresh is not null) github.Save(fresh);
                Failed = true; Text = "GitHub ne répond pas. Vérifiez que ce serveur a accès à internet."; log.LogWarning("Mises à jour : GitHub ne répond pas ({Raison})", e.Message);
            }
            return null;
        }
        finally { one.Release(); }
    }
}

record SealedKey(string? Sealed);

static class SettingsApi
{
    // La page est en HTTP : le navigateur chiffre donc la clé GitHub avec cette clé publique, qui change à chaque démarrage.
    static readonly RSA Envelope = RSA.Create(2048);
    /// <summary>Ouvre un secret chiffré par la page. Rien si la page date d'avant un redémarrage du serveur.</summary>
    public static string? Open(string? closed)
    {
        try { return Encoding.UTF8.GetString(Envelope.Decrypt(Convert.FromHexString(closed ?? ""), RSAEncryptionPadding.Pkcs1)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return null; }
    }

    public static void Map(RouteGroupBuilder owner, GitHub github, News news, Func<object> server, string journal, Func<HttpContext, string> who, ILogger log)
    {
        owner.MapGet("/settings", () => { var k = Envelope.ExportParameters(false); return new { update = news.State, repository = GitHub.Repository, seal = Convert.ToHexString(k.Modulus!), server = server() }; });
        owner.MapPut("/settings/github", async (HttpContext c, SealedKey b) =>
        {
            if (github.Open) return Results.NotFound();
            if (Open(b.Sealed)?.Trim() is not { } key) return Results.BadRequest(new { error = "La clé n'a pas pu être lue. Rechargez la page, puis réessayez." });
            if (key.Length is < 20 or > 240 || key.Any(x => x is <= ' ' or > '~')) return Results.BadRequest(new { error = "Ce n'est pas une clé GitHub complète. Elle commence en général par « github_pat_ »." });
            if (await news.Check(key) is { } no) return Results.BadRequest(new { error = no });
            log.LogInformation("Clé GitHub enregistrée par {Qui}", who(c));
            return Results.Ok(news.State);
        });
        owner.MapDelete("/settings/github", async (HttpContext c) => { github.Forget(); await news.Check(); log.LogInformation("Clé GitHub supprimée par {Qui}", who(c)); return Results.Ok(news.State); });
        owner.MapPost("/settings/check", async () => { await news.Check(); return Results.Ok(news.State); });
        owner.MapGet("/settings/journal", () =>
        {
            try
            {
                using var f = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                f.Seek(-Math.Min(f.Length, 60_000), SeekOrigin.End);
                var lines = new StreamReader(f).ReadToEnd().Split('\n'); return Results.Ok(new { text = string.Join('\n', lines.Skip(f.Length > 60_000 ? 1 : 0).TakeLast(300)).Trim() });
            }
            catch (IOException) { return Results.Ok(new { text = "" }); }
        });
    }
}
