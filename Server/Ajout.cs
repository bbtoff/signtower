using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

record ScreenJoin(string? Address, string? Pin, string? Login, string? ScreenId);
record JoinCode(string? Code);

/// <summary>
/// Ajout d'un écran depuis le serveur : l'écran affiche son adresse et un PIN, l'administrateur les recopie, et c'est le serveur qui appelle.
/// Le PIN ne circule pas : il signe la demande. L'écran vient ensuite retirer sa clé avec un code qui ne sert qu'une fois.
/// </summary>
class Ajout(Store store, Release release, int port, Func<string, string> hash, ILogger log)
{
    const int Port = 8087;
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    const string Slow = "Trop d'essais. Attendez 30 secondes, puis recopiez le nouveau code affiché sur l'écran.";
    static readonly TimeSpan Life = TimeSpan.FromSeconds(60);
    sealed class Pending { public required DateTime Until; public required string Login; public string? ScreenId; public string? Made; public bool Used; }
    readonly ConcurrentDictionary<string, Pending> codes = new();

    record Hello(string? App, int Protocole, string? Type, string? Nonce);
    record Reply(string? Erreur, int? Reste);

    /// <summary>Le nouvel écran affiche tout de suite la seule composition publiée, s'il n'y en a qu'une.</summary>
    public static bool Add(State s, Screen x)
    {
        if (s.Screens.Any(o => o.Login.Equals(x.Login, StringComparison.OrdinalIgnoreCase))) return false;
        var ready = s.Layouts.Where(l => l.Published is not null).ToArray();
        if (ready.Length == 1) x.LayoutId = ready[0].Id;
        s.Screens.Add(x); return true;
    }

