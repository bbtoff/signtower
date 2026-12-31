using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

/// <summary>Un mot de passe, chiffré par Windows dans son propre fichier. Il ne ressort jamais vers une page.</summary>
class Coffre(string file)
{
    public bool Full => File.Exists(file);
    public void Save(string p)
    {
        var b = Encoding.UTF8.GetBytes(p); Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, OperatingSystem.IsWindows() ? ProtectedData.Protect(b, null, DataProtectionScope.LocalMachine) : b);
    }
    public void Forget() => File.Delete(file);
    /// <summary>Rien si le fichier manque ou vient d'un autre serveur.</summary>
    public string? Read()
    {
        try { var b = File.ReadAllBytes(file); return Encoding.UTF8.GetString(OperatingSystem.IsWindows() ? ProtectedData.Unprotect(b, null, DataProtectionScope.LocalMachine) : b); }
        catch (Exception e) when (e is IOException or CryptographicException) { return null; }
    }
}

/// <summary>Prévenir par mail quand un écran ne répond plus. Le mot de passe n'est pas ici.</summary>
class MailSettings
{
    public string Server { get; set; } = "";
    public int Port { get; set; } = 587;
    /// <summary>starttls, ssl, ou none pour un relais interne sans compte.</summary>
    public string Security { get; set; } = "starttls";
    public string User { get; set; } = "";
    public string From { get; set; } = "";
    public string[] To { get; set; } = [];
    /// <summary>Minutes sans réponse avant de prévenir.</summary>
    public int Minutes { get; set; } = 5;
    /// <summary>1 pour lundi, 7 pour dimanche.</summary>
    public int[] Days { get; set; } = [1, 2, 3, 4, 5];
    public TimeOnly Start { get; set; } = new(8, 0);
    /// <summary>00:00 : jusqu'à minuit.</summary>
    public TimeOnly End { get; set; } = new(18, 0);
    public string Trusted { get; set; } = "";
    /// <summary>Écrans déjà signalés, avec leur dernière réponse : un redémarrage du serveur ne renvoie pas le mail.</summary>
    public Dictionary<string, DateTimeOffset> Told { get; set; } = [];
    public DateTimeOffset? LastAt { get; set; }
    public string LastText { get; set; } = "";
    public bool LastFailed { get; set; }

    /// <summary>Dans les heures choisies, et depuis assez longtemps : les écrans qui s'allument à l'ouverture ont le temps de répondre.</summary>
    public bool Watching(DateTime t)
    {
        var m = t.Hour * 60 + t.Minute; int a = Start.Hour * 60 + Start.Minute, b = End == TimeOnly.MinValue ? 1440 : End.Hour * 60 + End.Minute;
        return Days.Contains(t.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)t.DayOfWeek) && m >= (a == 0 ? 0 : a + Minutes) && m < b;
    }
}

record MailEdit(string? Server, int? Port, string? Security, string? User, string? From, string? To, int? Minutes, int[]? Days, TimeOnly Start, TimeOnly End, string? Sealed, string? Trusted);
class MailRefused(string message, string? sha = null, string? subject = null) : Exception(message) { public string? Sha => sha; public string? Subject => subject; }

