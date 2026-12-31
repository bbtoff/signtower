using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory // indispensable quand Windows lance le service depuis System32
});
builder.Host.UseWindowsService(o => o.ServiceName = "SignTower");

var docker = Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true"; // posé par les images de Microsoft
const string AppVersion = "16"; // à augmenter à chaque livraison : les écrans rechargent alors leur page
const long MaxUpload = 2L * 1024 * 1024 * 1024;

var dataDir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(builder.Configuration["DataDir"] ?? "") is { Length: > 0 } chosen ? chosen : Path.Combine(AppContext.BaseDirectory, "data"));
Directory.CreateDirectory(dataDir);
// Choix faits dans la fenêtre d'état. Le fichier est dans les données : une mise à jour ne le touche pas.
builder.Configuration.AddJsonFile(Path.Combine(dataDir, "reglages.json"), optional: true);
var mediaDir = builder.Configuration["MediaDir"] is { Length: > 0 } elsewhere ? Path.GetFullPath(elsewhere) // absent : signalé, jamais recréé vide
    : Directory.CreateDirectory(Path.Combine(dataDir, "media")).FullName;
var captureDir = Directory.CreateDirectory(Path.Combine(dataDir, "captures")).FullName;
var store = new Store(Path.Combine(dataDir, "signtower.json"));
builder.Services.AddSingleton(store);
var https = new Https(dataDir, int.TryParse(builder.Configuration["HttpsPort"], out var wanted) && wanted is > 0 and < 65536 ? wanted : 8443, docker);
var plain = builder.Configuration["urls"] is { Length: > 0 } urls ? urls : "http://0.0.0.0:8085";
builder.WebHost.UseUrls(https.Prepare() ? $"{plain};https://0.0.0.0:{https.Port}" : plain);
builder.WebHost.ConfigureKestrel(k => { k.Limits.MaxRequestBodySize = MaxUpload; k.ConfigureHttpsDefaults(https.Configure); });
builder.Logging.AddProvider(new Journal(Path.Combine(dataDir, "journal.txt")));
builder.Services.AddSingleton<Watch>();
builder.Services.AddHostedService(s => s.GetRequiredService<Watch>());
builder.Services.AddSingleton(s => new Decks(dataDir, builder.Configuration["LibreOffice"], s.GetRequiredService<ILogger<Decks>>()));
builder.Services.AddSingleton(s => new Converter(store, mediaDir, builder.Configuration["FFmpeg"], s.GetRequiredService<Decks>(), s.GetRequiredService<ILogger<Converter>>()));
builder.Services.AddHostedService(s => s.GetRequiredService<Converter>());
builder.Services.AddSingleton(s => new Weather(store, Path.Combine(dataDir, "meteo.json"), builder.Configuration, s.GetRequiredService<ILogger<Weather>>()));
builder.Services.AddHostedService(s => s.GetRequiredService<Weather>());
builder.Services.AddSingleton(s => new Agendas(store, Path.Combine(dataDir, "agendas.json"), builder.Configuration, s.GetRequiredService<ILogger<Agendas>>()));
builder.Services.AddHostedService(s => s.GetRequiredService<Agendas>());
var github = builder.Configuration["GitHubUrl"] is { Length: > 0 } other ? new SignTower.GitHub(dataDir, other) { Open = docker } : new SignTower.GitHub(dataDir) { Open = docker };
builder.Services.AddSingleton(s => new News(github, docker, s.GetRequiredService<ILoggerFactory>()));
builder.Services.AddHostedService(s => s.GetRequiredService<News>());
builder.Services.AddSingleton(s => new Annuaire(store, dataDir, s.GetRequiredService<ILoggerFactory>()));
builder.Services.AddHostedService(s => s.GetRequiredService<Annuaire>());
builder.Services.AddSingleton(s => new Courriel(store, dataDir, s.GetRequiredService<ILoggerFactory>()));
builder.Services.AddHostedService(s => s.GetRequiredService<Courriel>());

builder.Services.AddDataProtection().PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(dataDir, "cles")))
    .SetApplicationName("SignTower");
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "dv_admin";
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.HttpOnly = true;
    o.CookieManager = new TwoCookies();
    o.ExpireTimeSpan = TimeSpan.FromHours(12);
    o.Events.OnValidatePrincipal = async c =>
    {
        // Compte supprimé, droits ou mot de passe changés : la session ne vaut plus rien.
        var u = Me(c.HttpContext, c.Principal);
        if (u is not null && c.Principal!.IsInRole(u.Role)) return;
        c.RejectPrincipal();
        await c.HttpContext.SignOutAsync();
    };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", c => RateLimitPartition.GetFixedWindowLimiter(
        c.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
// Dans un conteneur, personne n'est « sur le serveur » : un code, lisible dans son journal seulement, remplace cette preuve.
var setupCode = docker && store.Read(s => s.Users.Count == 0) ? string.Join('-', RandomNumberGenerator.GetString("ABCDEFGHJKMNPQRSTUVWXYZ23456789", 12).Chunk(4).Select(x => new string(x))) : null;
if (setupCode is not null) Console.WriteLine($"\n  SignTower : première utilisation\n  Code d'installation : {setupCode}\n  Ouvrez la page de gestion et entrez ce code pour créer le compte administrateur.\n");
var watch = app.Services.GetRequiredService<Watch>();
var weather = app.Services.GetRequiredService<Weather>();
var agendas = app.Services.GetRequiredService<Agendas>();
app.Use((c, next) =>
{
    c.Response.Headers.XContentTypeOptions = "nosniff";
    c.Response.Headers.CacheControl = "no-cache";
    c.Response.Headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' https://medias.signtower.example; media-src 'self' https://medias.signtower.example; frame-ancestors 'self'";
    return next();
});
// HttpsLibre : entrée de secours d'un conteneur, où l'adresse localhost n'existe pas.
HttpsApi.Guard(app, store, https, c => IsLocal(c) || builder.Configuration["HttpsLibre"] == "true");
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

var hasher = new PasswordHasher<string>();
var fakeHash = hasher.HashPassword("", "x");
// ---------- Connexion ----------
app.MapGet("/api/me", (HttpContext c) => new
{
    setup = store.Read(s => s.Users.Count == 0),
    local = docker || IsLocal(c), docker,
    version = typeof(Store).Assembly.GetName().Version!.ToString(3),
    connected = Me(c) is not null
});

app.MapPost("/api/setup", async (HttpContext c, FirstUser b) =>
{
    // Le premier compte ne se crée que depuis le serveur, pour que personne d'autre sur le réseau ne passe devant.
    if (!docker && !IsLocal(c)) return Results.StatusCode(403);
    if (docker && (setupCode is null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Letters(setupCode)), Encoding.UTF8.GetBytes(Letters(b.Code)))))
        return Results.BadRequest(new { error = "Ce n'est pas le bon code d'installation. Il est dans le journal du conteneur, et change à chaque démarrage." });
    if (Refusal(b.Login, b.Password) is { } no) return Results.BadRequest(new { error = no });
    var u = NewUser(b.Login!, b.Password!, "admin");
    if (!store.Write(s => { if (s.Users.Count > 0) return false; s.Users.Add(u); return true; })) return Results.Conflict();
    await SignIn(c, u);
    return Results.NoContent();
}).RequireRateLimiting("login");

app.MapPost("/api/login", async (HttpContext c, Credentials b) =>
{
    var u = store.Read(s => s.Users.Find(u => u.Login.Equals(b.Login?.Trim(), StringComparison.OrdinalIgnoreCase)));
    var ok = hasher.VerifyHashedPassword("", u?.PasswordHash ?? fakeHash, b.Password ?? "") != PasswordVerificationResult.Failed;
    if (u is null || !ok) return Results.Unauthorized();
    await SignIn(c, u);
    return Results.NoContent();
}).RequireRateLimiting("login");

app.MapPost("/api/logout", (HttpContext c) => c.SignOutAsync());

var clientSetup = Path.Combine(AppContext.BaseDirectory, "client", "SignTower-Client.exe");
var tvSetup = Path.Combine(AppContext.BaseDirectory, "client", "SignTower-TV.apk");
var posteSetup = Path.Combine(AppContext.BaseDirectory, "client", "SignTower-Poste.exe");
var release = new Release(clientSetup, Path.Combine(dataDir, "cles", "mises-a-jour.pem"));

