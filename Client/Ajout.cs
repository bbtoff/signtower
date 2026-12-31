using System.Net;
using System.Net.Http.Json;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SignTower.Client;

/// <summary>
/// Tant que cet écran n'est relié à aucun serveur, il attend un appel sur le port 8087. L'administrateur recopie dans SignTower
/// l'adresse et le PIN affichés ici. Le PIN ne circule pas : il signe la demande. L'écran retire ensuite sa clé auprès du serveur.
/// </summary>
sealed class Ajout : IDisposable
{
    public const int Port = 8087;
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    static readonly TimeSpan Pause = TimeSpan.FromSeconds(30), Fresh = TimeSpan.FromSeconds(60);
    readonly Func<string, string, bool> keep; readonly string version;
    readonly CancellationTokenSource stop = new(); readonly Lock gate = new(); readonly SemaphoreSlim one = new(1);
    readonly List<(string Value, DateTime Until)> nonces = []; TcpListener? listener;
    int left = 5; DateTime open; bool done;
    public string Pin { get; private set; } = "";
    /// <summary>Appelé hors du fil de l'interface : nouveau PIN, ou port rouvert.</summary>
    public event Action? Changed;

    /// <param name="keep">Enregistre l'adresse du serveur et la clé. Faux si ce n'est pas possible.</param>
    public Ajout(string version, Func<string, string, bool> keep) { (this.version, this.keep) = (version, keep); Renew(); _ = Listen(); }
    void Renew() { Pin = RandomNumberGenerator.GetInt32(1_000_000).ToString("000000"); left = 5; }

    /// <summary>Adresses de ce PC sur le réseau, celle de la passerelle en premier.</summary>
    public static string[] Addresses()
    {
        try
        {
            string[] all = [.. NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
                .SelectMany(p => p.UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254.")).Select(a => a.ToString()).Distinct()];
            if (all.Length > 0) return all;
        }
        catch (NetworkInformationException) { /* liste indisponible */ }
        try
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); probe.Connect(new IPAddress([10, 0, 0, 1]), 9); // rien n'est envoyé : Windows choisit la carte
            return probe.LocalEndPoint is IPEndPoint { Address: var me } && !IPAddress.IsLoopback(me) && !me.Equals(IPAddress.Any) ? [me.ToString()] : [];
        }
        catch (SocketException) { return []; }
    }

    async Task Listen()
    {
        while (!stop.IsCancellationRequested)
            try
            {
                listener = new(IPAddress.Any, Port); listener.Start(8);
                while (true) { var c = await listener.AcceptTcpClientAsync(stop.Token); _ = Serve(c); }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException)
            {
                listener?.Stop(); // port occupé pour l'instant : nouvel essai, la saisie à la main reste possible
                try { await Task.Delay(5000, stop.Token); } catch (OperationCanceledException) { return; }
            }
    }