    public async Task<IResult> Join(ScreenJoin b, string[] known, CancellationToken stop)
    {
        static IResult No(string error) => Results.BadRequest(new { error });
        var typed = (b.Address ?? "").Trim(); if (typed.EndsWith(":" + Port)) typed = typed[..^5];
        if (typed.Count(c => c == '.') != 3 || !IPAddress.TryParse(typed, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || ip.GetAddressBytes()[0] is 0 or >= 224)
            return No("Recopiez l'adresse affichée sur l'écran, par exemple 192.168.1.42.");
        var pin = new string((b.Pin ?? "").Where(char.IsAsciiDigit).ToArray());
        if (pin.Length != 6) return No("Le code PIN compte 6 chiffres. Il est affiché sur l'écran.");
        var login = b.Login?.Trim() ?? "";
        if (b.ScreenId is null)
        {
            if (login.Length is 0 or > 60) return No("Donnez un nom à cet écran, par exemple Hall.");
            if (store.Read(s => s.Screens.Any(x => x.Login.Equals(login, StringComparison.OrdinalIgnoreCase)))) return Results.Conflict(new { error = "Un écran porte déjà ce nom." });
        }
        else if (store.Read(s => s.Screens.Find(x => x.Id == b.ScreenId)?.Login) is { } name) login = name;
        else return Results.NotFound();

        IPAddress? here = null;
        using var http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false, AllowAutoRedirect = false,
            ConnectCallback = async (c, t) =>
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { using var limit = CancellationTokenSource.CreateLinkedTokenSource(t); limit.CancelAfter(TimeSpan.FromSeconds(5)); await socket.ConnectAsync(new IPEndPoint(ip, Port), limit.Token); }
                catch { socket.Dispose(); throw; }
                here = (socket.LocalEndPoint as IPEndPoint)?.Address; // l'adresse du serveur vue de cet écran
                return new NetworkStream(socket, true);
            }
        }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 8192 };
        var root = $"http://{ip}:{Port}/ajout"; string? code = null;
        try
        {
            using var first = await http.GetAsync(root, stop);
            if (first.StatusCode == HttpStatusCode.TooManyRequests) return No(Slow);
            var hello = first.IsSuccessStatusCode ? JsonSerializer.Deserialize<Hello>(await first.Content.ReadAsStringAsync(stop), Web) : null;
            if (hello is not { App: "SignTower", Nonce.Length: 32 }) return No("Cette adresse n'est pas celle d'un écran SignTower en attente.");
            if (hello.Protocole != 1) return No("Cet écran demande une autre version du serveur. Mettez le serveur à jour.");
            code = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            string[] servers = [.. known, $"http://{here}:{port}", $"http://{Environment.MachineName}:{port}"];
            var key = Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(release.PublicKey)));
            foreach (var old in codes.Where(p => p.Value.Until < DateTime.UtcNow)) codes.TryRemove(old);
            codes[code] = new() { Until = DateTime.UtcNow + Life, Login = login, ScreenId = b.ScreenId };
            using var body = new StringContent(JsonSerializer.Serialize(new { hello.Nonce, serveurs = servers, port, code, cle = key, preuve = Proof(pin, hello.Nonce, servers, port, code, key) }, Web), Encoding.UTF8, "application/json");
            await body.LoadIntoBufferAsync(stop); // Content-Length, et non un envoi par morceaux
            using var r = await http.PostAsync(root, body, stop);
            if (r.IsSuccessStatusCode && codes.TryGetValue(code, out var p) && p.Made is { } made)
            {
                log.LogInformation("Écran « {Nom} » relié par son adresse et son PIN ({Adresse})", login, ip);
                return Results.Ok(new { id = made });
            }
            Undo(code);
            var a = JsonSerializer.Deserialize<Reply>(await r.Content.ReadAsStringAsync(stop), Web);
            return r.StatusCode switch
            {
                HttpStatusCode.Forbidden when a?.Reste > 0 => No($"Ce n'est pas le bon code PIN. Encore {a.Reste} {(a.Reste > 1 ? "essais" : "essai")}."),
                HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests => No(Slow),
                HttpStatusCode.Conflict => No("Cet écran est déjà relié à un serveur."),
                HttpStatusCode.BadGateway => No($"L'écran a bien répondu, mais il n'arrive pas à joindre ce serveur sur le port {port}. Vérifiez le pare-feu du serveur."),
                HttpStatusCode.Gone => No("L'écran a mis trop de temps à répondre. Réessayez."),
                _ => No("L'écran n'a pas pu terminer l'ajout. Réessayez.")
            };
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException && !stop.IsCancellationRequested)
        {
            // La réponse s'est perdue après coup : si l'écran a retiré sa clé, il est relié.
            if (code is not null && codes.TryGetValue(code, out var p) && p.Made is { } made) return Results.Ok(new { id = made });
            if (code is not null) codes.TryRemove(code, out _);
            return e is JsonException ? No("Cette adresse n'est pas celle d'un écran SignTower en attente.")
                : No($"Aucun écran ne répond à l'adresse {ip}. Vérifiez qu'il est allumé et qu'il affiche encore son code. S'il est sur un autre réseau, utilisez un identifiant, plus bas.");
        }
    }
    /// <summary>L'écran n'a pas pu garder sa connexion : un écran neuf ne reste pas dans la liste.</summary>
    void Undo(string code)
    {
        if (codes.TryRemove(code, out var p) && p is { Made: { } made, ScreenId: null }) store.Write(s => { s.Screens.RemoveAll(x => x.Id == made && x.LastSeen is null); });
    }

    public static string Proof(string pin, string nonce, string[] servers, int port, string code, string key)
        => Convert.ToHexString(HMACSHA256.HashData(Encoding.ASCII.GetBytes(pin), Encoding.UTF8.GetBytes(string.Join('\n', "SignTower ajout 1", nonce, string.Join(' ', servers), port, code, key))));

    /// <summary>L'écran échange son code contre sa clé, une seule fois.</summary>
    public IResult Take(JoinCode b)
    {
        if (b.Code is not { Length: 64 } || !codes.TryGetValue(b.Code, out var p)) return Results.Unauthorized();
        lock (p) { if (p.Used || p.Until < DateTime.UtcNow) return Results.Unauthorized(); p.Used = true; }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); var sum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        var fresh = p.ScreenId is null ? new Screen { Id = Guid.NewGuid().ToString("N"), Login = p.Login, PasswordHash = hash(Convert.ToHexString(RandomNumberGenerator.GetBytes(24))) } : null; // personne ne connaît ce mot de passe
        p.Made = store.Write(s =>
        {
            var x = fresh ?? s.Screens.Find(x => x.Id == p.ScreenId);
            if (x is null || fresh is not null && !Add(s, fresh)) return null;
            x.TokenHash = sum; x.Update = ""; x.UpdateRequested = false;
            return x.Id;
        });
        return p.Made is null ? Results.Unauthorized() : Results.Ok(new { token, nom = p.Login });
    }
}