// Adresse du serveur vue du réseau, quand il ne peut pas la connaître lui-même : conteneur, nom DNS.
var outside = builder.Configuration["AdresseEcrans"]?.Trim().TrimEnd('/') is { Length: > 0 } given ? given.Contains("://") ? given : "http://" + given : null;
// ---------- Administration ----------
const string NotYours = "Vous ne gérez pas cet écran.";
var admin = app.MapGroup("/api/admin").RequireAuthorization();
var edit = admin.MapGroup("").RequireAuthorization(p => p.RequireRole("admin", "editor")); // les contenus
var plan = admin.MapGroup("").RequireAuthorization(p => p.RequireRole("admin", "editor", "contributor")); // tout sauf la lecture seule

admin.MapGet("/state", (HttpContext c) => Me(c) is not { } me ? Results.Unauthorized() : Results.Ok(store.Read(s => new
{
    me = new { me.Id, me.Login, me.Role, me.Everywhere, me.Asks },
    users = me.Admin ? s.Users.Select(x => new { x.Id, x.Login, x.Role, x.ScreenIds, x.NeedsApproval, messages = s.Pc.Alerters.Contains(x.Id) ? "alert" : s.Pc.Messengers.Contains(x.Id) ? "inform" : "none" }).ToArray() : [],
    proposals = s.Proposals.Where(p => p.AuthorId == me.Id || me.Admin && p.Refusal is null).Select(p => p.View(s)).ToArray(),
    folders = s.Folders.ToArray(),
    weather = weather.All(),
    agendas = s.Agendas.Select(a => new { a.Id, a.Name, error = agendas.Error(a.Id), at = agendas.At(a.Id), events = agendas.Get(a.Id) ?? [] }).ToArray(), // jamais l'adresse
    clientSetup = File.Exists(clientSetup),
    tvSetup = File.Exists(tvSetup), posteSetup = File.Exists(posteSetup), docker, address = outside,
    certificate = c.User.IsInRole("admin") && s.HttpsOnly && https.Certificate is { } x509 && x509.NotAfter < DateTime.Now.AddDays(60) ? x509.NotAfter : (DateTime?)null,
    pc = PosteApi.Summary(s, c.User),
    version = typeof(Store).Assembly.GetName().Version!.ToString(3),
    now = DateTime.Now.ToString("yyyy-MM-ddTHH:mm"),
    weatherContact = c.User.IsInRole("admin") ? s.WeatherContact : null,
    weatherReady = s.WeatherContact is not null,
    slots = s.Slots.Where(p => me.Everywhere || p.ScreenIds.Any(me.Manages)).Select(p => new { may = MayChange(me, p), p.Id, p.Title, p.OwnerId, owner = s.Users.Find(u => u.Id == p.OwnerId)?.Login, p.ScreenIds, p.LayoutId, p.Scene, p.Repeat, p.Date, p.Until, p.Days, p.From, p.To, finished = p.Finished(DateTime.Now) }).ToArray(),
    media = s.Media.Select(m => new { m.Id, m.Name, m.Kind, m.Files, m.FolderId, m.Size, m.Added, m.Status, m.Progress, m.Error, m.ReplacesId, m.Deck, m.Note, m.Until, expired = m.Ends <= DateTimeOffset.Now }).ToArray(),
    brand = s.Brand,
    playlists = s.Playlists.Select(p => s.Proposals.Find(x => x.AuthorId == me.Id && x.Kind == "playlist" && x.TargetId == p.Id)?.Playlist ?? p).ToArray(), // chacun retrouve sa version proposée
    layouts = s.Layouts.Select(l => new { l.Id, l.Name, l.Draft, published = l.Published is not null, changed = l.Changed, elsewhere = s.Showing(l).Any(x => !me.Manages(x.Id)) }).ToArray(),
    screens = s.Screens.Where(x => me.Manages(x.Id)).Select(x => new
    {
        x.Id, x.Login, x.LayoutId, placeId = s.Pc.Places.Find(p => p.ScreenIds.Contains(x.Id))?.Id, slotId = s.Current(x.Id, DateTime.Now)?.Id, x.IntervalMinutes, x.Version, x.LastSeen, x.LastCapture, x.CaptureRequested, x.UpdateRequested, x.Update,
        online = x.LastSeen > DateTimeOffset.UtcNow.AddSeconds(-30)
    }).ToArray()
})));

admin.MapGet("/alerts", (HttpContext c) => store.Read(s => Me(c) is { } me ? watch.Lost(s).Where(a => me.Manages(a.Id)).ToArray() : []));

plan.MapPost("/media", async (HttpContext c, Converter converter, string name, string? folder, string? replaces, CancellationToken ct) =>
{
    var ext = Path.GetExtension(name).ToLowerInvariant();
    string[] unused = [];
    var limited = c.User.IsInRole("contributor");
    if (limited && replaces is not null) return Results.StatusCode(403);
    if (replaces is not null && store.Read(s => s.Frozen(Me(c)!, x => x.Shows(s, replaces), "Ce fichier")) is { } frozen) return Refused(frozen);
    if (replaces is not null && Me(c)!.Asks) return Refused("Vos contenus attendent une validation : importez la nouvelle version comme un nouveau fichier, puis proposez-la.");
    if (Converter.KindOf(ext) is not { } kind)
        return Results.BadRequest(new { error = "Ce type de fichier n'est pas pris en charge. Utilisez une image, une vidéo, un PDF ou une présentation." });
    var id = Guid.NewGuid().ToString("N");
    var item = new Media { Id = id, Name = Clean(Path.GetFileNameWithoutExtension(name)) ?? "Sans nom", Kind = kind, Status = "waiting", Source = id + ".source" + ext, Deck = Decks.Handles(ext),
        Note = ext == ".key" ? "Fichier Keynote : vérifiez le rendu. S'il n'est pas fidèle, exportez-le en PDF depuis Keynote et utilisez Remplacer." : null };
    if (!Directory.Exists(mediaDir)) return Results.Json(new { error = "Le dossier des médias est introuvable sur le serveur. Prévenez un administrateur." }, statusCode: 503);
    var path = Path.Combine(mediaDir, item.Source);
    try
    {
        await using (var f = File.Create(path)) await c.Request.Body.CopyToAsync(f, ct);
        item.Size = new FileInfo(path).Length;
        if (item.Size == 0) { File.Delete(path); return Results.BadRequest(new { error = "Ce fichier est vide." }); }
        await converter.Prepare(item, ct); // un fichier déjà compatible est disponible tout de suite
    }
    catch { DeleteFiles(id); throw; }
    store.Write(s =>
    {
        var target = s.Media.Find(m => m.Id == replaces);
        item.ReplacesId = target?.Id;
        item.FolderId = target?.FolderId ?? s.Folders.Find(f => f.Id == folder)?.Id;
        if (limited && Me(c) is { } author) // ses envois se rangent seuls, dans un dossier à son nom
        {
            var own = s.Folders.Find(f => f.ParentId is null && f.Name.Equals(author.Login, StringComparison.CurrentCultureIgnoreCase));
            if (own is null) s.Folders.Add(own = new Folder { Id = Guid.NewGuid().ToString("N"), Name = author.Login });
            item.FolderId = own.Id;
        }
        s.Media.Insert(0, item);
        if (item.Status == "ready") unused = s.Settle(item);
    });
    converter.Remove(unused);
    if (item.Status == "waiting") converter.Enqueue(id);
    return Results.Ok(new { item.Id, item.Name, item.Status });
});

edit.MapPost("/media/move", (Move b) => store.Write(s =>
{
    if (b.FolderId is not null && s.Folders.All(f => f.Id != b.FolderId)) return false;
    foreach (var m in s.Media.Where(m => b.Ids.Contains(m.Id))) m.FolderId = b.FolderId;
    return true;
}) ? Results.NoContent() : Results.NotFound());

edit.MapPost("/media/{id}/retry", (string id, Converter converter) =>
{
    if (!store.Write(s =>
    {
        if (s.Media.Find(m => m.Id == id) is not { Status: "failed", Source: not null } m) return false;
        m.Status = "waiting"; m.Error = null; m.Progress = 0; return true;
    })) return Results.NotFound();
    converter.Enqueue(id);
    return Results.NoContent();
});

