using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>PC géré, hors écrans SignTower. Il se présente seul, avec la clé posée à l'installation.</summary>
class Poste
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Lieu choisi à la main. Vide : le premier lieu dont une règle correspond au nom du PC.</summary>
    public string? PlaceId { get; set; }
    public string Version { get; set; } = "";
    public DateTimeOffset LastSeen { get; set; }
    /// <summary>Ce que fait le PC : free, busy, playing.</summary>
    [JsonIgnore] public string Activity { get; set; } = "";
    [JsonIgnore] public string? Playing { get; set; }
    [JsonIgnore] public string? Problem { get; set; }
    /// <summary>Vidéos déjà copiées sur ce PC.</summary>
    [JsonIgnore] public string[] Files { get; set; } = [];
}

/// <summary>Bâtiment, étage ou salle. Regroupe des PC et des écrans.</summary>
class Place
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Débuts de noms de PC, par exemple « A1*, SALLE-B* ».</summary>
    public string Rule { get; set; } = "";
    public string[] ScreenIds { get; set; } = [];

    public bool Fits(string pc) => Rule.Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(r => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(r, pc, true));
}

class AlertMessage
{
    public string Id { get; set; } = "";
    /// <summary>Nom court du bouton, par exemple « Intrusion ».</summary>
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Color { get; set; } = "#b3141b";
    /// <summary>Message envoyé à la fin de l'alerte. Il n'y en a qu'un.</summary>
    public bool End { get; set; }

    public static List<AlertMessage> Samples() =>
    [
        new() { Id = "intrusion", Name = "Intrusion", Title = "Alerte intrusion", Text = "Échappez-vous si c'est possible. Sinon, enfermez-vous et restez silencieux.", Color = "#b3141b" },
        new() { Id = "confinement", Name = "Confinement", Title = "Confinement", Text = "Restez à l'intérieur. Fermez les portes et les fenêtres.", Color = "#b45309" },
        new() { Id = "fin", Name = "Fin d'alerte", Title = "Fin d'alerte", Text = "L'alerte est levée. Suivez les consignes du personnel.", Color = "#15803d", End = true }
    ];
}

/// <summary>Un PC ou un écran visé, et ce qu'il a fait du message.</summary>
class Receipt
{
    public string Name { get; set; } = "";
    public string Place { get; set; } = "";
    public bool Screen { get; set; }
    /// <summary>Allumé au moment de l'envoi. Vide avant la version 5.6.</summary>
    public bool? On { get; set; }
    public DateTimeOffset? Shown { get; set; }
    public DateTimeOffset? Read { get; set; }
    public DateTimeOffset? EndShown { get; set; }
}

class AlertRun
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Color { get; set; } = "";
    public bool Exercise { get; set; }
    /// <summary>Message global : aucune urgence, retiré tout seul à l'heure prévue, sans message de fin.</summary>
    public bool Info { get; set; }
    public DateTimeOffset? Until { get; set; }
    /// <summary>Format d'un message global : coin, haut, bas, fenetre ou plein. Vide pour une alerte, toujours affichée en grand.</summary>
    public string? Style { get; set; }
    public static readonly string[] Styles = ["coin", "haut", "bas", "fenetre", "plein"];
    public string MessageId { get; set; } = "";
    /// <summary>Vide : tout le site.</summary>
    public string[] PlaceIds { get; set; } = [];
    public string Where { get; set; } = "";
    public string By { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? EndedBy { get; set; }
    public AlertMessage? End { get; set; }
    /// <summary>Par identifiant de PC ou d'écran.</summary>
    public Dictionary<string, Receipt> Receipts { get; set; } = [];
}

class Trailer
{
    public string Id { get; set; } = "";
    public string MediaId { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>Ligne de l'invitation, par exemple « Jeudi à 18 h, amphithéâtre ».</summary>
    public string Info { get; set; } = "";
    public string[] PlaceIds { get; set; } = [];
    public DateOnly? From { get; set; }
    public DateOnly? Until { get; set; }
    public int Plays { get; set; }
    public int Views { get; set; }
}

class TrailerRules
{
    /// <summary>Arrêt général.</summary>
    public bool Stopped { get; set; }
    public int[] Days { get; set; } = [1, 2, 3, 4, 5];
    public TimeOnly From { get; set; } = new(8, 0);
    public TimeOnly To { get; set; } = new(18, 0);
    /// <summary>Minutes sans clavier ni souris avant la lecture sur un PC libre.</summary>
    public int Idle { get; set; } = 3;
    public bool Sound { get; set; }
    /// <summary>Invitation discrète sur les PC occupés.</summary>
    public bool Invite { get; set; } = true;

    public bool ActiveAt(DateTime t) => !Stopped && Days.Contains(t.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)t.DayOfWeek) && TimeOnly.FromDateTime(t) >= From && (To == TimeOnly.MinValue || TimeOnly.FromDateTime(t) < To);
}

