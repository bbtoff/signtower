using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Server.Kestrel.Https;

/// <summary>
/// Connexion chiffrée des pages de gestion. Les écrans, les PC et les téléviseurs gardent l'adresse d'origine,
/// pour continuer à recevoir les alertes sans être réinstallés.
/// </summary>
class Https(string dataDir, int port, bool docker)
{
    readonly string file = Path.Combine(dataDir, "cles", "https.bin"), outside = Path.Combine(dataDir, "cles", "https-adresse.txt"); readonly Lock gate = new();
    X509Certificate2? leaf; SslStreamCertificateContext? context;
    public int Port => port;
    /// <summary>Raison pour laquelle le port chiffré n'est pas ouvert. Vide : tout va bien.</summary>
    public string Problem { get; private set; } = "";
    public bool Ready => Problem == "" && leaf is not null;
    public X509Certificate2? Certificate => leaf;
    /// <summary>Certificat fait par SignTower : il est signé par lui-même et ne peut en signer aucun autre.</summary>
    public bool Own => leaf is { } c && c.SubjectName.RawData.AsSpan().SequenceEqual(c.IssuerName.RawData) && c.FriendlyOrName() == "SignTower";

    /// <summary>À appeler avant le démarrage. Un port déjà pris ne doit jamais empêcher les écrans d'être servis.</summary>
    public bool Prepare()
    {
        try { using var probe = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true }; probe.Start(); probe.Stop(); }
        catch (SocketException) { Problem = $"Le port {port} est déjà utilisé par un autre programme de ce serveur."; return false; }
        try
        {
            if (File.Exists(file)) try { Use(Unseal(File.ReadAllBytes(file)), null); } catch (CryptographicException) { File.Move(file, file + ".illisible", true); }
            if (leaf is null) Renew();
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException) { Problem = "Le certificat n'a pas pu être préparé : " + e.Message; return false; }
        return true;
    }
    static byte[] Seal(byte[] b) => OperatingSystem.IsWindows() ? ProtectedData.Protect(b, null, DataProtectionScope.LocalMachine) : b;
    static byte[] Unseal(byte[] b) => OperatingSystem.IsWindows() ? ProtectedData.Unprotect(b, null, DataProtectionScope.LocalMachine) : b;

    void Use(byte[] pfx, string? password)
    {
        // Windows a besoin d'une clé rangée côté machine pour ouvrir une connexion chiffrée.
        var all = X509CertificateLoader.LoadPkcs12Collection(pfx, password, OperatingSystem.IsWindows() ? X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.Exportable : X509KeyStorageFlags.Exportable);
        var c = all.FirstOrDefault(x => x.HasPrivateKey) ?? throw new CryptographicException("ce fichier ne contient pas de clé privée.");
        var made = SslStreamCertificateContext.Create(c, all, offline: true);
        lock (gate) { leaf = c; context = made; }
    }
    void Keep(byte[] pfx) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllBytes(file + ".tmp", Seal(pfx)); File.Move(file + ".tmp", file, true); }

    /// <summary>Nouveau certificat aux noms et aux adresses de ce serveur.</summary>
    /// <param name="seen">Adresse utilisée par l'administrateur. Un conteneur ne connaît pas la sienne vue du réseau.</param>
    public void Renew(string? seen = null)
    {
        if (docker && seen is not (null or "" or "localhost" or "127.0.0.1" or "[::1]")) { Directory.CreateDirectory(Path.GetDirectoryName(outside)!); File.WriteAllText(outside, seen); }
        var known = File.Exists(outside) ? File.ReadAllText(outside).Trim() : "";
        using var key = RSA.Create(3072); var host = known != "" ? known : Dns.GetHostName(); var domain = Annuaire.Domain;
        var r = new CertificateRequest($"CN={host}, O=SignTower", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder(); if (IPAddress.TryParse(host, out var fixe)) names.AddIpAddress(fixe); else names.AddDnsName(host.ToLowerInvariant());
        if (known == "" && domain != "" && !host.EndsWith(domain, StringComparison.OrdinalIgnoreCase)) names.AddDnsName($"{host}.{domain}".ToLowerInvariant());
        names.AddDnsName("localhost"); if (known == "") foreach (var ip in Addresses()) names.AddIpAddress(ip);
        r.CertificateExtensions.Add(names.Build());
        r.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        r.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        r.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        r.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(r.PublicKey, false));
        using var c = r.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        var pfx = c.Export(X509ContentType.Pkcs12); Use(pfx, null); Keep(pfx);
    }
    /// <summary>Dans un conteneur, le premier certificat ne porte que des noms internes : il est refait à la première visite des réglages.</summary>
    public void Learn(string host) { if (docker && Own && !File.Exists(outside)) Renew(host); }
    static IEnumerable<IPAddress> Addresses() => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254.")).Distinct().Take(20);

    /// <summary>Certificat de l'établissement. Rend la raison d'un refus, sans rien changer.</summary>
    public string? Import(byte[] pfx, string password)
    {
        try
        {
            using var c = X509CertificateLoader.LoadPkcs12Collection(pfx, password, X509KeyStorageFlags.EphemeralKeySet).FirstOrDefault(x => x.HasPrivateKey);
            if (c is null) return "Ce fichier ne contient pas de clé privée. Exportez le certificat au format PFX, avec sa clé.";
            if (c.NotAfter < DateTime.Now) return $"Ce certificat est périmé depuis le {c.NotAfter:dd/MM/yyyy}.";
            if (c.NotBefore > DateTime.Now) return $"Ce certificat n'est valable qu'à partir du {c.NotBefore:dd/MM/yyyy}.";
            if (Names(c).Length == 0) return "Ce certificat ne contient aucun nom de serveur (champ SAN). Les navigateurs le refuseraient.";
            if (c.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault() is { } use && !use.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value is "1.3.6.1.5.5.7.3.1" or "2.5.29.37.0")) return "Ce certificat n'est pas prévu pour un serveur web.";
            var plain = X509CertificateLoader.LoadPkcs12Collection(pfx, password, X509KeyStorageFlags.Exportable).Export(X509ContentType.Pkcs12)!;
            Use(plain, null); Keep(plain); return null;
        }
        catch (CryptographicException) { return "Ce fichier n'a pas pu être ouvert. Vérifiez le mot de passe et le format PFX."; }
    }
    public static string[] Names(X509Certificate2 c) => c.Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(x => x.EnumerateDnsNames().Concat(x.EnumerateIPAddresses().Select(i => i.ToString()))).ToArray();

    /// <summary>L'adresse chiffrée, avec un nom que le certificat reconnaît.</summary>
    public string Address(string host)
    {
        var c = leaf!; var name = host != "localhost" && c.MatchesHostname(host) ? host : Names(c).FirstOrDefault(n => n != "localhost" && !n.StartsWith('*')) ?? host;
        return $"https://{name}" + (port == 443 ? "" : ":" + port);
    }
    public void Configure(HttpsConnectionAdapterOptions o)
    {
        o.ServerCertificateSelector = (_, _) => leaf;
        o.OnAuthenticate = (_, s) => { lock (gate) { s.ServerCertificateContext = context; s.ServerCertificateSelectionCallback = null; } };
    }
}