// ---------- Actions de l'explorateur de fichiers ----------
edit.MapPost("/items/move", (Items b) => store.Write(s =>
{
    if (b.FolderId is not null && s.Folders.All(f => f.Id != b.FolderId)) return Results.NotFound();
    for (var p = b.FolderId; p is not null; p = s.Folders.Find(f => f.Id == p)?.ParentId)
        if (b.Folders.Contains(p)) return Results.BadRequest(new { error = "Un dossier ne peut pas être rangé dans lui-même." });
    var moved = s.Folders.Where(f => b.Folders.Contains(f.Id)).ToArray();
    // On refuse tout avant de déplacer quoi que ce soit.
    foreach (var f in moved)
        if (s.Folders.Any(o => o.Id != f.Id && !b.Folders.Contains(o.Id) && o.ParentId == b.FolderId && Same(o.Name, f.Name)) || moved.Any(o => o.Id != f.Id && Same(o.Name, f.Name)))
            return Results.Conflict(new { error = $"Un dossier « {f.Name} » existe déjà à cet endroit." });
    foreach (var f in moved) f.ParentId = b.FolderId;
    foreach (var m in s.Media.Where(m => b.Ids.Contains(m.Id))) m.FolderId = b.FolderId;
    return Results.NoContent();
}));

edit.MapPost("/items/copy", (Items b) =>
{
    if (!Directory.Exists(mediaDir)) return Results.Json(new { error = "Le dossier des médias est introuvable sur le serveur." }, statusCode: 503);
    // Le plan des copies d'abord, les fichiers ensuite, puis l'enregistrement : un disque plein ne laisse rien à moitié.
    var (media, folders, error) = store.Read(s =>
    {
        if (b.FolderId is not null && s.Folders.All(f => f.Id != b.FolderId)) return ([], [], "Ce dossier n'existe plus.");
        for (var p = b.FolderId; p is not null; p = s.Folders.Find(f => f.Id == p)?.ParentId)
            if (b.Folders.Contains(p)) return ([], [], "Un dossier ne peut pas être copié dans lui-même.");
        List<(Media From, Media To)> files = []; List<Folder> made = [];
        void File(Media m, string? into, bool rename) { if (m is { Status: "ready", ReplacesId: null }) files.Add((m, Twin(m, into, rename ? Free(m.Name, n => s.Media.Any(x => x.FolderId == into && Same(x.Name, n)) || files.Any(x => x.To.FolderId == into && Same(x.To.Name, n))) : m.Name))); }
        void Tree(Folder f, string? into, bool rename)
        {
            var g = new Folder { Id = Guid.NewGuid().ToString("N"), ParentId = into, Name = rename ? Free(f.Name, n => s.Folders.Concat(made).Any(x => x.ParentId == into && Same(x.Name, n))) : f.Name };
            made.Add(g);
            foreach (var m in s.Media.Where(m => m.FolderId == f.Id)) File(m, g.Id, false);
            foreach (var k in s.Folders.Where(k => k.ParentId == f.Id)) Tree(k, g.Id, false);
        }
        foreach (var f in s.Folders.Where(f => b.Folders.Contains(f.Id))) Tree(f, b.FolderId, true);
        foreach (var m in s.Media.Where(m => b.Ids.Contains(m.Id))) File(m, b.FolderId, true);
        return (files, made, (string?)null);
    });
    if (error is not null) return Results.BadRequest(new { error });
    try
    {
        foreach (var (from, to) in media)
            for (var i = 0; i < from.Files.Length; i++) File.Copy(Path.Combine(mediaDir, from.Files[i]), Path.Combine(mediaDir, to.Files[i]));
    }
    catch (IOException)
    {
        foreach (var (_, to) in media) DeleteFiles(to.Id);
        return Results.Json(new { error = "La copie a échoué. Vérifiez la place libre sur le serveur." }, statusCode: 507);
    }
    store.Write(s => { s.Folders.AddRange(folders); s.Media.InsertRange(0, media.Select(m => m.To)); });
    return Results.Ok(new { copied = media.Count });

    static Media Twin(Media m, string? folder, string name)
    {
        var id = Guid.NewGuid().ToString("N");
        return new Media { Id = id, Name = name, Kind = m.Kind, FolderId = folder, Size = m.Size, Deck = m.Deck, Note = m.Note, Files = m.Files.Select((f, i) => id + (m.Files.Length > 1 ? "-" + (i + 1) : "") + Path.GetExtension(f)).ToArray() };
    }
    static string Free(string name, Func<string, bool> taken)
    {
        if (!taken(name)) return name;
        var other = name + " - Copie";
        for (var i = 2; taken(other); i++) other = $"{name} - Copie ({i})";
        return other;
    }
});

edit.MapPost("/items/delete", (Items b, Converter converter) =>
{
    List<string> files = []; List<Media> gone = [];
    var r = store.Write(s =>
    {
        // Un dossier est supprimé avec son contenu, sauf ce qui est encore affiché quelque part.
        var inside = new HashSet<string>(b.Folders);
        while (s.Folders.Where(f => f.ParentId is not null && inside.Contains(f.ParentId) && !inside.Contains(f.Id)).ToArray() is { Length: > 0 } more) foreach (var f in more) inside.Add(f.Id);
        List<object> kept = [];
        foreach (var m in s.Media.Where(m => b.Ids.Contains(m.Id) || m.FolderId is not null && inside.Contains(m.FolderId)).ToArray())
            if (UsedBy(s, m.Id) is { Length: > 0 } where) kept.Add(new { m.Name, where });
            else { gone.Add(m); files.AddRange(m.Files); s.Media.Remove(m); }
        var removed = 0;
        while (s.Folders.Where(f => inside.Contains(f.Id) && s.Media.All(m => m.FolderId != f.Id) && s.Folders.All(k => k.ParentId != f.Id)).ToArray() is { Length: > 0 } empty)
            foreach (var f in empty) { s.Folders.Remove(f); if (b.Folders.Contains(f.Id)) removed++; }
        return new { deleted = removed + gone.Count(m => b.Ids.Contains(m.Id)), kept };
    });
    foreach (var m in gone) { converter.Cancel(m.Id); DeleteFiles(m.Id); }
    converter.Remove([.. files]);
    return Results.Ok(r);
});

// ---------- Agendas ----------
edit.MapPost("/agendas", async (AgendaEdit b, CancellationToken ct) =>
{
    var (path, error) = Agendas.Check(b.Address);
    if (path is null) return Results.BadRequest(new { error });
    if (store.Read(s => s.Agendas.Count) >= 20) return Results.BadRequest(new { error = "Vingt agendas au maximum." });
    var a = new Agenda { Id = Guid.NewGuid().ToString("N"), Name = Clean(b.Name) ?? "Agenda", Path = path };
    if (await agendas.Refresh(a.Id, path, ct) is { } no) { agendas.Forget(a.Id); return Results.BadRequest(new { error = no }); }
    store.Write(s => s.Agendas.Add(a));
    return Results.Ok(new { a.Id });
});
edit.MapDelete("/agendas/{id}", (string id) =>
{
    var used = store.Write(s =>
    {
        var u = s.Layouts.Where(l => l.Scenes.Any(d => d.Zones.Any(z => z.AgendaId == id))).Select(l => l.Name).ToArray();
        if (u.Length == 0) s.Agendas.RemoveAll(a => a.Id == id);
        return u;
    });
    if (used.Length > 0) return Used("Cet agenda", used);
    agendas.Forget(id);
    return Results.NoContent();
});

// ---------- Météo ----------
admin.MapGet("/cities", (string q) => Cities.Search(q));

// ---------- Dossiers ----------
edit.MapPost("/folders", (FolderEdit b) => SaveFolder(null, b));
edit.MapPut("/folders/{id}", (string id, FolderEdit b) => SaveFolder(id, b));
edit.MapDelete("/folders/{id}", (string id) => store.Write(s =>
{
    if (s.Media.Any(m => m.FolderId == id) || s.Folders.Any(f => f.ParentId == id)) return false;
    s.Folders.RemoveAll(f => f.Id == id); return true;
}) ? Results.NoContent() : Results.Conflict(new { error = "Ce dossier n'est pas vide. Déplacez ou supprimez d'abord son contenu." }));