/// <summary>Tout ce qui concerne les PC. Rien n'est actif tant qu'un administrateur ne l'a pas décidé.</summary>
class PosteState
{
    public bool AlertsOn { get; set; }
    public bool TrailersOn { get; set; }
    /// <summary>Clé d'installation. Chaque PC n'en garde qu'une clé dérivée, propre à lui.</summary>
    public string Key { get; set; } = "";
    public List<Poste> Postes { get; set; } = [];
    public List<Place> Places { get; set; } = [];
    public List<AlertMessage> Messages { get; set; } = AlertMessage.Samples();
    /// <summary>Personnes qui peuvent déclencher une alerte, administrateurs compris.</summary>
    public List<string> Alerters { get; set; } = [];
    /// <summary>Personnes limitées à « Mon message » : elles informent, sans pouvoir déclencher d'alerte.</summary>
    public List<string> Messengers { get; set; } = [];
    public bool MayAlert(string? user) => AlertsOn && user is not null && Alerters.Contains(user);
    public bool MayInform(string? user) => MayAlert(user) || AlertsOn && user is not null && Messengers.Contains(user);
    /// <summary>La première est la plus récente.</summary>
    public List<AlertRun> Alerts { get; set; } = [];
    public List<Trailer> Trailers { get; set; } = [];
    public TrailerRules Rules { get; set; } = new();
    /// <summary>Empreinte des vidéos envoyées aux PC : un fichier abîmé ou modifié n'est jamais lu.</summary>
    public Dictionary<string, string> Hashes { get; set; } = [];

    /// <summary>PC importés d'une liste. Toujours remplacée en entier, jamais modifiée sur place : l'index suit.</summary>
    public List<KnownPc> Known { get; set { field = value; index = null; } } = [];
    Dictionary<string, KnownPc>? index;
    KnownPc? KnownAs(string name) => Known.Count == 0 ? null : (index ??= Known.GroupBy(k => Import.Key(k.Name)).ToDictionary(g => g.Key, g => g.First())).GetValueOrDefault(Import.Key(name));
    public IEnumerable<KnownPc> Missing { get { var here = Postes.Select(p => Import.Key(p.Name)).ToHashSet(); return Known.Where(k => !here.Contains(Import.Key(k.Name))); } }

    /// <summary>Le lieu choisi à la main, sinon celui de la liste importée, sinon la première règle de nom qui convient.</summary>
    public Place? PlaceOf(Poste p) => Places.Find(x => x.Id == p.PlaceId) ?? Listed(p.Name);
    Place? Listed(string name) => KnownAs(name)?.PlaceId is { } id && Places.Find(x => x.Id == id) is { } place ? place : Places.Find(x => x.Fits(name));
    public Place? PlaceOf(KnownPc k) => Places.Find(x => x.Id == k.PlaceId) ?? Places.Find(x => x.Fits(k.Name));
    public AlertRun? Running => AlertsOn && Alerts.FirstOrDefault() is { EndedAt: null } a ? a : null;
    static readonly TimeSpan EndLasts = TimeSpan.FromMinutes(10);
    /// <summary>L'alerte qui concerne ce lieu, y compris sa fin toute récente.</summary>
    public AlertRun? For(string? placeId) => AlertsOn && Alerts.FirstOrDefault() is { } a && (a.EndedAt is null || a.EndedAt > DateTimeOffset.UtcNow - EndLasts)
        && (a.PlaceIds.Length == 0 || a.PlaceIds.Contains(placeId)) ? a : null;
    public AlertRun? ForScreen(string id) => AlertsOn && Alerts.FirstOrDefault() is { } a && (a.EndedAt is null || a.EndedAt > DateTimeOffset.UtcNow - EndLasts)
        && (a.PlaceIds.Length == 0 || Places.Any(p => a.PlaceIds.Contains(p.Id) && p.ScreenIds.Contains(id))) ? a : null;
}

/// <summary>Réveille d'un coup tous les PC en attente : une alerte n'attend pas le passage suivant.</summary>
class Signal
{
    TaskCompletionSource next = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Next => Volatile.Read(ref next).Task;
    public void Fire() => Interlocked.Exchange(ref next, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
}

record PosteReport(string? Name, string? Version, string? Activity, string? Playing, string? Problem, string[]? Files, string? AlertId, bool Shown, bool Read, bool EndShown, string? Seen, Dictionary<string, int>? Plays, Dictionary<string, int>? Views);
record FeatureEdit(bool? AlertsOn, bool? TrailersOn);
record PlaceEdit(string? Name, string? Rule, string[]? ScreenIds);
record PosteMove(string[] Ids, string? PlaceId);
record LaunchEdit(string? MessageId, bool? Exercise, bool? Everywhere, string[]? PlaceIds, string? Title, string? Text, string? Color, int? Minutes, string? Style);
record AlertersEdit(string[] Ids);

static class PosteApi
{
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    static readonly SemaphoreSlim Copies = new(6); // le reste attend : la copie des vidéos ne doit pas remplir le réseau

    static readonly Signal signal = new();
    public static void Wake() => signal.Fire();