static class CertificateNames
{
    /// <summary>Organisation inscrite dans le certificat, ou rien.</summary>
    public static string FriendlyOrName(this X509Certificate2 c) => c.SubjectName.EnumerateRelativeDistinguishedNames().FirstOrDefault(r => !r.HasMultipleElements && r.GetSingleElementType().Value == "2.5.4.10")?.GetSingleElementValue() ?? "";
}

/// <summary>
/// Un cookie par sorte de connexion. Sinon le navigateur, qui protège celui de la page chiffrée,
/// refuserait sans rien dire une connexion à l'ancienne adresse.
/// </summary>
class TwoCookies : ICookieManager
{
    readonly ChunkingCookieManager inner = new();
    static string Key(HttpContext c, string key) => c.Request.IsHttps ? key + "_s" : key;
    public string? GetRequestCookie(HttpContext c, string key) => inner.GetRequestCookie(c, Key(c, key));
    public void AppendResponseCookie(HttpContext c, string key, string? value, CookieOptions o) => inner.AppendResponseCookie(c, Key(c, key), value, o);
    public void DeleteCookie(HttpContext c, string key, CookieOptions o) => inner.DeleteCookie(c, Key(c, key), o);
}

record HttpsEdit(bool Forced);
record PfxEdit(string? Data, string? Sealed);

