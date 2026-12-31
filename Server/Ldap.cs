using System.DirectoryServices.Protocols;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

/// <summary>Connexion à l'annuaire. Le mot de passe n'est pas ici : il est chiffré dans son propre fichier.</summary>
class LdapSettings
{
    public string Server { get; set; } = "";
    /// <summary>« windows » : échange chiffré par Windows, sans certificat. « ldaps » : TLS, port 636.</summary>
    public string Mode { get; set; } = "windows";
    public int Port { get; set; } = 389;
    /// <summary>Vide : le compte du serveur SignTower dans le domaine.</summary>
    public string User { get; set; } = "";
    /// <summary>Vide : tout l'annuaire.</summary>
    public string Base { get; set; } = "";
    public string Filter { get; set; } = "";
    /// <summary>Où lire le lieu : none, ou, ou2, both, location, description.</summary>
    public string PlaceFrom { get; set; } = "none";
    public bool SkipOld { get; set; } = true;
    public bool Daily { get; set; }
    /// <summary>Certificat accepté à la main, quand Windows ne connaît pas l'autorité qui l'a signé.</summary>
    public string Trusted { get; set; } = "";
    public DateTimeOffset? LastAt { get; set; }
    public string LastText { get; set; } = "";
    public bool LastFailed { get; set; }
}

record LdapEdit(string? Server, string? Mode, int? Port, string? User, string? Base, string? Filter, string? PlaceFrom, bool SkipOld, bool Daily, string? Sealed, string? Trusted);
class LdapRefused(string message, string? sha = null, string? subject = null) : Exception(message) { public string? Sha => sha; public string? Subject => subject; }

class Annuaire(Store store, string dataDir, ILoggerFactory logs) : BackgroundService
{
    public const string Usual = "(&(objectCategory=computer)(!(operatingSystem=*Server*))(!(userAccountControl:1.2.840.113556.1.4.803:=2)))";
    readonly Coffre secret = new(Path.Combine(dataDir, "cles", "ldap.bin"));
    readonly ILogger log = logs.CreateLogger("SignTower");
    public bool HasPassword => secret.Full;
    public void SavePassword(string p) => secret.Save(p);
    public void ForgetPassword() => secret.Forget();
    string Password() => secret.Read() ?? throw new LdapRefused("Entrez à nouveau le mot de passe du compte.");
    /// <summary>Le domaine de ce serveur, s'il en a un.</summary>
    public static string Domain { get { try { return IPGlobalProperties.GetIPGlobalProperties().DomainName; } catch (NetworkInformationException) { return ""; } } }

    LdapConnection Open(LdapSettings c)
    {
        var tls = c.Mode == "ldaps"; string? sha = null, subject = null;
        var l = new LdapConnection(new LdapDirectoryIdentifier(c.Server, c.Port, true, false)) { Timeout = TimeSpan.FromSeconds(20), AutoBind = false };
        try
        {
            var o = l.SessionOptions; o.ProtocolVersion = 3; o.ReferralChasing = ReferralChasingOptions.None;
            if (OperatingSystem.IsWindows())
            {
                if (tls)
                {
                    o.SecureSocketLayer = true;
                    o.VerifyServerCertificate = (_, cert) =>
                    {
                        using var x = X509CertificateLoader.LoadCertificate(cert.GetRawCertData()); sha = Convert.ToHexString(SHA256.HashData(x.RawData)); subject = x.Subject;
                        if (c.Trusted != "" && c.Trusted.Equals(sha, StringComparison.OrdinalIgnoreCase)) return true;
                        using var chain = new X509Chain(); chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck; // beaucoup d'autorités internes ne publient pas de liste joignable
                        return x.MatchesHostname(c.Server) && chain.Build(x);
                    };
                }
                else { o.Signing = true; o.Sealing = true; } // jamais de mot de passe ni de contenu en clair
                l.AuthType = AuthType.Negotiate;
            }
            else if (!tls) throw new LdapRefused("Hors de Windows, l'annuaire se lit seulement en LDAPS : sinon le mot de passe circulerait en clair.");
            else { l.AuthType = AuthType.Basic; o.SecureSocketLayer = true; }
            if (c.User == "") l.Bind();
            else
            {
                var at = c.User.IndexOf('\\');
                l.Bind(at > 0 ? new NetworkCredential(c.User[(at + 1)..], Password(), c.User[..at]) : new NetworkCredential(c.User, Password()));
            }
            return l;
        }
        catch (Exception e)
        {
            l.Dispose();
            if (tls && sha is not null && !c.Trusted.Equals(sha, StringComparison.OrdinalIgnoreCase) && e is LdapException { ErrorCode: 81 or 52 or 91 }) throw new LdapRefused("Windows ne reconnaît pas le certificat de ce serveur. Vérifiez-le avant de l'accepter.", sha, subject);
            throw Explain(e, c);
        }
    }