    public static byte[] Secret(string key, string id) => HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes("SignTower PC 1\n" + id));
    static string Sign(byte[] secret, params string[] parts) => Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(string.Join('\n', parts))));
    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
    static string? Clean(string? s, int max = 80) => s?.Trim() is { Length: > 0 } v ? v[..Math.Min(v.Length, max)] : null;
    static IResult No(string error) => Results.BadRequest(new { error });
    static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>Ce qui part avec l'état général, selon les droits.</summary>
    public static object Summary(State s, ClaimsPrincipal user)
    {
        var p = s.Pc; var me = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        return new { p.AlertsOn, p.TrailersOn, mayAlert = p.MayAlert(me), mayInform = p.MayInform(me), places = user.IsInRole("admin") ? p.Places.Select(x => new { x.Id, x.Name }).ToArray() : [], running = p.Running is { } a ? new { a.Id, a.Name, a.Exercise, a.Info } : null,
            messages = p.MayAlert(me) ? p.Messages.Where(m => !m.End).ToArray() : [] };
    }

    /// <summary>Message plein écran pour un écran SignTower. La fin reste affichée deux minutes.</summary>
    public static object? ScreenAlert(State s, string id) => s.Pc.ForScreen(id) is not { } a || a.EndedAt < DateTimeOffset.UtcNow.AddMinutes(-2) || a.EndedAt is not null && a.End is null ? null
        : a.EndedAt is null ? new { a.Id, a.Title, a.Text, a.Color, a.Exercise, a.Style, ended = false, left = a.Until is { } until ? (int?)Math.Max(1, (until - DateTimeOffset.UtcNow).TotalSeconds) : null } : new { a.Id, a.End!.Title, a.End.Text, a.End.Color, a.Exercise, a.Style, ended = true, left = (int?)null };

    public static void Map(WebApplication app, RouteGroupBuilder admin, RouteGroupBuilder edit, RouteGroupBuilder owner, Store store, string mediaDir, Func<HttpContext, string?> screenOf, ILogger log)
    {
        // ---------- Réglages, par un administrateur ----------
        owner.MapPut("/pc/features", (HttpContext c, FeatureEdit b) =>
        {
            var refused = store.Write(s =>
            {
                if (b.AlertsOn == false && s.Pc.Running is not null) return "Une alerte est en cours. Terminez-la d'abord.";
                s.Pc.AlertsOn = b.AlertsOn ?? s.Pc.AlertsOn; s.Pc.TrailersOn = b.TrailersOn ?? s.Pc.TrailersOn;
                if (s.Pc.Key == "") s.Pc.Key = NewKey();
                if (b.AlertsOn == true && s.Pc.Alerters.Count == 0 && c.User.FindFirstValue(ClaimTypes.NameIdentifier) is { } me) s.Pc.Alerters.Add(me); // sinon personne ne pourrait déclencher
                return null;
            });
            signal.Fire();
            if (refused is null) log.LogInformation("Options des PC : messages d'urgence {Alertes}, trailers {Trailers}", store.Read(s => s.Pc.AlertsOn), store.Read(s => s.Pc.TrailersOn));
            return refused is null ? Results.NoContent() : Results.Conflict(new { error = refused });
        });
        owner.MapGet("/pc", () => store.Read(s => new
        {
            s.Pc.Key, s.Pc.Alerters, places = s.Pc.Places.ToArray(),
            postes = s.Pc.Postes.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Select(p => new { p.Id, p.Name, p.Version, p.LastSeen, p.Problem, activity = Online(p) ? p.Activity : "", online = Online(p), placeId = s.Pc.PlaceOf(p)?.Id, forced = p.PlaceId is not null }).ToArray(),
            missing = s.Pc.Missing.OrderBy(k => k.Name, StringComparer.CurrentCultureIgnoreCase).Select(k => new { id = "liste:" + Import.Key(k.Name), k.Name, k.Source, placeId = s.Pc.PlaceOf(k)?.Id, forced = k.Manual }).ToArray(), ldap = s.Ldap.Server != ""
        }));
        owner.MapPost("/pc/key", () => { store.Write(s => { s.Pc.Key = NewKey(); s.Pc.Postes.Clear(); }); log.LogWarning("Clé d'installation des PC renouvelée."); return Results.NoContent(); });
        owner.MapPost("/pc/places", (PlaceEdit b) => SavePlace(null, b));
        owner.MapPut("/pc/places/{id}", (string id, PlaceEdit b) => SavePlace(id, b));
        owner.MapDelete("/pc/places/{id}", (string id) =>
        {
            var r = store.Write(s =>
            {
                if (s.Pc.Running?.PlaceIds.Contains(id) == true) return Results.Conflict(new { error = "Une alerte est en cours dans ce lieu." });
                if (s.Pc.Trailers.Where(t => t.PlaceIds.Contains(id)).Select(t => t.Title).FirstOrDefault() is { } used) return Results.Conflict(new { error = $"Ce lieu sert encore au trailer « {used} »." });
                s.Pc.Places.RemoveAll(p => p.Id == id);
                foreach (var p in s.Pc.Postes.Where(p => p.PlaceId == id)) p.PlaceId = null;
                foreach (var k in s.Pc.Known.Where(k => k.PlaceId == id)) (k.PlaceId, k.Manual) = (null, false);
                return Results.NoContent();
            });
            signal.Fire(); return r;
        });
        IResult SavePlace(string? id, PlaceEdit b)
        {
            if (Clean(b.Name) is not { } name) return No("Il manque un nom.");
            var r = store.Write(s =>
            {
                if (s.Pc.Places.Any(p => p.Id != id && p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) return Results.Conflict(new { error = "Un lieu porte déjà ce nom." });
                var place = s.Pc.Places.Find(p => p.Id == id);
                if (place is null) { if (id is not null) return Results.NotFound(); s.Pc.Places.Add(place = new Place { Id = NewId() }); }
                place.Name = name; place.Rule = Clean(b.Rule, 1000) ?? "";
                place.ScreenIds = (b.ScreenIds ?? []).Where(x => s.Screens.Any(y => y.Id == x)).Distinct().ToArray();
                foreach (var other in s.Pc.Places.Where(p => p != place)) other.ScreenIds = other.ScreenIds.Except(place.ScreenIds).ToArray(); // un écran est dans un seul lieu
                return Results.Ok(new { place.Id });
            });
            signal.Fire(); return r;
        }
        owner.MapPost("/pc/move", (PosteMove b) =>
        {
            store.Write(s => { var to = s.Pc.Places.Find(p => p.Id == b.PlaceId)?.Id; foreach (var p in s.Pc.Postes.Where(p => b.Ids.Contains(p.Id))) p.PlaceId = to; foreach (var k in s.Pc.Known.Where(k => b.Ids.Contains("liste:" + Import.Key(k.Name)))) (k.PlaceId, k.Manual) = (to, to is not null); });
            signal.Fire(); return Results.NoContent();
        });
        owner.MapPost("/pc/forget", (PosteMove b) => { store.Write(s => { var ids = b.Ids.ToHashSet(); foreach (var p in s.Pc.Postes.Where(p => ids.Contains(p.Id))) ids.Add("liste:" + Import.Key(p.Name)); s.Pc.Postes.RemoveAll(p => ids.Contains(p.Id)); s.Pc.Known = s.Pc.Known.Where(k => !ids.Contains("liste:" + Import.Key(k.Name))).ToList(); }); return Results.NoContent(); });
        owner.MapPut("/pc/alerters", (AlertersEdit b) => { store.Write(s => { s.Pc.Alerters = b.Ids.Where(i => s.Users.Any(u => u.Id == i)).Distinct().ToList(); s.Pc.Messengers.RemoveAll(s.Pc.Alerters.Contains); }); return Results.NoContent(); });

        // ---------- Messages d'urgence ----------
        bool May(HttpContext c) => store.Read(s => s.Pc.MayAlert(c.User.FindFirstValue(ClaimTypes.NameIdentifier)));
        bool MayInform(HttpContext c) => store.Read(s => s.Pc.MayInform(c.User.FindFirstValue(ClaimTypes.NameIdentifier)));
        string Who(HttpContext c) => store.Read(s => s.Users.Find(u => u.Id == c.User.FindFirstValue(ClaimTypes.NameIdentifier))?.Login) ?? "?";
        admin.MapGet("/alert", (HttpContext c) => !MayInform(c) && !c.User.IsInRole("admin") ? Results.StatusCode(403) : Results.Ok(store.Read(s => new
        {
            may = s.Pc.MayAlert(c.User.FindFirstValue(ClaimTypes.NameIdentifier)), mayInform = s.Pc.MayInform(c.User.FindFirstValue(ClaimTypes.NameIdentifier)),
            messages = s.Pc.Messages.ToArray(), places = s.Pc.Places.Select(p => new { p.Id, p.Name, pcs = s.Pc.Postes.Count(x => s.Pc.PlaceOf(x)?.Id == p.Id), online = s.Pc.Postes.Count(x => Online(x) && s.Pc.PlaceOf(x)?.Id == p.Id), screens = s.Screens.Where(x => p.ScreenIds.Contains(x.Id)).Select(x => new { x.Id, x.Login, online = Lit(x) }).ToArray() }).ToArray(),
            pcs = s.Pc.Postes.Count, online = s.Pc.Postes.Count(Online), screens = s.Screens.Select(x => new { x.Id, x.Login, online = Lit(x) }).ToArray(), now = DateTimeOffset.UtcNow,
            current = s.Pc.Alerts.FirstOrDefault() is { } a && (a.EndedAt is null || !a.Info && a.EndedAt > DateTimeOffset.UtcNow.AddMinutes(-10)) ? Detail(s, a) : null,
            history = s.Pc.Alerts.Select(x => new { x.Id, x.Name, x.Exercise, x.Info, x.Where, x.By, x.At, x.EndedAt, x.EndedBy, total = x.Receipts.Count, shown = x.Receipts.Values.Count(r => r.Shown is not null), read = x.Receipts.Values.Count(r => r.Read is not null) }).ToArray()
        })));
        admin.MapGet("/alert/{id}", (HttpContext c, string id) => !MayInform(c) && !c.User.IsInRole("admin") ? Results.StatusCode(403)
            : store.Read(s => s.Pc.Alerts.Find(a => a.Id == id) is { } a ? Results.Ok(new { run = Detail(s, a), brand = s.Brand, logo = s.Media.Find(m => m.Id == s.Brand.LogoId)?.Files[0] }) : Results.NotFound()));
        static bool Lit(Screen x) => x.LastSeen > DateTimeOffset.UtcNow.AddSeconds(-30);
        static object Detail(State s, AlertRun a) => new
        {
            a.Id, a.Name, a.Title, a.Text, a.Color, a.Exercise, a.Info, a.Style, a.Until, a.Where, a.By, a.At, a.EndedAt, a.EndedBy,
            targets = a.Receipts.Select(r => new { r.Key, r.Value.Name, r.Value.Place, r.Value.Screen, r.Value.On, r.Value.Shown, r.Value.Read, r.Value.EndShown,
                online = r.Value.Screen ? s.Screens.Find(x => x.Id == r.Key) is { } e && Lit(e) : s.Pc.Postes.Find(x => x.Id == r.Key) is { } p && Online(p) }).ToArray()
        };
        // Un message global se retire tout seul à l'heure prévue, même si personne n'a la page ouverte.
        app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
        {
            using var clock = new PeriodicTimer(TimeSpan.FromSeconds(3));
            while (await clock.WaitForNextTickAsync(app.Lifetime.ApplicationStopping))
            {
                static bool Late(State s) => s.Pc.Alerts.FirstOrDefault() is { Info: true, EndedAt: null } a && a.Until < DateTimeOffset.UtcNow;
                if (!store.Read(Late)) continue;
                store.Write(s => { if (Late(s)) { s.Pc.Alerts[0].EndedAt = DateTimeOffset.UtcNow; s.Pc.Alerts[0].EndedBy = "heure prévue"; } return true; });
                signal.Fire();
            }
        }));
        admin.MapPost("/alert", (HttpContext c, LaunchEdit b) =>
        {
            var info = b.MessageId is null; // un texte libre n'est jamais une alerte
            if (!(info ? MayInform(c) : May(c))) return Results.Json(new { error = info ? "Vous n'êtes pas autorisé à envoyer un message." : "Vous n'êtes pas autorisé à déclencher une alerte." }, statusCode: 403);
            if (info && (Clean(b.Title, 60) is null || Clean(b.Text, 300) is null)) return No("Écrivez un titre et un texte.");
            if (!info && b.Exercise is null) return No("Précisez s'il s'agit d'une alerte réelle ou d'un exercice.");
            var exercise = !info && b.Exercise == true;
            if (b.Everywhere != true && b.PlaceIds is not { Length: > 0 }) return No("Choisissez où afficher le message.");
            var by = Who(c);
            var a = store.Write(s =>
            {
                if (info && s.Pc.Running is { Info: false }) return null;
                var m = info ? new AlertMessage { Name = Clean(b.Title, 60)!, Title = Clean(b.Title, 60)!, Text = Clean(b.Text, 300)!, Color = Scene.Hex(b.Color, "#08434c") } : s.Pc.Messages.Find(m => m.Id == b.MessageId && !m.End);
                if (m is null) return null;
                var places = b.Everywhere == true ? [] : s.Pc.Places.Where(p => b.PlaceIds!.Contains(p.Id)).ToArray();
                if (b.Everywhere != true && places.Length == 0) return null;
                // Deux personnes ont appuyé en même temps : le même message ne repart pas de zéro.
                if (!info && s.Pc.Running is { Info: false } same && same.MessageId == m.Id && same.Exercise == exercise && same.PlaceIds.Order().SequenceEqual(places.Select(p => p.Id).Order())) return same;
                if (s.Pc.Running is { } old) { old.EndedAt = DateTimeOffset.UtcNow; old.EndedBy = by; old.End = null; } // remplacée par la nouvelle
                var run = new AlertRun { Id = NewId(), Name = m.Name, Title = m.Title, Text = m.Text, Color = m.Color, Exercise = exercise, Info = info, Style = info ? AlertRun.Styles.Contains(b.Style) ? b.Style : "coin" : null, MessageId = m.Id, By = by, At = DateTimeOffset.UtcNow, Until = info ? DateTimeOffset.UtcNow.AddMinutes(Math.Clamp(b.Minutes ?? 30, 1, 1440)) : null,
                    PlaceIds = places.Select(p => p.Id).ToArray(), Where = places.Length == 0 ? "Tout l'établissement" : string.Join(", ", places.Select(p => p.Name)) };
                foreach (var p in s.Pc.Postes) if (s.Pc.PlaceOf(p) is var place && (places.Length == 0 || places.Contains(place))) run.Receipts[p.Id] = new() { On = Online(p), Name = p.Name, Place = place?.Name ?? "" };
                foreach (var x in s.Screens) if (s.Pc.Places.Find(p => p.ScreenIds.Contains(x.Id) && (places.Length == 0 || places.Contains(p))) is var place && (places.Length == 0 || place is not null)) run.Receipts[x.Id] = new() { On = Lit(x), Name = x.Login, Place = place?.Name ?? "", Screen = true };
                s.Pc.Alerts.Insert(0, run);
                if (s.Pc.Alerts.Count > 100) s.Pc.Alerts.RemoveRange(100, s.Pc.Alerts.Count - 100);
                return run;
            });
            if (a is null) return No(info && store.Read(s => s.Pc.Running is { Info: false }) ? "Une alerte est en cours. Terminez-la avant d'envoyer un message global." : "Ce message ou ce lieu n'existe plus.");
            signal.Fire();
            log.LogWarning("{Genre} déclenchée par {Qui} : {Message}, {Lieu}", info ? "Message global" : exercise ? "ALERTE (exercice)" : "ALERTE RÉELLE", by, a.Name, a.Where);
            return Results.Ok(new { a.Id });
        });
        admin.MapPost("/alert/{id}/end", (HttpContext c, string id) =>
        {
            if (!MayInform(c)) return Results.StatusCode(403);
            var (by, urgent) = (Who(c), May(c));
            var done = store.Write(s =>
            {
                if (s.Pc.Running is not { } a || a.Id != id || !a.Info && !urgent) return false;
                a.EndedAt = DateTimeOffset.UtcNow; a.EndedBy = by; a.End = a.Info ? null : s.Pc.Messages.Find(m => m.End) ?? AlertMessage.Samples()[2];
                return true;
            });
            signal.Fire();
            if (done) log.LogWarning("Fin d'alerte envoyée par {Qui}", by);
            return done ? Results.NoContent() : Results.NotFound();
        });
        owner.MapPut("/alert/messages", (AlertMessage[] b) =>
        {
            var list = new List<AlertMessage>();
            if (b.Length > 12) return No("Douze messages au maximum, message de fin compris.");
            foreach (var m in b)
            {
                if (Clean(m.Name, 30) is not { } name || Clean(m.Title, 60) is not { } title || Clean(m.Text, 300) is not { } text) return No("Chaque message a besoin d'un nom, d'un titre et d'une consigne.");
                list.Add(new() { Id = m.Id is { Length: > 0 and <= 40 } i && list.All(x => x.Id != i) ? i : NewId(), Name = name, Title = title, Text = text, Color = Scene.Hex(m.Color, "#b3141b"), End = m.End });
            }
            if (list.Count(m => m.End) != 1 || list.Count < 2) return No("Il faut au moins un message d'alerte, et un seul message de fin.");
            store.Write(s => { s.Pc.Messages = list; });
            return Results.NoContent();
        });
        app.MapPost("/api/screen/alert", (HttpContext c, string id, bool ended) =>
        {
            if (screenOf(c) is not { } screen) return Results.Unauthorized();
            store.Touch(s => { if (s.Pc.Alerts.FirstOrDefault() is { } a && a.Id == id && a.Receipts.TryGetValue(screen, out var r)) { r.Shown ??= DateTimeOffset.UtcNow; if (ended) r.EndShown ??= DateTimeOffset.UtcNow; } return true; });
            return Results.NoContent();
        });

        // ---------- Trailers ----------
        // Un trailer part sur les PC, hors des écrans confiés et sans validation : il faut un éditeur sans limite.
        var videos = edit.MapGroup("").AddEndpointFilter(async (c, next) => store.Read(s => s.Users.Find(u => u.Id == c.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier))) is { Everywhere: true, Asks: false }
            ? await next(c) : Results.Json(new { error = "Les trailers demandent un éditeur qui gère tous les écrans, sans validation." }, statusCode: 403));
        videos.MapGet("/trailers", () => store.Read(s => new
        {
            trailers = s.Pc.Trailers.ToArray(), rules = s.Pc.Rules, active = s.Pc.Rules.ActiveAt(DateTime.Now),
            places = s.Pc.Places.Select(p => new { p.Id, p.Name, pcs = s.Pc.Postes.Count(x => s.Pc.PlaceOf(x)?.Id == p.Id) }).ToArray(),
            postes = s.Pc.Postes.Select(p => { var files = Wanted(s, p).Select(t => t.File).Distinct().ToArray(); return new { p.Name, place = s.Pc.PlaceOf(p)?.Name, online = Online(p), activity = Online(p) ? p.Activity : "", playing = Online(p) ? s.Pc.Trailers.Find(t => t.Id == p.Playing)?.Title : null, p.Problem, wanted = files.Length, ready = files.Count(p.Files.Contains) }; })
                .Where(p => p.wanted > 0).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
        }));
        videos.MapPost("/trailers", (Trailer b, CancellationToken ct) => SaveTrailer(null, b, ct));
        videos.MapPut("/trailers/{id}", (string id, Trailer b, CancellationToken ct) => SaveTrailer(id, b, ct));
        videos.MapDelete("/trailers/{id}", (string id) => { store.Write(s => { s.Pc.Trailers.RemoveAll(t => t.Id == id); }); signal.Fire(); return Results.NoContent(); });
        async Task<IResult> SaveTrailer(string? id, Trailer b, CancellationToken ct)
        {
            var file = store.Read(s => s.Media.Find(m => m.Id == b.MediaId) is { Kind: "video", Status: "ready" } m ? m.Files[0] : null);
            if (file is null) return No("Choisissez une vidéo prête.");
            if (!file.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) return No("Windows ne lit pas ce format sur tous les PC. Réimportez la vidéo en MP4.");
            if (b.From is { } from && b.Until is { } until && until < from) return No("La date de fin doit suivre la date de début.");
            if (!await Hash(file, ct)) return Results.Json(new { error = "Cette vidéo est introuvable sur le serveur." }, statusCode: 503);
            var r = store.Write(s =>
            {
                var places = (b.PlaceIds ?? []).Where(x => s.Pc.Places.Any(p => p.Id == x)).Distinct().ToArray();
                if (places.Length == 0) return No("Choisissez au moins un lieu.");
                var t = s.Pc.Trailers.Find(t => t.Id == id);
                if (t is null) { if (id is not null) return Results.NotFound(); if (s.Pc.Trailers.Count >= 50) return No("Cinquante trailers au maximum."); s.Pc.Trailers.Add(t = new Trailer { Id = NewId() }); }
                (t.MediaId, t.Title, t.Info, t.PlaceIds, t.From, t.Until) = (b.MediaId, Clean(b.Title) ?? s.Media.Find(m => m.Id == b.MediaId)?.Name ?? "Trailer", Clean(b.Info, 120) ?? "", places, b.From, b.Until);
                return Results.Ok(new { t.Id });
            });
            signal.Fire(); return r;
        }
        async Task<bool> Hash(string file, CancellationToken ct)
        {
            if (store.Read(s => s.Pc.Hashes.ContainsKey(file))) return true;
            var path = Path.Combine(mediaDir, file);
            if (!File.Exists(path)) return false;
            await using var f = File.OpenRead(path); var sum = Convert.ToHexString(await SHA256.HashDataAsync(f, ct));
            store.Write(s => { foreach (var k in s.Pc.Hashes.Keys.Where(k => s.Media.All(m => !m.Files.Contains(k))).ToArray()) s.Pc.Hashes.Remove(k); s.Pc.Hashes[file] = sum; });
            return true;
        }
        videos.MapPut("/trailers/rules", (TrailerRules b) =>
        {
            b.Days = (b.Days ?? []).Where(d => d is >= 1 and <= 7).Distinct().Order().ToArray();
            b.Idle = Math.Clamp(b.Idle, 1, 120);
            if (b.Days.Length == 0) return No("Choisissez au moins un jour.");
            if (b.To != TimeOnly.MinValue && b.To <= b.From) return No("L'heure de fin doit venir après l'heure de début.");
            store.Write(s => { s.Pc.Rules = b; }); signal.Fire(); return Results.NoContent();
        });
        IEnumerable<(Trailer T, string File, string Sha, long Size)> Wanted(State s, Poste p)
        {
            var place = s.Pc.PlaceOf(p)?.Id; var today = DateOnly.FromDateTime(DateTime.Now);
            if (!s.Pc.TrailersOn || place is null) yield break;
            foreach (var t in s.Pc.Trailers)
                if (t.PlaceIds.Contains(place) && !(t.Until < today) && s.Media.Find(m => m.Id == t.MediaId) is { Kind: "video", Status: "ready" } m && s.Pc.Hashes.TryGetValue(m.Files[0], out var sha)) yield return (t, m.Files[0], sha, m.Size);
        }

        // ---------- Dialogue avec les PC ----------
        // Chaque demande et chaque réponse est signée : un autre ordinateur du réseau ne peut ni se faire passer pour un PC, ni envoyer une fausse alerte.
        (string Id, byte[] Secret, string Nonce)? Caller(HttpContext c, byte[] body)
        {
            string id = c.Request.Headers["X-Poste"].ToString(), nonce = c.Request.Headers["X-Nonce"].ToString(), sign = c.Request.Headers["X-Signature"].ToString();
            if (id.Length != 32 || !id.All(char.IsAsciiHexDigit) || nonce.Length is < 16 or > 64) return null;
            var (key, on) = store.Read(s => (s.Pc.Key, s.Pc.AlertsOn || s.Pc.TrailersOn));
            if (key == "" || !on) return null;
            var secret = Secret(key, id);
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(secret, "demande", c.Request.Path, nonce, Sha(body))), Encoding.UTF8.GetBytes(sign)) ? (id, secret, nonce) : null;
        }
        app.MapPost("/api/poste/sync", async (HttpContext c) =>
        {
            using var ms = new MemoryStream();
            if (c.Request.ContentLength is null or > 100_000) return Results.StatusCode(413);
            await c.Request.Body.CopyToAsync(ms, c.RequestAborted);
            if (Caller(c, ms.ToArray()) is not { } who) return Results.Unauthorized();
            PosteReport r;
            try { r = JsonSerializer.Deserialize<PosteReport>(ms.ToArray(), Web)!; } catch (JsonException) { return Results.BadRequest(); }
            var isNew = false;
            store.Touch(s =>
            {
                var p = s.Pc.Postes.Find(p => p.Id == who.Id);
                if (p is null) { if (s.Pc.Postes.Count >= 5000) return false; isNew = true; s.Pc.Postes.Add(p = new Poste { Id = who.Id }); }
                isNew |= p.Name != (Clean(r.Name) ?? "PC") || p.Version != (Clean(r.Version, 20) ?? "");
                p.Name = Clean(r.Name) ?? "PC"; p.Version = Clean(r.Version, 20) ?? ""; p.LastSeen = DateTimeOffset.UtcNow;
                p.Activity = r.Activity is "free" or "busy" or "playing" ? r.Activity : ""; p.Playing = Clean(r.Playing); p.Problem = Clean(r.Problem, 200); p.Files = (r.Files ?? []).Take(100).ToArray();
                if (r.AlertId is not null && s.Pc.Alerts.Find(a => a.Id == r.AlertId) is { } a)
                {
                    if (!a.Receipts.TryGetValue(p.Id, out var to)) a.Receipts[p.Id] = to = new() { Name = p.Name, Place = s.Pc.PlaceOf(p)?.Name ?? "" }; // PC allumé pendant l'alerte
                    if (r.Shown) to.Shown ??= DateTimeOffset.UtcNow; if (r.Read) to.Read ??= DateTimeOffset.UtcNow; if (r.EndShown) to.EndShown ??= DateTimeOffset.UtcNow;
                }
                foreach (var (id, n) in r.Plays ?? []) if (s.Pc.Trailers.Find(t => t.Id == id) is { } t) t.Plays += Math.Clamp(n, 0, 10_000);
                foreach (var (id, n) in r.Views ?? []) if (s.Pc.Trailers.Find(t => t.Id == id) is { } t) t.Views += Math.Clamp(n, 0, 10_000);
                return true;
            });
            if (isNew) store.Write(_ => { });
            // La réponse attend un changement, 20 secondes au plus : une alerte part ainsi tout de suite.
            var until = DateTime.UtcNow.AddSeconds(20); string body, seen;
            while (true)
            {
                var wake = signal.Next;
                body = store.Read(s =>
                {
                    if (s.Pc.Postes.Find(p => p.Id == who.Id) is not { } p) return "{}";
                    p.LastSeen = DateTimeOffset.UtcNow;
                    var a = s.Pc.For(s.Pc.PlaceOf(p)?.Id); var now = DateTime.Now; var today = DateOnly.FromDateTime(now); var rules = s.Pc.Rules; var wanted = Wanted(s, p).ToArray();
                    return JsonSerializer.Serialize(new
                    {
                        alert = a is null || a.EndedAt is not null && a.End is null ? null : new { a.Id, a.Title, a.Text, a.Color, a.Exercise, a.Info, a.Style, a.Until, end = a.EndedAt is null ? null : new { a.End!.Title, a.End.Text, a.End.Color } },
                        files = wanted.DistinctBy(w => w.File).Select(w => new { w.File, w.Sha, w.Size }),
                        trailers = rules.ActiveAt(now) ? wanted.Where(w => !(w.T.From > today)).Select(w => new { w.T.Id, w.T.Title, w.T.Info, w.File }).ToArray() : [],
                        rules.Idle, rules.Sound, rules.Invite
                    }, Web);
                });
                seen = Sha(Encoding.UTF8.GetBytes(body));
                var left = until - DateTime.UtcNow;
                if (seen != r.Seen || left <= TimeSpan.Zero) break;
                await Task.WhenAny(wake, Task.Delay(left < TimeSpan.FromSeconds(5) ? left : TimeSpan.FromSeconds(5), c.RequestAborted)); // les horaires changent aussi sans signal
                if (c.RequestAborted.IsCancellationRequested) return Results.Empty;
            }
            c.Response.Headers["X-SignTower-Now"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(); // l'en-tête Date est posé à la demande, jusqu'à 20 secondes plus tôt
            c.Response.Headers["X-Signature"] = Sign(who.Secret, "réponse", who.Nonce, seen);
            return Results.Text(body, "application/json");
        });
        app.MapGet("/api/poste/video/{file}", async (HttpContext c, string file) =>
        {
            if (Caller(c, []) is not { } who) return Results.Unauthorized();
            if (!store.Read(s => s.Pc.Postes.Find(p => p.Id == who.Id) is { } p && Wanted(s, p).Any(w => w.File == file))) return Results.NotFound();
            var path = Path.Combine(mediaDir, file);
            if (!File.Exists(path)) return Results.NotFound();
            if (!await Copies.WaitAsync(0)) { c.Response.Headers.RetryAfter = "30"; return Results.StatusCode(503); }
            c.Response.OnCompleted(() => { Copies.Release(); return Task.CompletedTask; });
            return Results.File(path, "video/mp4", enableRangeProcessing: true);
        });
    }
    static bool Online(Poste p) => p.LastSeen > DateTimeOffset.UtcNow.AddSeconds(-50);
    static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
}