static class HttpsApi
{
    /// <summary>Quand la connexion chiffrée est obligatoire : les pages de gestion changent d'adresse, tout le reste passe comme avant.</summary>
    public static void Guard(WebApplication app, Store store, Https https, Func<HttpContext, bool> local) => app.Use((c, next) =>
    {
        // Sur le serveur lui-même, l'ancienne adresse reste ouverte : c'est l'entrée de secours.
        if (c.Request.IsHttps || !https.Ready || !store.Read(s => s.HttpsOnly) || local(c)) return next();
        var p = c.Request.Path; var page = p.Value!.TrimEnd('/').ToLowerInvariant();
        if (page is "" or "/index.html" or "/rapport.html" or "/alerte") { c.Response.Redirect(https.Address(c.Request.Host.Host) + (page == "/alerte" ? "/#urgence" : (page == "" ? "/" : page) + c.Request.QueryString)); return Task.CompletedTask; }
        // Tout est refusé, sauf ce qui sert aux écrans et aux PC : une adresse ajoutée plus tard sera protégée d'office.
        if (p.StartsWithSegments("/api") && !p.StartsWithSegments("/api/screen") && !p.StartsWithSegments("/api/poste") && !p.StartsWithSegments("/api/health"))
        {
            c.Response.StatusCode = 403; return c.Response.WriteAsJsonAsync(new { error = "La connexion chiffrée est obligatoire. Ouvrez " + https.Address(c.Request.Host.Host) });
        }
        return next();
    });

    public static void Map(RouteGroupBuilder owner, Store store, Https https, Func<HttpContext, string> who, ILogger log)
    {
        object View(HttpContext c) => new
        {
            https.Ready, https.Problem, https.Port, forced = store.Read(s => s.HttpsOnly), secure = c.Request.IsHttps, own = https.Own, address = https.Ready ? https.Address(c.Request.Host.Host) : "",
            names = https.Certificate is { } x ? Https.Names(x) : [], expires = https.Certificate?.NotAfter, issuer = https.Certificate?.GetNameInfo(X509NameType.SimpleName, true), sha = https.Certificate is { } y ? Convert.ToHexString(SHA256.HashData(y.RawData)) : null
        };
        owner.MapGet("/settings/https", (HttpContext c) => { if (https.Ready && !store.Read(s => s.HttpsOnly)) https.Learn(c.Request.Host.Host); return View(c); });
        owner.MapPut("/settings/https", (HttpContext c, HttpsEdit b) =>
        {
            if (b.Forced && !c.Request.IsHttps) return Results.BadRequest(new { error = "Ouvrez d'abord cette page par l'adresse chiffrée. Si elle s'ouvre, vous pourrez la rendre obligatoire." });
            store.Write(s => { s.HttpsOnly = b.Forced; }); log.LogInformation("Connexion chiffrée {Etat} par {Qui}", b.Forced ? "rendue obligatoire" : "rendue facultative", who(c));
            return Results.Ok(View(c));
        });
        owner.MapPost("/settings/https/new", (HttpContext c) => { https.Renew(c.Request.Host.Host); log.LogInformation("Certificat recréé par {Qui}", who(c)); return Results.Ok(View(c)); });
        owner.MapPut("/settings/https/pfx", (HttpContext c, PfxEdit b) =>
        {
            byte[] data; try { data = Convert.FromBase64String(b.Data ?? ""); } catch (FormatException) { data = []; }
            if (data.Length is 0 or > 200_000) return Results.BadRequest(new { error = "Ce fichier est vide ou trop gros." });
            if (SettingsApi.Open(b.Sealed) is not { } password) return Results.BadRequest(new { error = "Le mot de passe n'a pas pu être lu. Rechargez la page, puis réessayez." });
            if (https.Import(data, password) is { } no) return Results.BadRequest(new { error = no });
            log.LogInformation("Certificat importé par {Qui}", who(c)); return Results.Ok(View(c));
        });
        // La partie publique seulement : c'est elle que l'on installe sur les PC.
        owner.MapGet("/settings/https/certificat", () => https.Certificate is { } x ? Results.File(x.RawData, "application/pkix-cert", "SignTower.cer") : Results.NotFound());
    }
}