    async Task Serve(TcpClient c)
    {
        using var _ = c;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token); limit.CancelAfter(TimeSpan.FromSeconds(28));
            var s = c.GetStream(); var from = ((IPEndPoint)c.Client.RemoteEndPoint!).Address;
            var (status, body) = await Read(s, limit.Token) is var (method, path, text) ? path != "/ajout" ? (404, new { erreur = "chemin" }) : method == "GET" ? Hello() : method == "POST" ? await Join(text, from, limit.Token) : (404, new { erreur = "methode" }) : (400, (object)new { erreur = "demande" });
            var json = JsonSerializer.SerializeToUtf8Bytes(body, Web);
            await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Non")}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {json.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"), limit.Token);
            await s.WriteAsync(json, limit.Token); await s.FlushAsync(limit.Token);
            c.Client.Shutdown(SocketShutdown.Send);
            if (done) { listener?.Stop(); await Task.Delay(300); Linked?.Invoke(); }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { if (done) Linked?.Invoke(); }
    }
    /// <summary>Relié et enregistré : l'affichage peut commencer.</summary>
    public event Action? Linked;

    static async Task<(string Method, string Path, string Body)?> Read(NetworkStream s, CancellationToken t)
    {
        var buffer = new byte[16384]; int n = 0, end;
        while ((end = buffer.AsSpan(0, n).IndexOf("\r\n\r\n"u8)) < 0) { if (n >= 8192) return null; var k = await s.ReadAsync(buffer.AsMemory(n, 8192 - n + 1), t); if (k == 0) return null; n += k; }
        var head = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n"); var first = head[0].Split(' '); if (first.Length != 3) return null;
        var size = 0; foreach (var h in head.Skip(1)) if (h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase) && !int.TryParse(h[15..].Trim(), out size)) return null;
        if (size is < 0 or > 8192) return null;
        var start = end + 4; while (n < start + size) { var k = await s.ReadAsync(buffer.AsMemory(n, start + size - n), t); if (k == 0) return null; n += k; }
        return (first[0], first[1], Encoding.UTF8.GetString(buffer, start, size));
    }

    (int, object) Hello()
    {
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        lock (gate) { if (DateTime.UtcNow < open) return (429, new { erreur = "attente" }); nonces.Add((nonce, DateTime.UtcNow + Fresh)); if (nonces.Count > 8) nonces.RemoveAt(0); }
        return (200, new { app = "SignTower", protocole = 1, type = "windows", nom = Environment.MachineName, version, nonce });
    }

    record Demand(string? Nonce, string[]? Serveurs, int Port, string? Code, string? Cle, string? Preuve);
    async Task<(int, object)> Join(string text, IPAddress from, CancellationToken t)
    {
        Demand? d; try { d = JsonSerializer.Deserialize<Demand>(text, Web); } catch (JsonException) { d = null; }
        if (d is not { Nonce: { } nonce, Serveurs: { Length: > 0 and <= 8 } servers, Port: > 0 and < 65536, Code: { Length: 64 } code, Cle: { } key, Preuve: { } proof } || servers.Any(x => x is null)) return (400, new { erreur = "demande" });
        await one.WaitAsync(t); // une demande à la fois
        try
        {
            lock (gate)
            {
                if (done) return (409, new { erreur = "relie" });
                if (DateTime.UtcNow < open) return (429, new { erreur = "attente" });
                if (nonces.RemoveAll(x => x.Value == nonce && x.Until > DateTime.UtcNow) == 0) return (410, new { erreur = "nonce" });
                var right = Convert.ToHexString(HMACSHA256.HashData(Encoding.ASCII.GetBytes(Pin), Encoding.UTF8.GetBytes(string.Join('\n', "SignTower ajout 1", nonce, string.Join(' ', servers), d.Port, code, key))));
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(right), Encoding.ASCII.GetBytes(proof.ToUpperInvariant())))
                {
                    var rest = --left; if (rest == 0) { Renew(); open = DateTime.UtcNow + Pause; }
                    if (rest == 0) _ = Task.Run(() => Changed?.Invoke());
                    return (403, new { erreur = "pin", reste = rest });
                }
            }
            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = 8192 };
            foreach (var root in servers.Append($"http://{(from.IsIPv4MappedToIPv6 ? from.MapToIPv4() : from)}:{d.Port}").Distinct())
            {
                if (!Uri.TryCreate(root, UriKind.Absolute, out var u) || u.Scheme != "http" || u.PathAndQuery != "/") continue;
                try
                {
                    using var r = await http.PostAsJsonAsync(new Uri(u, "/api/screen/ajout"), new { code }, t);
                    if (!r.IsSuccessStatusCode || (await r.Content.ReadFromJsonAsync<JsonElement>(t)) is not { ValueKind: JsonValueKind.Object } a || !a.TryGetProperty("token", out var token) || token.GetString() is not { Length: > 0 } secret) continue;
                    if (!keep(u.GetLeftPart(UriPartial.Authority), secret)) return (500, new { erreur = "enregistrement" });
                    lock (gate) done = true;
                    return (200, new { serveur = u.GetLeftPart(UriPartial.Authority) });
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException || e is OperationCanceledException && !t.IsCancellationRequested) { /* adresse suivante */ }
            }
            return (502, new { erreur = "serveur" });
        }
        finally { one.Release(); }
    }

    public void Dispose() { stop.Cancel(); listener?.Stop(); }
}