    static Exception Explain(Exception e, LdapSettings c) => e switch
    {
        LdapRefused => e,
        LdapException { ErrorCode: 49 } => new LdapRefused(c.User == "" ? "L'annuaire refuse le compte de ce serveur. Indiquez un compte et son mot de passe." : "Le compte ou le mot de passe est refusé par l'annuaire."),
        LdapException { ErrorCode: 81 or 91 or 52 } => new LdapRefused($"Le serveur « {c.Server} » ne répond pas sur le port {c.Port}. Vérifiez l'adresse et le pare-feu."),
        LdapException { ErrorCode: 85 } or DirectoryOperationException { Response.ResultCode: ResultCode.TimeLimitExceeded } => new LdapRefused("L'annuaire met trop de temps à répondre."),
        LdapException { ErrorCode: 87 } => new LdapRefused("Le filtre n'est pas valable."),
        DirectoryOperationException { Response.ResultCode: ResultCode.NoSuchObject or ResultCode.InvalidDNSyntax or ResultCode.Referral } => new LdapRefused("Ce dossier de l'annuaire est introuvable. Vérifiez la ligne « Dossier »."),
        DirectoryOperationException { Response.ResultCode: ResultCode.InsufficientAccessRights or ResultCode.OperationsError } => new LdapRefused("Ce compte n'a pas le droit de lire l'annuaire."),
        DirectoryOperationException or LdapException => new LdapRefused("L'annuaire a répondu par une erreur : " + e.Message),
        _ => new LdapRefused("La connexion à l'annuaire a échoué : " + e.Message)
    };

    public Task<List<ImportRow>> Read(CancellationToken stop) { var c = store.Read(s => s.Ldap); return c.Server == "" ? throw new LdapRefused("L'annuaire n'est pas encore réglé.") : Task.Run(() => Read(c, stop), stop); }