class Courriel(Store store, string dataDir, ILoggerFactory logs) : BackgroundService
{
    readonly ILogger log = logs.CreateLogger("SignTower");
    readonly DateTimeOffset started = DateTimeOffset.UtcNow;
    public readonly Coffre Secret = new(Path.Combine(dataDir, "cles", "mail.bin"));

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20)); var wait = DateTimeOffset.MinValue;
        while (await timer.WaitForNextTickAsync(stop))
        {
            var now = DateTimeOffset.UtcNow; if (now < wait) continue;
            var (down, back, still, minutes) = store.Read(s =>
            {
                var m = s.Mail; (string, string, DateTimeOffset)[] none = [];
                // Après un redémarrage du serveur, chaque écran a le temps de se présenter.
                if (m.Server == "" || !m.Watching(DateTime.Now) || now - started < TimeSpan.FromMinutes(m.Minutes)) return (none, none, none, 0);
                (string, string, DateTimeOffset)[] Pick(Func<Screen, bool> f) => s.Screens.Where(x => x.LastSeen is not null && f(x)).Select(x => (x.Id, x.Login, x.LastSeen!.Value)).ToArray();
                bool Out(Screen x) => x.LastSeen < now.AddMinutes(-m.Minutes);
                return (Pick(x => Out(x) && !m.Told.ContainsKey(x.Id)), Pick(x => !Out(x) && m.Told.ContainsKey(x.Id)), Pick(x => Out(x) && m.Told.ContainsKey(x.Id)), m.Minutes);
            });
            if (down.Length + back.Length == 0) continue;
            static string Names((string Id, string Name, DateTimeOffset Seen)[] l) => string.Join(", ", l.Select(x => $"« {x.Name} »"));
            static string When(DateTimeOffset t) => t.LocalDateTime is var d && d.Date == DateTime.Today ? $"à {d:HH:mm}" : $"le {d:dd/MM/yyyy} à {d:HH:mm}";
            var text = new StringBuilder("Bonjour,\n\n");
            if (down.Length > 0)
            {
                text.Append(down.Length == 1 ? "Un écran ne répond plus :\n" : $"{down.Length} écrans ne répondent plus :\n");
                foreach (var x in down) text.Append($"  - {x.Item2}, dernière réponse {When(x.Item3)}\n");
                text.Append("\nVérifiez qu'il est allumé et relié au réseau. S'il est seulement coupé du serveur, il continue à afficher ses derniers contenus.\n\n".Replace("qu'il est", down.Length == 1 ? "qu'il est" : "que chacun est"));
            }
            if (back.Length > 0) text.Append(back.Length == 1 ? $"L'écran {Names(back)} répond de nouveau.\n\n" : $"Ces écrans répondent de nouveau : {Names(back)}.\n\n");
            if (still.Length > 0) text.Append($"Toujours sans réponse : {Names(still)}.\n\n");
            text.Append("Ce message est envoyé par SignTower. Les réglages sont dans l'onglet Paramètres.\n");
            var title = down.Length == 1 ? $"SignTower : l'écran {Names(down)} ne répond plus" : down.Length > 1 ? $"SignTower : {down.Length} écrans ne répondent plus" : back.Length == 1 ? $"SignTower : l'écran {Names(back)} répond de nouveau" : $"SignTower : {back.Length} écrans répondent de nouveau";
            try
            {
                await Send(title, text.ToString(), stop);
                store.Write(s =>
                {
                    foreach (var x in down) s.Mail.Told[x.Item1] = x.Item3;
                    foreach (var x in back) s.Mail.Told.Remove(x.Item1);
                    foreach (var k in s.Mail.Told.Keys.Where(k => s.Screens.All(x => x.Id != k)).ToArray()) s.Mail.Told.Remove(k);
                    (s.Mail.LastAt, s.Mail.LastText, s.Mail.LastFailed) = (DateTimeOffset.UtcNow, title["SignTower : ".Length..], false);
                });
                log.LogInformation("Mail envoyé : {Titre}", title);
            }
            catch (MailRefused e)
            {
                wait = now.AddMinutes(5); // rien n'est perdu : le même mail repart plus tard
                if (!store.Read(s => s.Mail.LastFailed && s.Mail.LastText == e.Message)) log.LogWarning("Mail non envoyé : {Raison}", e.Message);
                store.Write(s => { (s.Mail.LastAt, s.Mail.LastText, s.Mail.LastFailed) = (DateTimeOffset.UtcNow, e.Message, true); });
            }
        }
    }

    public async Task Send(string title, string text, CancellationToken stop)
    {
        var c = store.Read(s => new { s.Mail.Server, s.Mail.Port, s.Mail.Security, s.Mail.User, s.Mail.From, s.Mail.To, s.Mail.Trusted });
        if (c.Server == "") throw new MailRefused("L'envoi de mails n'est pas encore réglé.");
        string? password = null; if (c.User != "" && (password = Secret.Read()) is null) throw new MailRefused("Entrez à nouveau le mot de passe du compte.");
        string? sha = null, subject = null;
        using var l = new SmtpClient { Timeout = 20_000, CheckCertificateRevocation = false }; // beaucoup d'autorités internes ne publient pas de liste joignable
        l.ServerCertificateValidationCallback = (_, cert, _, errors) =>
        {
            if (errors == System.Net.Security.SslPolicyErrors.None) return true;
            if (cert is null) return false; sha = Convert.ToHexString(SHA256.HashData(cert.GetRawCertData())); subject = cert.Subject;
            return c.Trusted != "" && c.Trusted.Equals(sha, StringComparison.OrdinalIgnoreCase);
        };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop); limit.CancelAfter(TimeSpan.FromSeconds(40));
        try
        {
            await l.ConnectAsync(c.Server, c.Port, c.Security switch { "ssl" => SecureSocketOptions.SslOnConnect, "none" => SecureSocketOptions.None, _ => SecureSocketOptions.StartTls }, limit.Token);
            if (password is not null) await l.AuthenticateAsync(c.User, password, limit.Token);
            var m = new MimeMessage { Subject = title, Body = new TextPart("plain") { Text = text } }; m.From.Add(new MailboxAddress("SignTower", c.From));
            foreach (var t in c.To) m.To.Add(new MailboxAddress("", t));
            await l.SendAsync(m, limit.Token);
            try { await l.DisconnectAsync(true, limit.Token); } catch (Exception e) when (e is IOException or OperationCanceledException or ProtocolException) { } // le mail est déjà parti
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            throw e switch
            {
                SslHandshakeException when sha is not null => new MailRefused("Windows ne reconnaît pas le certificat de ce serveur. Vérifiez l'empreinte avec votre service informatique avant de l'accepter.", sha, subject),
                SslHandshakeException => new MailRefused("La connexion chiffrée a échoué. Essayez l'autre choix de chiffrement et le port qui va avec."),
                AuthenticationException => new MailRefused("Le serveur refuse ce compte ou ce mot de passe. Avec Gmail ou Microsoft 365, il faut souvent un mot de passe d'application."),
                NotSupportedException when password is null || c.Security == "starttls" => new MailRefused("Ce serveur ne propose pas ce chiffrement. Essayez un autre choix."),
                NotSupportedException => new MailRefused("Ce serveur n'accepte pas de mot de passe. Laissez le compte vide."),
                ServiceNotAuthenticatedException => new MailRefused("Ce serveur demande un compte et un mot de passe."),
                SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted } x => new MailRefused($"Le serveur refuse le destinataire {x.Mailbox?.Address}. Il a répondu : {x.Message}"),
                SmtpCommandException { ErrorCode: SmtpErrorCode.SenderNotAccepted } x => new MailRefused($"Le serveur refuse l'expéditeur. Il a répondu : {x.Message}"),
                SmtpCommandException x => new MailRefused("Le serveur a refusé le mail. Il a répondu : " + x.Message),
                SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } => new MailRefused($"Le serveur « {c.Server} » est introuvable. Vérifiez son nom."),
                SocketException or TimeoutException or OperationCanceledException => new MailRefused($"Le serveur « {c.Server} » ne répond pas sur le port {c.Port}. Vérifiez l'adresse et le pare-feu."),
                _ => new MailRefused("Le mail n'est pas parti : " + e.Message)
            };
        }
    }
}