edit.MapPut("/media/{id}", (string id, Named b) => store.Write(s =>
{
    if (s.Media.Find(m => m.Id == id) is not { } m || Clean(b.Name) is not { } name) return false;
    m.Name = name; return true;
}) ? Results.NoContent() : Results.BadRequest(new { error = "Nom invalide." }));

// Dernier jour d'affichage, ou rien pour ne jamais retirer.
edit.MapPost("/media/until", (HttpContext c, Expiry b) => b.Until < DateOnly.FromDateTime(DateTime.Now) ? Results.BadRequest(new { error = "Cette date est déjà passée." })
    : store.Write(s =>
    {
        foreach (var m in b.Ids) if (s.Frozen(Me(c)!, x => x.Shows(s, m), "Ce fichier", true) is { } frozen) return Refused(frozen);
        foreach (var m in s.Media.Where(m => b.Ids.Contains(m.Id))) m.Until = b.Until;
        return Results.NoContent();
    }));

edit.MapDelete("/media/{id}", (string id, Converter converter) =>
{
    string[] files = [];
    var used = store.Write(s =>
    {
        files = s.Media.Find(m => m.Id == id)?.Files ?? [];
        var u = UsedBy(s, id);
        if (u.Length == 0) s.Media.RemoveAll(m => m.Id == id);
        return u;
    });
    if (used.Length > 0) return Used("Ce média", used);
    converter.Cancel(id);
    DeleteFiles(id);
    converter.Remove(files); // après un remplacement, leur nom ne suit plus celui du média
    return Results.NoContent();
});

// ---------- Listes de lecture ----------
edit.MapPost("/playlists", (Named b) =>
{
    var p = new Playlist { Id = Guid.NewGuid().ToString("N"), Name = Clean(b.Name) ?? "Nouvelle liste" };
    store.Write(s => s.Playlists.Add(p));
    return p;
});

edit.MapPut("/playlists/{id}", (HttpContext c, string id, Playlist b) => SaveList(c, id, _ => b));
edit.MapPost("/playlists/{id}/add", (HttpContext c, string id, Move b) => SaveList(c, id, p => new Playlist { Name = p.Name, Items = [.. p.Items, .. b.Ids.Select(i => new PlaylistItem { MediaId = i })] }));
edit.MapPost("/playlists/{id}/copy", (string id) => store.Write(s =>
{
    if (s.Playlists.Find(p => p.Id == id) is not { } p) return Results.NotFound();
    var twin = new Playlist { Id = Guid.NewGuid().ToString("N"), Name = CopyName(p.Name), Items = [.. p.Items.Select(i => new PlaylistItem { MediaId = i.MediaId, Seconds = i.Seconds, Pages = i.Pages })] };
    s.Playlists.Add(twin);
    return Results.Ok(new { twin.Id });
}));

edit.MapDelete("/playlists/{id}", (string id) =>
{
    var used = store.Write(s =>
    {
        var u = s.Layouts.Where(l => l.Scenes.Any(d => d.Zones.Any(z => z.PlaylistId == id))).Select(l => l.Name).ToArray();
        if (u.Length == 0) { s.Playlists.RemoveAll(p => p.Id == id); s.Proposals.RemoveAll(p => p.TargetId == id); }
        return u;
    });
    return used.Length > 0 ? Used("Cette liste", used) : Results.NoContent();
});

// ---------- Compositions ----------
edit.MapPost("/layouts", (Named b) =>
{
    var l = new Layout { Id = Guid.NewGuid().ToString("N"), Name = Clean(b.Name) ?? "Composition" };
    l.Draft.Zones.Add(new Zone { Id = Guid.NewGuid().ToString("N"), W = 100, H = 100 });
    store.Write(s => s.Layouts.Add(l));
    return new { l.Id };
});

edit.MapPut("/layouts/{id}", (string id, LayoutEdit b) => store.Write(s =>
{
    if (s.Layouts.Find(l => l.Id == id) is not { } l) return false;
    l.Name = Clean(b.Name) ?? l.Name;
    l.Draft = b.Draft.Checked(s);
    return true;
}) ? Results.NoContent() : Results.NotFound());

edit.MapPost("/layouts/{id}/copy", (string id) => store.Write(s =>
{
    if (s.Layouts.Find(l => l.Id == id) is not { } l) return Results.NotFound();
    var twin = new Layout { Id = Guid.NewGuid().ToString("N"), Name = CopyName(l.Name), Draft = l.Draft.Copy() };
    s.Layouts.Add(twin);
    return Results.Ok(new { twin.Id });
}));

edit.MapPost("/layouts/{id}/publish", (HttpContext c, string id, PublishTo b) => store.Write(s =>
{
    var me = Me(c)!;
    if (s.Layouts.Find(l => l.Id == id) is not { } l) return Results.NotFound();
    if (b.ScreenIds.Any(x => !me.Manages(x))) return Refused(NotYours);
    if (Elsewhere(s, l, me) is { } no) return Refused(no);
    if (!me.Asks) { Publish(s, l, l.Draft.Copy(), b.ScreenIds, me); return Results.NoContent(); }
    if (l.Draft.Zones.All(z => z.Type == "empty")) return Results.BadRequest(new { error = "Cette composition est vide." });
    return Propose(s, new Proposal { Kind = "layout", TargetId = id, Title = l.Name, Scene = l.Draft.Copy(), ScreenIds = [.. b.ScreenIds.Where(x => s.Screens.Any(y => y.Id == x)).Distinct()] }, me);
}));

edit.MapDelete("/layouts/{id}", (string id) =>
{
    var used = store.Write(s =>
    {
        var u = s.Screens.Where(x => x.LayoutId == id).Select(x => x.Login)
            .Concat(s.Slots.Where(p => p.LayoutId == id && !p.Finished(DateTime.Now)).Select(p => "programmation « " + p.Title + " »")).ToArray();
        if (u.Length == 0) { s.Layouts.RemoveAll(l => l.Id == id); s.Proposals.RemoveAll(p => p.TargetId == id); }
        return u;
    });
    return used.Length > 0 ? Results.Conflict(new { error = "Cette composition est encore utilisée : " + string.Join(", ", used) + "." }) : Results.NoContent();
});

edit.MapGet("/layouts/{id}/preview", (string id) => store.Read(s => s.Layouts.Find(l => l.Id == id)?.Draft.Resolve(s, weather, agendas)) is { } r
    ? Results.Ok(new { app = AppVersion, scene = r }) : Results.NotFound());

// ---------- Gestion des écrans ----------
// ---------- Programmation ----------
plan.MapPost("/slots", (HttpContext c, Slot b) => SaveSlot(c, null, b));
plan.MapPut("/slots/{id}", (HttpContext c, string id, Slot b) => SaveSlot(c, id, b));
plan.MapDelete("/slots/{id}", (HttpContext c, string id) => store.Write(s =>
{
    if (s.Slots.Find(p => p.Id == id) is not { } p) return Results.NotFound();
    if (Me(c) is not { } me || !MayChange(me, p)) return Refused("Cette programmation n'est pas à vous, ou elle passe aussi sur un écran que vous ne gérez pas.");
    if (me.Asks && p.OwnerId != me.Id) return Refused("Seul un administrateur peut supprimer la programmation d'une autre personne.");
    s.Slots.Remove(p); s.Proposals.RemoveAll(x => x.TargetId == id);
    return Results.NoContent();
}));