    List<ImportRow> Read(LdapSettings c, CancellationToken stop)
    {
        using var l = Open(c);
        try
        {
            var root = c.Base;
            if (root == "")
            {
                var r = (SearchResponse)l.SendRequest(new SearchRequest("", "(objectClass=*)", SearchScope.Base, "defaultNamingContext", "namingContexts"));
                root = r.Entries.Count == 0 ? "" : Text(r.Entries[0], "defaultNamingContext") is { Length: > 0 } d ? d : Text(r.Entries[0], "namingContexts");
                if (root == "") throw new LdapRefused("L'annuaire ne dit pas où chercher. Remplissez la ligne « Dossier ».");
            }
            var rows = new List<ImportRow>(); var page = new PageResultRequestControl(500); var old = DateTime.UtcNow.AddDays(-180);
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                var q = new SearchRequest(root, c.Filter == "" ? Usual : c.Filter, SearchScope.Subtree, "sAMAccountName", "cn", "location", "description", "lastLogonTimestamp"); q.Controls.Add(page);
                var r = (SearchResponse)l.SendRequest(q);
                foreach (SearchResultEntry e in r.Entries)
                {
                    // Un PC jamais connecté est neuf, pas ancien : il reste dans la liste.
                    if (c.SkipOld && long.TryParse(Text(e, "lastLogonTimestamp"), out var t) && t > 0 && DateTime.FromFileTimeUtc(t) < old) continue;
                    var name = Text(e, "sAMAccountName") is { Length: > 0 } sam ? sam : Text(e, "cn");
                    rows.Add(new(name, c.PlaceFrom switch { "ou" => Ou(e.DistinguishedName, 0), "ou2" => Ou(e.DistinguishedName, 1), "both" => string.Join(", ", new[] { Ou(e.DistinguishedName, 1), Ou(e.DistinguishedName, 0) }.Where(x => x != "")), "location" => Text(e, "location"), "description" => Text(e, "description"), _ => "" }));
                    if (rows.Count > 10_000) throw new LdapRefused("Plus de 10 000 PC trouvés. Choisissez un dossier plus précis.");
                }
                var next = r.Controls.OfType<PageResultResponseControl>().FirstOrDefault()?.Cookie;
                if (next is not { Length: > 0 }) return rows;
                page.Cookie = next;
            }
        }
        catch (Exception e) when (e is LdapException or DirectoryOperationException) { throw Explain(e, c); }
    }
    static string Text(SearchResultEntry e, string a) => e.Attributes.Contains(a) && e.Attributes[a].Count > 0 && e.Attributes[a].GetValues(typeof(string)) is [string v, ..] ? v.Trim() : "";

    /// <summary>« CN=PC1,OU=Salle 12,OU=Bâtiment A,DC=… » : la première unité d'organisation, ou celle du dessus.</summary>
    public static string Ou(string dn, int level)
    {
        var parts = new List<string>(); var part = new List<byte>();
        for (var i = 0; i < dn.Length; i++)
        {
            if (dn[i] == '\\' && i + 2 < dn.Length && char.IsAsciiHexDigit(dn[i + 1]) && char.IsAsciiHexDigit(dn[i + 2])) { part.Add(Convert.ToByte(dn.Substring(i + 1, 2), 16)); i += 2; }
            else if (dn[i] == '\\' && i + 1 < dn.Length) part.AddRange(Encoding.UTF8.GetBytes(dn[++i].ToString()));
            else if (dn[i] == ',') { parts.Add(Encoding.UTF8.GetString([.. part])); part.Clear(); }
            else part.AddRange(Encoding.UTF8.GetBytes(char.IsHighSurrogate(dn[i]) && i + 1 < dn.Length ? dn.Substring(i++, 2) : dn[i].ToString()));
        }
        parts.Add(Encoding.UTF8.GetString([.. part]));
        return parts.Where(p => p.TrimStart().StartsWith("OU=", StringComparison.OrdinalIgnoreCase)).Select(p => p.TrimStart()[3..].Trim()).ElementAtOrDefault(level) ?? "";
    }

    /// <summary>Import automatique, une fois par jour vers 6 heures. Il reprend les réglages du dernier import validé.</summary>
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (true)
        {
            var now = DateTime.Now; var next = now.Date.AddHours(6); if (next <= now) next = next.AddDays(1);
            await Task.Delay(next - now, stop);
            if (!store.Read(s => s.Ldap.Daily && s.Ldap.Server != "")) continue;
            string text; var failed = false;
            try
            {
                var rows = await Read(stop); if (rows.Count == 0) throw new LdapRefused("L'annuaire ne renvoie aucun PC. La liste n'a pas été changée.");
                var r = store.Write(s => Import.Run(s, rows, "ldap", true, true)); text = $"{r.Total} PC lus, {r.Added} ajoutés, {r.Removed} retirés.";
            }
            catch (Exception e) when (e is LdapRefused or InvalidDataException) { text = e.Message; failed = true; }
            store.Write(s => { s.Ldap.LastAt = DateTimeOffset.UtcNow; s.Ldap.LastText = text; s.Ldap.LastFailed = failed; });
            if (failed) log.LogWarning("Import depuis l'annuaire : {Texte}", text); else log.LogInformation("Import depuis l'annuaire : {Texte}", text);
        }
    }
}