static class MailApi
{
    public static void Map(RouteGroupBuilder owner, Store store, Courriel mail, Func<HttpContext, string> who, ILogger log)
    {
        static IResult No(string error) => Results.BadRequest(new { error });
        object View() => store.Read(s => new { s.Mail.Server, s.Mail.Port, s.Mail.Security, s.Mail.User, s.Mail.From, s.Mail.To, s.Mail.Minutes, s.Mail.Days, s.Mail.Start, s.Mail.End, s.Mail.Trusted, s.Mail.LastAt, s.Mail.LastText, s.Mail.LastFailed, hasPassword = mail.Secret.Full });
        owner.MapGet("/settings/mail", View);
        owner.MapPut("/settings/mail", (HttpContext c, MailEdit b) =>
        {
            string server = b.Server?.Trim() ?? "", user = b.User?.Trim() ?? "", trusted = b.Trusted?.Trim() ?? "", security = b.Security is "ssl" or "none" ? b.Security : "starttls";
            var port = b.Port is > 0 and < 65536 ? b.Port.Value : security == "ssl" ? 465 : security == "none" ? 25 : 587;
            if (server.Length > 253 || Uri.CheckHostName(server) == UriHostNameType.Unknown) return No("Entrez le nom du serveur de mail. Par exemple : smtp.exemple.fr.");
            if (user.Length > 200 || trusted.Length > 64) return No("Un des champs est trop long.");
            static string? Address(string? t) => t?.Trim() is { Length: > 2 and <= 254 } v && MailboxAddress.TryParse(v, out var a) && a.Address == v && v.Split('@') is [{ Length: > 0 }, { Length: > 0 }] ? v : null;
            if (Address(b.From) is not { } from) return No("L'adresse de l'expéditeur n'est pas valable.");
            var parts = (b.To ?? "").Split([',', ';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (parts.Length is 0 or > 20) return No("Indiquez entre 1 et 20 adresses à prévenir.");
            if (parts.FirstOrDefault(p => Address(p) is null) is { } bad) return No($"L'adresse « {bad} » n'est pas valable.");
            var days = (b.Days ?? []).Where(d => d is >= 1 and <= 7).Distinct().Order().ToArray();
            if (days.Length == 0) return No("Choisissez au moins un jour de surveillance.");
            if (b.End != TimeOnly.MinValue && b.End <= b.Start) return No("L'heure de fin doit venir après l'heure de début.");
            if (user != "" && security == "none") return No("Sans chiffrement, le mot de passe passerait en clair sur le réseau. Choisissez un chiffrement, ou laissez le compte vide.");
            string? password = null;
            if (!string.IsNullOrEmpty(b.Sealed) && (password = SettingsApi.Open(b.Sealed)) is null) return No("Le mot de passe n'a pas pu être lu. Rechargez la page, puis réessayez.");
            // Le mot de passe enregistré ne part jamais vers un autre serveur que celui pour lequel il a été donné.
            var same = store.Read(s => s.Mail.Server.Equals(server, StringComparison.OrdinalIgnoreCase) && s.Mail.Port == port && s.Mail.Security == security && s.Mail.User == user && s.Mail.Trusted == trusted);
            if (user != "" && password is null && !(same && mail.Secret.Full)) return No("Entrez le mot de passe de ce compte.");
            if (user == "") mail.Secret.Forget(); else if (password is not null) mail.Secret.Save(password);
            store.Write(s => { s.Mail = new() { Server = server, Port = port, Security = security, User = user, From = from, To = parts, Minutes = Math.Clamp(b.Minutes ?? 5, 2, 120), Days = days, Start = b.Start, End = b.End, Trusted = trusted, Told = s.Mail.Told, LastAt = s.Mail.LastAt, LastText = s.Mail.LastText, LastFailed = s.Mail.LastFailed }; });
            log.LogInformation("Envoi de mails par {Serveur} réglé par {Qui}", server, who(c));
            return Results.Ok(View());
        });
        owner.MapDelete("/settings/mail", (HttpContext c) => { mail.Secret.Forget(); store.Write(s => { s.Mail = new(); }); log.LogInformation("Envoi de mails arrêté par {Qui}", who(c)); return Results.Ok(View()); });
        owner.MapPost("/settings/mail/test", async (CancellationToken stop) =>
        {
            try
            {
                await mail.Send("SignTower : essai réussi", "Bonjour,\n\nSi vous lisez ce message, SignTower pourra vous prévenir quand un écran ne répond plus.\n", stop);
                store.Write(s => { (s.Mail.LastAt, s.Mail.LastText, s.Mail.LastFailed) = (DateTimeOffset.UtcNow, "mail d'essai", false); });
                return Results.Ok(View());
            }
            catch (MailRefused e) { return Results.BadRequest(new { error = e.Message, sha = e.Sha, subject = e.Subject }); }
        });
    }
}