var owner = admin.MapGroup("").RequireAuthorization(p => p.RequireRole("admin"));
// Le plus simple : l'adresse et le PIN affichés sur l'écran. L'identifiant reste pour les écrans que le serveur ne peut pas joindre.
var ajout = new Ajout(store, release, new Uri(plain.Split(';')[0].Replace("*", "localhost").Replace("+", "localhost")).Port, p => hasher.HashPassword("", p), app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SignTower"));
owner.MapPost("/screens/join", (HttpContext c, ScreenJoin b, CancellationToken stop) => ajout.Join(b, Known(c), stop));
app.MapPost("/api/screen/ajout", (JoinCode b) => ajout.Take(b)).RequireRateLimiting("login");
owner.MapPost("/screens", (Credentials b) =>
{
    var login = b.Login?.Trim() ?? "";
    if (login.Length is 0 or > 60 || b.Password is not { Length: >= 8 })
        return Results.BadRequest(new { error = "Il faut un identifiant et un mot de passe d'au moins 8 caractères." });
    var screen = new Screen { Id = Guid.NewGuid().ToString("N"), Login = login, PasswordHash = hasher.HashPassword("", b.Password) };
    return store.Write(s => Ajout.Add(s, screen)) ? Results.NoContent() : Results.Conflict(new { error = "Cet identifiant existe déjà." });
});

edit.MapPut("/screens/{id}", (HttpContext c, string id, ScreenSettings b) => store.Write(s =>
{
    var x = s.Screens.Find(x => x.Id == id);
    if (x is null) return Results.NotFound();
    if (Me(c) is not { } me || !me.Manages(id)) return Refused(NotYours);
    if (me.Asks && b.LayoutId != x.LayoutId) return Refused("Vos contenus attendent une validation. Ouvrez la composition et cliquez sur Proposer.");
    x.IntervalMinutes = Math.Clamp(b.IntervalMinutes, 1, 1440);
    x.LayoutId = s.Layouts.Find(l => l.Id == b.LayoutId && l.Published is not null)?.Id;
    return Results.NoContent();
}));

// Un écran est dans un seul lieu : le nouveau remplace l'ancien.
owner.MapPut("/screens/{id}/place", (string id, ScreenPlace b) => store.Write(s =>
{
    if (!s.Screens.Any(x => x.Id == id) || b.PlaceId is not null && !s.Pc.Places.Any(p => p.Id == b.PlaceId)) return false;
    foreach (var p in s.Pc.Places) p.ScreenIds = p.Id == b.PlaceId ? [.. p.ScreenIds.Where(x => x != id), id] : p.ScreenIds.Where(x => x != id).ToArray();
    return true;
}) ? Results.NoContent() : Results.NotFound());

edit.MapPost("/screens/{id}/capture", (HttpContext c, string id) => store.Write(s =>
{
    var x = s.Screens.Find(x => x.Id == id);
    if (x is null || Me(c)?.Manages(id) != true) return false;
    x.CaptureRequested = true; return true;
}) ? Results.NoContent() : Results.NotFound());

// Un administrateur seulement : le PC remplace alors son programme.
owner.MapPost("/screens/update", (PublishTo b) =>
{
    if (release.Manifest() is null) return Results.Conflict(new { error = "L'installateur du client n'est pas sur ce serveur." });
    store.Write(s => { foreach (var x in s.Screens.Where(x => b.ScreenIds.Contains(x.Id) && x.Version != release.Version)) { x.UpdateRequested = true; x.UpdateBefore = x.Update; } });
    return Results.NoContent();
});

owner.MapDelete("/screens/{id}", (string id) =>
{
    if (!store.Write(s =>
    {
        foreach (var p in s.Slots) p.ScreenIds = p.ScreenIds.Where(x => x != id).ToArray();
        s.Slots.RemoveAll(p => p.ScreenIds.Length == 0);
        foreach (var p in s.Pc.Places) p.ScreenIds = p.ScreenIds.Where(x => x != id).ToArray();
        foreach (var u in s.Users) u.ScreenIds = u.ScreenIds?.Where(x => x != id).ToArray(); // une liste vidée reste une liste : jamais « tous »
        foreach (var p in s.Proposals) { p.ScreenIds = p.ScreenIds.Where(x => x != id).ToArray(); if (p.Slot is { } q) q.ScreenIds = q.ScreenIds.Where(x => x != id).ToArray(); }
        return s.Screens.RemoveAll(x => x.Id == id) > 0;
    })) return Results.NotFound();
    File.Delete(Path.Combine(captureDir, id + ".jpg"));
    return Results.NoContent();
});

admin.MapGet("/screens/{id}/capture.jpg", (HttpContext c, string id) =>
{
    if (Me(c)?.Manages(id) != true || !store.Read(s => s.Screens.Any(x => x.Id == id))) return Results.NotFound();
    var path = Path.Combine(captureDir, id + ".jpg");
    return File.Exists(path) ? Results.File(path, "image/jpeg") : Results.NotFound();
});

// ---------- Validation ----------
owner.MapPost("/proposals/{id}/accept", (string id, Answer b) => Accept(id, b.Mark));
owner.MapPost("/proposals/{id}/refuse", (string id, Answer b) => store.Write(s =>
{
    if (s.Proposals.Find(p => p.Id == id) is not { Refusal: null } p) return false;
    p.Refusal = b.Note?.Trim() is { Length: > 0 } n ? n[..Math.Min(n.Length, 300)] : "";
    return true;
}) ? Results.NoContent() : Results.NotFound());
admin.MapDelete("/proposals/{id}", (HttpContext c, string id) => store.Write(s => s.Proposals.RemoveAll(p => p.Id == id && p.AuthorId == Me(c)?.Id) > 0) ? Results.NoContent() : Results.NotFound());

// ---------- Utilisateurs ----------
owner.MapPost("/users", (UserEdit b) =>
{
    if (Refusal(b.Login, b.Password) is { } no) return Results.BadRequest(new { error = no });
    var u = NewUser(b.Login!, b.Password!, Role(b.Role) ?? "editor");
    return store.Write(s =>
    {
        if (s.Users.Any(x => x.Login.Equals(u.Login, StringComparison.OrdinalIgnoreCase))) return false;
        s.Users.Add(u); SetRights(s, u, b); return true;
    }) ? Results.NoContent() : Results.Conflict(new { error = "Cet identifiant existe déjà." });
});

owner.MapPut("/users/{id}", (string id, UserEdit b) =>
{
    if (b.Password is not null && Refusal("x", b.Password) is { } no) return Results.BadRequest(new { error = no });
    var hash = b.Password is null ? null : hasher.HashPassword("", b.Password);
    return ChangeUser(id, Role(b.Role) is not (null or "admin"), (s, u) =>
    {
        u.Role = Role(b.Role) ?? u.Role;
        SetRights(s, u, b);
        if (hash is not null) { u.PasswordHash = hash; u.Stamp = Guid.NewGuid().ToString("N"); }
    });
});

owner.MapDelete("/users/{id}", (string id) => ChangeUser(id, true, null));

owner.MapPut("/weather", (WeatherSettings b) =>
{
    var v = b.Contact?.Trim() ?? "";
    if (v.Length is < 6 or > 100 || v.Any(ch => ch is <= ' ' or > '~' or '(' or ')') || !(v.Contains('@') || v.StartsWith("https://")))
        return Results.BadRequest(new { error = "Indiquez une adresse e-mail, ou l'adresse d'un site commençant par https://." });
    store.Write(s => { s.WeatherContact = v; });
    return Results.NoContent();
});

admin.MapPut("/me/password", async (HttpContext c, PasswordChange b) =>
{
    var me = Me(c)!;
    if (hasher.VerifyHashedPassword("", me.PasswordHash, b.Current ?? "") == PasswordVerificationResult.Failed)
        return Results.BadRequest(new { error = "Le mot de passe actuel est incorrect." });
    if (Refusal("x", b.Password) is { } no) return Results.BadRequest(new { error = no });
    var hash = hasher.HashPassword("", b.Password!);
    store.Write(s => { me.PasswordHash = hash; me.Stamp = Guid.NewGuid().ToString("N"); });
    await SignIn(c, me);
    return Results.NoContent();
}).RequireRateLimiting("login");

// ---------- Installateur du client, à ouvrir depuis le PC de l'écran ----------
// Adresse courte à mettre en favori : la page d'urgence s'ouvre directement.
app.MapGet("/alerte", () => Results.Redirect("/#urgence"));
app.MapGet("/client", () => File.Exists(clientSetup) ? Results.File(clientSetup, "application/octet-stream", "SignTower-Client.exe")
    : Results.NotFound("L'installateur du client n'est pas sur ce serveur."));

app.MapGet("/poste", () => File.Exists(posteSetup) ? Results.File(posteSetup, "application/octet-stream", $"SignTower-Poste-{release.Version}.exe")
    : Results.NotFound("L'installateur pour les PC n'est pas sur ce serveur."));

// Application pour TV Android, à ouvrir depuis la TV. Android n'accepte ensuite que des mises à jour signées par la même clé.
app.MapGet("/tv", () => File.Exists(tvSetup) ? Results.File(tvSetup, "application/vnd.android.package-archive", "SignTower-TV.apk")
    : Results.NotFound("L'application TV n'est pas sur ce serveur."));

// Version, taille et empreinte de cet installateur, signées par ce serveur : le PC refuse tout autre fichier.
app.MapGet("/client/version", () => release.Manifest() is { } m ? Results.Ok(m) : Results.NotFound());
app.MapGet("/client/cle", () => Results.Text(release.PublicKey));

// ---------- État, pour la fenêtre du PC serveur seulement ----------
var news = app.Services.GetRequiredService<News>();
var started = DateTimeOffset.UtcNow;
SettingsApi.Map(owner, github, news, () => new
{
    docker, version = typeof(Store).Assembly.GetName().Version!.ToString(3), machine = Environment.MachineName, started, dataDir, mediaDir, mediaOk = Directory.Exists(mediaDir),
    freeBytes = Directory.Exists(mediaDir) ? new DriveInfo(mediaDir).AvailableFreeSpace : 0, mediaBytes = store.Read(s => s.Media.Sum(m => m.Size)),
    videos = app.Services.GetRequiredService<Converter>().Ready, decks = app.Services.GetRequiredService<Decks>().Program is not null
}, Path.Combine(dataDir, "journal.txt"), c => Me(c)?.Login ?? "?", app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SignTower"));
LdapApi.Map(owner, store, app.Services.GetRequiredService<Annuaire>(), c => Me(c)?.Login ?? "?", app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SignTower"));
HttpsApi.Map(owner, store, https, c => Me(c)?.Login ?? "?", app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SignTower"));
MailApi.Map(owner, store, app.Services.GetRequiredService<Courriel>(), c => Me(c)?.Login ?? "?", app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SignTower"));
owner.MapPut("/brand", (Brand b) => store.Write(s =>
{
    if (b.LogoId is not null && s.Media.Find(m => m.Id == b.LogoId) is not { Kind: "image", Status: "ready" }) return Results.BadRequest(new { error = "Choisissez une image prête pour le logo." });
    s.Brand = new() { Name = Clean(b.Name) ?? "", Color = Scene.Hex(b.Color, "#08434c"), Accent = Scene.Hex(b.Accent, "#ffb81c"), LogoId = b.LogoId };
    return Results.Ok(s.Brand);
}));
app.MapPost("/api/health/updates", async (HttpContext c) => { if (!IsLocal(c)) return Results.NotFound(); if (!(news.At > DateTimeOffset.UtcNow.AddSeconds(-10))) await news.Check(); return Results.NoContent(); });

app.MapGet("/api/health", (HttpContext c, Converter converter, Decks decks) => !IsLocal(c) ? Results.NotFound() : Results.Ok(store.Read(s => new
{
    version = typeof(Store).Assembly.GetName().Version!.ToString(3),
    setup = s.Users.Count == 0,
    screens = s.Screens.Count,
    online = s.Screens.Count(x => x.LastSeen > DateTimeOffset.UtcNow.AddSeconds(-30)),
    offline = s.Screens.Where(x => !(x.LastSeen > DateTimeOffset.UtcNow.AddSeconds(-30))).Select(x => x.Login).ToArray(),
    converting = s.Media.Count(m => m.Status is "waiting" or "converting"),
    videos = converter.Ready,
    decks = decks.Program is not null,
    alerts = watch.Lost(s),
    mediaOk = Directory.Exists(mediaDir),
    freeBytes = Directory.Exists(mediaDir) ? new DriveInfo(mediaDir).AvailableFreeSpace : 0,
    mediaBytes = s.Media.Sum(m => m.Size),
    mediaDir, dataDir, update = news.State
})));

PosteApi.Map(app, admin, edit, owner, store, mediaDir, ScreenId, app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SignTower"));

// ---------- Écrans ----------
app.MapPost("/api/screen/login", (Credentials b) =>
{
    var found = store.Read(s => s.Screens.Where(x => x.Login.Equals(b.Login?.Trim(), StringComparison.OrdinalIgnoreCase))
        .Select(x => new { x.Id, x.PasswordHash }).FirstOrDefault());
    var ok = hasher.VerifyHashedPassword("", found?.PasswordHash ?? fakeHash, b.Password ?? "") != PasswordVerificationResult.Failed;
    if (found is null || !ok) return Results.Unauthorized();
    var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    // Une nouvelle connexion remplace la précédente : un identifiant correspond à un seul PC.
    store.Write(s => { if (s.Screens.Find(x => x.Id == found.Id) is { } x) x.TokenHash = Sha(token); });
    return Results.Ok(new { token });
}).RequireRateLimiting("login");

app.MapGet("/api/screen/config", (HttpContext c) =>
{
    if (ScreenId(c) is not { } id) return Results.Unauthorized();
    var r = store.Touch(s =>
    {
        if (s.Screens.Find(x => x.Id == id) is not { } x) return null;
        x.LastSeen = DateTimeOffset.UtcNow;
        if (c.Request.Headers["X-SignTower-Version"].ToString() is { Length: > 0 and < 20 } v) x.Version = v;
        x.Update = Uri.UnescapeDataString(c.Request.Headers["X-SignTower-Update"].ToString()) is { Length: <= 300 } u ? u : "";
        if (x.UpdateRequested && (x.Version == release.Version || x.Update.StartsWith("erreur") && x.Update != x.UpdateBefore)) x.UpdateRequested = false; // faite, ou refusée par le PC
        return new { x.IntervalMinutes, captureNow = x.CaptureRequested, update = x.UpdateRequested };
    });
    return r is null ? Results.Unauthorized() : Results.Ok(r);
});

app.MapPost("/api/screen/capture", async (HttpContext c, CancellationToken ct) =>
{
    if (ScreenId(c) is not { } id) return Results.Unauthorized();
    const int max = 5 * 1024 * 1024;
    if (c.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } f) f.MaxRequestBodySize = max;
    using var ms = new MemoryStream();
    await c.Request.Body.CopyToAsync(ms, ct);
    var bytes = ms.ToArray();
    if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return Results.BadRequest();
    var path = Path.Combine(captureDir, id + ".jpg");
    var tmp = path + "." + Guid.NewGuid().ToString("N");
    await File.WriteAllBytesAsync(tmp, bytes, ct);
    File.Move(tmp, path, true);
    store.Write(s =>
    {
        if (s.Screens.Find(x => x.Id == id) is not { } x) return;
        x.LastCapture = x.LastSeen = DateTimeOffset.UtcNow; x.CaptureRequested = false;
    });
    return Results.NoContent();
});

app.MapGet("/api/screen/scene", (HttpContext c) => ScreenId(c) is not { } id ? Results.Unauthorized()
    : Results.Ok(new
    {
        app = AppVersion,
        alert = store.Read(s => PosteApi.ScreenAlert(s, id)),
        name = store.Read(s => s.Screens.Find(x => x.Id == id)?.Login),
        // Une programmation en cours d'abord, sinon la présentation permanente.
        scene = store.Read(s => (s.Current(id, DateTime.Now) is { } p ? s.SceneOf(p) : s.Layouts.Find(l => l.Id == s.Screens.Find(x => x.Id == id)?.LayoutId)?.Published)?.Resolve(s, weather, agendas)),
        // De quoi continuer sans le serveur.
        usual = store.Read(s => s.Layouts.Find(l => l.Id == s.Screens.Find(x => x.Id == id)?.LayoutId)?.Published?.Resolve(s, weather, agendas)),
        plan = store.Read(s => s.Upcoming(id, DateTime.Now).Select(p => new { scene = p.Scene.Resolve(s, weather, agendas), times = p.Times }).ToArray())
    }));

app.MapGet("/media/{file}", (HttpContext c, string file) =>
{
    if (c.User.Identity?.IsAuthenticated != true && ScreenId(c) is null) return Results.Unauthorized();
    if (!store.Read(s => s.Media.Any(m => m.Files.Contains(file)))) return Results.NotFound();
    var path = Path.Combine(mediaDir, file);
    c.Response.Headers.CacheControl = "private, max-age=31536000, immutable"; // un fichier importé ne change jamais
    return File.Exists(path) ? Results.File(path, Converter.Mime(file), enableRangeProcessing: true) : Results.NotFound();
});

app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SignTower").LogInformation("Démarrage du serveur {Version}, données dans {Dossier}", typeof(Store).Assembly.GetName().Version!.ToString(3), dataDir);
if (https.Problem != "") app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SignTower").LogWarning("Connexion chiffrée indisponible : {Raison}", https.Problem);
_ = Task.Run(release.Manifest); // sa première signature prend une seconde : prête avant le premier clic
app.Run();

void DeleteFiles(string id)
{
    foreach (var f in Directory.GetFiles(mediaDir, id + "*"))
        try { File.Delete(f); } catch (IOException) { /* encore lu par un écran */ }
}
static IResult Used(string what, string[] where) => Results.Conflict(new { error = $"{what} sert encore dans : {string.Join(", ", where.Distinct())}. Retirez-le d'abord, puis republiez." });
static string? Clean(string? s) => s?.Trim() is { Length: > 0 } v ? v[..Math.Min(v.Length, 80)] : null;

static string Letters(string? s) => new((s ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
/// Adresses données à un écran : celle qui a été réglée, puis, dans un conteneur, celle que l'administrateur utilise à l'instant.
string[] Known(HttpContext c) => [.. (outside is null ? [] : new[] { outside }), .. docker && !c.Request.IsHttps && c.Request.Host is { HasValue: true, Host: not ("localhost" or "127.0.0.1" or "::1" or "[::1]") } h ? new[] { "http://" + h.Value } : []];
/// Derrière un relais installé sur la même machine, le visiteur n'est pas « sur le serveur ».
static bool IsLocal(HttpContext c) => !c.Request.Headers.ContainsKey("X-Forwarded-For") && c.Connection.RemoteIpAddress is { } a && IPAddress.IsLoopback(a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a);
static Task SignIn(HttpContext c, User u) => c.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(
    [new(ClaimTypes.NameIdentifier, u.Id), new(ClaimTypes.Role, u.Role), new("stamp", u.Stamp)], CookieAuthenticationDefaults.AuthenticationScheme)));
static string? Refusal(string? login, string? password) => Clean(login) is null ? "Il manque un identifiant."
    : password is not { Length: >= 8 } ? "Le mot de passe doit compter au moins 8 caractères." : null;
User NewUser(string login, string password, string role) => new() { Id = Guid.NewGuid().ToString("N"), Login = Clean(login)!, PasswordHash = hasher.HashPassword("", password), Role = role };
User? Me(HttpContext c, ClaimsPrincipal? p = null)
{
    p ??= c.User;
    var id = p.FindFirstValue(ClaimTypes.NameIdentifier);
    return id is null ? null : store.Read(s => s.Users.Find(u => u.Id == id && u.Stamp == p.FindFirstValue("stamp")));
}
static string? Role(string? r) => r is "admin" or "editor" or "contributor" or "viewer" ? r : null;
/// Ce qui n'est pas envoyé ne change pas. Un administrateur n'a jamais de limite.
static void SetRights(State s, User u, UserEdit b)
{
    if (b.AllScreens == true) u.ScreenIds = null;
    else if (b.ScreenIds is not null) u.ScreenIds = b.ScreenIds.Where(x => s.Screens.Any(y => y.Id == x)).Distinct().ToArray();
    u.NeedsApproval = b.NeedsApproval ?? u.NeedsApproval;
    if (u.Admin) (u.ScreenIds, u.NeedsApproval) = (null, false);
    if (b.Messages is not ("none" or "inform" or "alert")) return;
    s.Pc.Alerters.Remove(u.Id); s.Pc.Messengers.Remove(u.Id);
    if (b.Messages != "none") (b.Messages == "alert" ? s.Pc.Alerters : s.Pc.Messengers).Add(u.Id);
}
IResult ChangeUser(string id, bool losesAdmin, Action<State, User>? change) => store.Write(s =>
{
    if (s.Users.Find(u => u.Id == id) is not { } u) return Results.NotFound();
    if (losesAdmin && u.Role == "admin" && s.Users.Count(x => x.Role == "admin") == 1)
        return Results.Conflict(new { error = "Il faut garder au moins un administrateur." });
    if (change is null) { s.Users.Remove(u); s.Pc.Alerters.Remove(id); s.Pc.Messengers.Remove(id); s.Proposals.RemoveAll(p => p.AuthorId == id); } else change(s, u);
    return Results.NoContent();
});
/// Une programmation se change en entier : il faut gérer tous ses écrans.
static bool MayChange(User u, Slot p) => u.Role != "viewer" && (u.Role != "contributor" || p.OwnerId == u.Id) && p.ScreenIds.All(u.Manages);
static IResult Refused(string error) => Results.Json(new { error }, statusCode: 403);
static string CopyName(string name) => Clean(name[..Math.Min(name.Length, 70)] + " - Copie")!;
static string? Elsewhere(State s, Layout l, User u) => s.Showing(l).Where(x => !u.Manages(x.Id)).Select(x => x.Login).ToArray() is { Length: > 0 } where
    ? $"Cette composition est aussi affichée sur {string.Join(", ", where)}, que vous ne gérez pas. Dupliquez-la dans l'onglet Compositions, puis travaillez sur la copie." : null;
/// Les écrans hors des droits de cette personne ne bougent pas.
static void Publish(State s, Layout l, Scene scene, string[] screenIds, User by)
{
    l.Published = scene;
    foreach (var x in s.Screens.Where(x => by.Manages(x.Id)))
        if (screenIds.Contains(x.Id)) x.LayoutId = l.Id;
        else if (x.LayoutId == l.Id) x.LayoutId = null;
    s.Proposals.RemoveAll(p => p.AuthorId == by.Id && p.Kind == "layout" && p.TargetId == l.Id);
}
IResult SaveList(HttpContext c, string id, Func<Playlist, Playlist> change) => store.Write(s =>
{
    var me = Me(c)!;
    if (s.Playlists.Find(p => p.Id == id) is not { } p) return Results.NotFound();
    bool Uses(Scene x) => x.Zones.Any(z => z.PlaylistId == id);
    if (s.Frozen(me, Uses, "Cette liste") is { } frozen) return Refused(frozen);
    var mine = s.Proposals.Find(x => x.AuthorId == me.Id && x.Kind == "playlist" && x.TargetId == id);
    var next = change(mine?.Playlist ?? p).Checked(s);
    next.Id = id; next.Name = Clean(next.Name) ?? p.Name;
    if (me.Asks && s.Showing(Uses).Any()) return Propose(s, new Proposal { Kind = "playlist", TargetId = id, Title = next.Name, Playlist = next }, me);
    (p.Name, p.Items) = (next.Name, next.Items);
    if (mine is not null) s.Proposals.Remove(mine);
    return Results.NoContent();
});
/// Une seule proposition par personne et par contenu : la nouvelle remplace la précédente, même refusée.
static IResult Propose(State s, Proposal p, User by)
{
    s.Proposals.RemoveAll(x => x.AuthorId == by.Id && x.Kind == p.Kind && (p.Slot is null ? x.TargetId == p.TargetId : x.Slot!.Id == p.Slot.Id));
    if (s.Proposals.Count(x => x.AuthorId == by.Id) >= 100) return Results.BadRequest(new { error = "Vous avez déjà cent propositions. Attendez une réponse, ou retirez-en." });
    p.Id = Guid.NewGuid().ToString("N"); p.AuthorId = by.Id; p.At = DateTimeOffset.UtcNow;
    s.Proposals.Insert(0, p);
    return Results.Ok(new { p.Id, waiting = true });
}
IResult Accept(string id, string? mark) => store.Write(s =>
{
    if (s.Proposals.Find(p => p.Id == id) is not { Refusal: null } p || s.Users.Find(u => u.Id == p.AuthorId) is not { } by) return Results.NotFound();
    static IResult No(string error) => Results.Conflict(new { error });
    if (mark != p.Mark(s)) return No("Le contenu a changé depuis que vous l'avez regardé. Vérifiez-le, puis acceptez de nouveau.");
    if (p.Kind == "slot")
    {
        var old = s.Slots.Find(x => x.Id == p.TargetId);
        if (p.TargetId is not null && old is null) return No("La programmation d'origine a été supprimée entre-temps. Refusez cette proposition.");
        if (p.Slot!.ScreenIds.Any(x => !by.Manages(x)) || old is not null && !MayChange(by, old)) return No($"{by.Login} ne gère plus tous les écrans de cette proposition.");
        if (CheckSlot(s, p.Slot) is { } no) return no;
        PutSlot(s, p.Slot, old);
    }
    else if (p.Kind == "layout")
    {
        if (s.Layouts.Find(l => l.Id == p.TargetId) is not { } l) return Results.NotFound();
        if (p.ScreenIds.Any(x => !by.Manages(x)) || Elsewhere(s, l, by) is not null) return No($"{by.Login} ne gère plus tous les écrans où cette composition est affichée.");
        Publish(s, l, p.Scene!.Checked(s), p.ScreenIds, by);
    }
    else
    {
        if (s.Playlists.Find(l => l.Id == p.TargetId) is not { } l) return Results.NotFound();
        if (s.Showing(x => x.Zones.Any(z => z.PlaylistId == l.Id)).Any(x => !by.Manages(x.Id))) return No($"{by.Login} ne gère plus tous les écrans où cette liste est affichée.");
        var next = p.Playlist!.Checked(s);
        (l.Name, l.Items) = (Clean(next.Name) ?? l.Name, next.Items);
    }
    s.Proposals.Remove(p);
    return Results.NoContent();
});
IResult SaveSlot(HttpContext c, string? id, Slot b) => store.Write(s =>
{
    var me = Me(c)!;
    var old = s.Slots.Find(p => p.Id == id);
    var mine = id is null ? null : s.Proposals.Find(p => p.AuthorId == me.Id && p.Slot?.Id == id);
    if (id is not null && old is null && mine is null) return Results.NotFound();
    if (old is not null && !MayChange(me, old)) return Refused("Cette programmation n'est pas à vous, ou elle passe aussi sur un écran que vous ne gérez pas.");
    b.Id = id ?? Guid.NewGuid().ToString("N");
    b.OwnerId = old?.OwnerId ?? me.Id;
    if (b.ScreenIds?.Any(x => !me.Manages(x)) == true) return Refused(NotYours); // avant tout : l'horaire des autres écrans ne se devine pas
    if (CheckSlot(s, b) is { } no) return no;
    if (me.Asks) return Propose(s, new Proposal { Kind = "slot", TargetId = old?.Id, Title = b.Title, Slot = b }, me);
    PutSlot(s, b, old);
    if (mine is not null) s.Proposals.Remove(mine);
    return Results.Ok(new { b.Id });
});
static void PutSlot(State s, Slot b, Slot? old)
{
    if (old is null) s.Slots.Add(b); else s.Slots[s.Slots.IndexOf(old)] = b;
    s.Slots.RemoveAll(p => p.Finished(DateTime.Now.AddDays(-30)));
}
/// Remet la programmation en ordre, et dit ce qui l'empêche d'être enregistrée.
static IResult? CheckSlot(State s, Slot b)
{
    static IResult No(string error) => Results.BadRequest(new { error });
    var now = DateTime.Now;
    b.Title = Clean(b.Title) ?? "Information";
    b.ScreenIds = (b.ScreenIds ?? []).Where(x => s.Screens.Any(y => y.Id == x)).Distinct().ToArray();
    b.Days = b.Repeat ? (b.Days ?? []).Where(d => d is >= 1 and <= 7).Distinct().Order().ToArray() : [];
    if (!b.Repeat) b.Until = null;
    if (b.ScreenIds.Length == 0) return No("Choisissez au moins un écran.");
    if (!b.ValidHours) return No("L'heure de fin doit venir après l'heure de début. Pour passer minuit, faites deux programmations.");
    if (b.Repeat && b.Days.Length == 0) return No("Choisissez au moins un jour de la semaine.");
    if (b.Repeat && !Enumerable.Range(0, 7).Any(i => b.Occurs(b.Date.AddDays(i)))) return No("Aucun des jours choisis ne tombe entre ces deux dates.");
    if (b.Finished(now)) return No("Cette tranche horaire est déjà passée.");
    if (b.LayoutId is not null)
    {
        b.Scene = null;
        if (s.Layouts.Find(l => l.Id == b.LayoutId)?.Published is null) return No("Cette composition n'est pas encore publiée.");
    }
    else
    {
        b.Scene = b.Scene?.Checked(s);
        if (b.Scene is null || b.Scene.Zones.All(z => z.Type == "empty")) return No("Écrivez un message ou choisissez un fichier.");
    }
    foreach (var o in s.Slots.Where(o => o.Id != b.Id && o.Repeat == b.Repeat))
    {
        if (o.ScreenIds.Intersect(b.ScreenIds).FirstOrDefault() is not { } where || b.Meets(o) is not { } day) continue;
        var by = s.Users.Find(u => u.Id == o.OwnerId)?.Login;
        return Results.Conflict(new { error = $"L'écran « {s.Screens.Find(x => x.Id == where)!.Login} » est déjà pris le {day:dd/MM/yyyy} de {o.From:HH\\:mm} à {o.To:HH\\:mm} par « {o.Title} »{(by is null ? "" : $" ({by})")}. Choisissez un autre horaire." });
    }
    return null;
}
IResult SaveFolder(string? id, FolderEdit b) => store.Write(s =>
{
    if (Clean(b.Name) is not { } name) return Results.BadRequest(new { error = "Il manque un nom." });
    if (b.ParentId is not null && s.Folders.All(f => f.Id != b.ParentId)) return Results.NotFound();
    for (var p = b.ParentId; p is not null; p = s.Folders.Find(f => f.Id == p)?.ParentId)
        if (p == id) return Results.BadRequest(new { error = "Un dossier ne peut pas être rangé dans lui-même." });
    if (s.Folders.Any(f => f.Id != id && f.ParentId == b.ParentId && f.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)))
        return Results.Conflict(new { error = "Un dossier porte déjà ce nom ici." });
    var folder = s.Folders.Find(f => f.Id == id);
    if (folder is null) { if (id is not null) return Results.NotFound(); s.Folders.Add(folder = new Folder { Id = Guid.NewGuid().ToString("N") }); }
    folder.Name = name; folder.ParentId = b.ParentId;
    return Results.Ok(new { folder.Id });
});
static bool Same(string a, string b) => a.Equals(b, StringComparison.CurrentCultureIgnoreCase);
static string[] UsedBy(State s, string id) => [.. s.Playlists.Where(p => p.Items.Any(i => i.MediaId == id)).Select(p => p.Name)
    .Concat(s.Layouts.Where(l => l.Scenes.Any(d => d.Zones.Any(z => z.MediaId == id))).Select(l => l.Name))
    .Concat(s.Slots.Where(p => !p.Finished(DateTime.Now) && p.Scene?.Zones.Any(z => z.MediaId == id) == true).Select(p => "la programmation « " + p.Title + " »"))
    .Concat(s.Pc.Trailers.Where(t => t.MediaId == id).Select(t => "le trailer « " + t.Title + " »"))
    .Concat(s.Proposals.Where(p => p.Refusal is null && (p.Playlist?.Items.Any(i => i.MediaId == id) == true || (p.Scene ?? p.Slot?.Scene)?.Zones.Any(z => z.MediaId == id) == true)).Select(p => "la proposition « " + p.Title + " »"))
    .Concat(s.Brand.LogoId == id ? ["la charte, comme logo"] : Array.Empty<string>())];
static string Sha(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

string? ScreenId(HttpContext c)
{
    var h = c.Request.Headers.Authorization.ToString();
    var token = h.StartsWith("Bearer ") ? h[7..] : c.Request.Cookies["dv_screen"];
    if (string.IsNullOrEmpty(token)) return null;
    var hash = Sha(token);
    return store.Read(s => s.Screens.Find(x => x.TokenHash == hash)?.Id);
}

record Credentials(string? Login, string? Password);
record FirstUser(string? Login, string? Password, string? Code);
record Named(string? Name);
record Move(string[] Ids, string? FolderId);
record Expiry(string[] Ids, DateOnly? Until);
record Items(string[] Ids, string[] Folders, string? FolderId);
record AgendaEdit(string? Name, string? Address);
record FolderEdit(string? Name, string? ParentId);
record UserEdit(string? Login, string? Password, string? Role, bool? AllScreens = null, string[]? ScreenIds = null, bool? NeedsApproval = null, string? Messages = null);
record Answer(string? Mark, string? Note);
record PasswordChange(string? Current, string? Password);
record LayoutEdit(string? Name, Scene Draft);
record WeatherSettings(string? Contact);
record PublishTo(string[] ScreenIds);
record ScreenPlace(string? PlaceId);
record ScreenSettings(int IntervalMinutes, string? LayoutId);