static class LdapApi
{
    static IResult No(string error) => Results.BadRequest(new { error });
    public static void Map(RouteGroupBuilder owner, Store store, Annuaire directory, Func<HttpContext, string> who, ILogger log)
    {
        object View() => store.Read(s => new { s.Ldap.Server, s.Ldap.Mode, s.Ldap.Port, s.Ldap.User, s.Ldap.Base, s.Ldap.Filter, s.Ldap.PlaceFrom, s.Ldap.SkipOld, s.Ldap.Daily, trusted = s.Ldap.Trusted, s.Ldap.LastAt, s.Ldap.LastText, s.Ldap.LastFailed, hasPassword = directory.HasPassword, domain = Annuaire.Domain, usual = Annuaire.Usual });
        owner.MapGet("/settings/ldap", View);
        owner.MapPut("/settings/ldap", (HttpContext c, LdapEdit b) =>
        {
            string server = b.Server?.Trim() ?? "", user = b.User?.Trim() ?? "", filter = b.Filter?.Trim() ?? "", from = b.Base?.Trim() ?? "", mode = b.Mode == "ldaps" ? "ldaps" : "windows", trusted = b.Trusted?.Trim() ?? "";
            var port = b.Port is > 0 and < 65536 ? b.Port.Value : mode == "ldaps" ? 636 : 389;
            if (server.Length > 253 || Uri.CheckHostName(server) == UriHostNameType.Unknown) return No("Entrez le nom du serveur d'annuaire, sans « ldap:// ». Par exemple : ad.exemple.local.");
            if (user.Length > 200 || from.Length > 500 || filter.Length > 1000 || trusted.Length > 64) return No("Un des champs est trop long.");
            if (filter != "" && !(filter.StartsWith('(') && filter.EndsWith(')'))) return No("Le filtre doit être entre parenthèses.");
            string? password = null;
            if (!string.IsNullOrEmpty(b.Sealed) && (password = SettingsApi.Open(b.Sealed)) is null) return No("Le mot de passe n'a pas pu être lu. Rechargez la page, puis réessayez.");
            // Le mot de passe enregistré ne part jamais vers un autre serveur que celui pour lequel il a été donné.
            var same = store.Read(s => s.Ldap.Server.Equals(server, StringComparison.OrdinalIgnoreCase) && s.Ldap.Port == port && s.Ldap.Mode == mode && s.Ldap.User == user && s.Ldap.Trusted == trusted);
            if (user != "" && password is null && !(same && directory.HasPassword)) return No("Entrez le mot de passe de ce compte.");
            if (user == "") directory.ForgetPassword(); else if (password is not null) directory.SavePassword(password);
            store.Write(s => { var l = s.Ldap; s.Ldap = new() { Server = server, Mode = mode, Port = port, User = user, Base = from, Filter = filter, PlaceFrom = b.PlaceFrom is "ou" or "ou2" or "both" or "location" or "description" ? b.PlaceFrom : "none", SkipOld = b.SkipOld, Daily = b.Daily, Trusted = trusted, LastAt = l.LastAt, LastText = l.LastText, LastFailed = l.LastFailed }; });
            log.LogInformation("Connexion à l'annuaire {Serveur} réglée par {Qui}", server, who(c));
            return Results.Ok(View());
        });
        owner.MapDelete("/settings/ldap", (HttpContext c) => { directory.ForgetPassword(); store.Write(s => { s.Ldap = new(); }); log.LogInformation("Connexion à l'annuaire supprimée par {Qui}", who(c)); return Results.Ok(View()); });
        owner.MapPost("/settings/ldap/test", async (CancellationToken stop) =>
        {
            try { var rows = await directory.Read(stop); return Results.Ok(new { count = rows.Count, sample = rows.Take(5) }); }
            catch (LdapRefused e) { return Results.BadRequest(new { error = e.Message, sha = e.Sha, subject = e.Subject }); }
        });
        owner.MapPost("/pc/import/csv", (HttpContext c, CsvEdit b) =>
        {
            if (b.Text is not { Length: > 0 and < 3_000_000 }) return No("Ce fichier est vide ou trop gros.");
            if (b.Text.Contains('\0')) return No("Ce n'est pas un fichier CSV. Dans Excel, choisissez « Enregistrer sous », puis « CSV ».");
            return Result(c, Import.Csv(b.Text), "csv", b.CreatePlaces, b.Apply);
        });
        owner.MapPost("/pc/import/ldap", async (HttpContext c, LdapImport b, CancellationToken stop) =>
        {
            try { return Result(c, await directory.Read(stop), "ldap", b.CreatePlaces, b.Apply); }
            catch (LdapRefused e) { return No(e.Message); }
        });
        IResult Result(HttpContext c, List<ImportRow> rows, string source, bool places, bool apply)
        {
            if (rows.Count == 0) return No(source == "csv" ? "Ce fichier ne contient aucun PC." : "L'annuaire ne renvoie aucun PC. Vérifiez le dossier et le filtre dans Paramètres.");
            try
            {
                var r = apply ? store.Write(s => Import.Run(s, rows, source, places, true)) : store.Read(s => Import.Run(s, rows, source, places, false));
                if (r.Total == 0) return No("Aucun nom de PC valable n'a été trouvé dans la première colonne.");
                if (apply) { PosteApi.Wake(); log.LogInformation("Import de {Nombre} PC ({Source}) par {Qui}", r.Total, source, who(c)); }
                return Results.Ok(r);
            }
            catch (InvalidDataException e) { return No(e.Message); }
        }
    }
}
