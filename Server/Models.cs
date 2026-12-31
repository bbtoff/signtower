using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

class Media
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>image, video ou pdf.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Un fichier, ou une image par page pour un PDF.</summary>
    public string[] Files { get; set; } = [];
    public string? FolderId { get; set; }
    public long Size { get; set; }
    public DateTimeOffset Added { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>ready, waiting, converting ou failed.</summary>
    public string Status { get; set; } = "ready";
    public int Progress { get; set; }
    public string? Error { get; set; }
    /// <summary>Présentation convertie : ses pages se comportent comme celles d'un PDF.</summary>
    public bool Deck { get; set; }
    /// <summary>Dernier jour d'affichage. Ensuite le fichier est ignoré partout, sans être supprimé.</summary>
    public DateOnly? Until { get; set; }
    [JsonIgnore] public DateTimeOffset? Ends => Until is { } u ? new DateTimeOffset(u.AddDays(1).ToDateTime(TimeOnly.MinValue)) : null;
    /// <summary>Remarque affichée sous le fichier, par exemple un rendu à vérifier.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Note { get; set; }
    /// <summary>Média dont ce fichier prendra la place une fois prêt.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ReplacesId { get; set; }
    /// <summary>Fichier d'origine, gardé jusqu'à la fin de la conversion.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Source { get; set; }
}

class Folder
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? ParentId { get; set; }
}

class User
{
    public string Id { get; set; } = "";
    public string Login { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    /// <summary>admin, editor, contributor (programme seulement ses propres informations), ou viewer (regarde seulement).</summary>
    public string Role { get; set; } = "editor";
    /// <summary>Écrans confiés à cette personne. Rien : tous, y compris ceux ajoutés plus tard.</summary>
    public string[]? ScreenIds { get; set; }
    /// <summary>Ce qu'elle prépare attend l'accord d'un administrateur avant d'être affiché.</summary>
    public bool NeedsApproval { get; set; }
    [JsonIgnore] public bool Admin => Role == "admin";
    [JsonIgnore] public bool Asks => NeedsApproval && Role is ("editor" or "contributor");
    [JsonIgnore] public bool Everywhere => Admin || ScreenIds is null;
    public bool Manages(string screenId) => Everywhere || ScreenIds!.Contains(screenId);
    /// <summary>Change avec le mot de passe : les sessions ouvertes ailleurs sont alors fermées.</summary>
    public string Stamp { get; set; } = Guid.NewGuid().ToString("N");
}

class PlaylistItem
{
    public string MediaId { get; set; } = "";
    /// <summary>Durée d'une image, ou de chaque page d'un PDF. Une vidéo est lue en entier.</summary>
    public int Seconds { get; set; } = 10;
    /// <summary>Pages d'un PDF, par exemple « 1-3, 5 ». Vide : toutes.</summary>
    public string Pages { get; set; } = "";
}

class Playlist
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<PlaylistItem> Items { get; set; } = [];
}

/// <summary>Zone d'une composition. Position et taille sont en pourcentage de l'écran.</summary>
class Zone
{
    public string Id { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    /// <summary>empty, media, playlist, ticker (texte déroulant), text, clock, weather, agenda ou model (affiche toute faite).</summary>
    public string Type { get; set; } = "empty";
    public string? MediaId { get; set; }
    public string? PlaylistId { get; set; }
    public int Seconds { get; set; } = 10;
    public string Fit { get; set; } = "cover";
    public bool Fade { get; set; } = true;
    /// <summary>Passage d'un contenu au suivant : fade, none, slide, up ou zoom. Vide : selon Fade (avant la version 5.1).</summary>
    public string Transition { get; set; } = "";
    public bool Sound { get; set; }
    public string Text { get; set; } = "";
    public string Color { get; set; } = "#ffffff";
    public string Background { get; set; } = "#0b6b75";
    public double Size { get; set; } = 6;
    public int Speed { get; set; } = 2;
    /// <summary>Texte déroulant : left, right, bounce, up, lines ou fade.</summary>
    public string Scroll { get; set; } = "left";
    /// <summary>Texte ou widget posé sur le contenu, sans fond.</summary>
    public bool Clear { get; set; }
    /// <summary>Horloge : both, time ou date.</summary>
    public string Clock { get; set; } = "both";
    /// <summary>Horloge : digital, analog, numbers, flip, led ou words.</summary>
    public string Look { get; set; } = "digital";
    public bool ShowSeconds { get; set; }
    public string? AgendaId { get; set; }
    /// <summary>Agenda : list, day ou next.</summary>
    public string AgendaView { get; set; } = "list";
    public string AgendaTitle { get; set; } = "";
    public int AgendaDays { get; set; } = 7;
    public bool ShowPlace { get; set; } = true;
    public string City { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    /// <summary>Jours de prévision affichés, de 0 à 3.</summary>
    public int Days { get; set; } = 3;
    /// <summary>Affiche : info, sante, evenement, rappel ou bienvenue. Le message est dans Text, la photo dans MediaId.</summary>
    public string Model { get; set; } = "info";
    public string Title { get; set; } = "";
    public DateOnly? Day { get; set; }
    public string Hours { get; set; } = "";
    public string Where { get; set; } = "";
}

partial class Scene
{
    public bool Portrait { get; set; }
    public string Background { get; set; } = "#000000";
    /// <summary>Occupe tout l'écran, quelle que soit son orientation (programmations).</summary>
    public bool Fill { get; set; }
    public List<Zone> Zones { get; set; } = [];

    /// <summary>Vrai si l'écran aurait quelque chose à montrer maintenant.</summary>
    public bool HasContent(State s) => Zones.Any(z => z.Type is "ticker" or "text" or "clock" or "weather" or "model" || z.Type == "agenda" && z.AgendaId is not null
        || Files(s, z.MediaId, 1, "").Any() || (s.Playlists.Find(p => p.Id == z.PlaylistId)?.Items ?? []).Any(i => Files(s, i.MediaId, 1, "").Any()));

    public Scene Copy() => JsonSerializer.Deserialize<Scene>(JsonSerializer.Serialize(this))!;

    /// <summary>Ramène tout dans des limites sûres, quoi qu'ait envoyé le navigateur.</summary>
    public Scene Checked(State s)
    {
        Background = Hex(Background, "#000000");
        Zones = Zones.Take(30).ToList();
        foreach (var z in Zones)
        {
            z.Id = z.Id is { Length: > 0 and <= 40 } ? z.Id : Guid.NewGuid().ToString("N");
            z.W = Math.Clamp(z.W, 2, 100); z.H = Math.Clamp(z.H, 2, 100);
            z.X = Math.Clamp(z.X, 0, 100 - z.W); z.Y = Math.Clamp(z.Y, 0, 100 - z.H);
            z.Seconds = Math.Clamp(z.Seconds, 1, 3600);
            z.Size = Math.Clamp(z.Size, 1, 40); z.Speed = Math.Clamp(z.Speed, 1, 3);
            z.Fit = z.Fit == "contain" ? "contain" : "cover";
            z.Text = z.Text is null ? "" : z.Text[..Math.Min(z.Text.Length, 2000)];
            z.Color = Hex(z.Color, "#ffffff"); z.Background = Hex(z.Background, "#0b6b75");
            if (z.Clock is not ("time" or "date")) z.Clock = "both";
            if (z.Look is not ("analog" or "numbers" or "flip" or "led" or "words")) z.Look = "digital";
            if (z.Scroll is not ("right" or "bounce" or "up" or "lines" or "fade")) z.Scroll = "left";
            if (z.Transition is not ("fade" or "none" or "slide" or "up" or "zoom")) z.Transition = z.Fade ? "fade" : "none";
            z.Fade = z.Transition != "none";
            if (z.AgendaView is not ("day" or "next")) z.AgendaView = "list";
            z.AgendaDays = Math.Clamp(z.AgendaDays, 1, 31);
            z.AgendaTitle = z.AgendaTitle is null ? "" : z.AgendaTitle[..Math.Min(z.AgendaTitle.Length, 80)];
            if (z.Type != "agenda" || s.Agendas.All(a => a.Id != z.AgendaId)) z.AgendaId = null;
            z.City = z.City is null ? "" : z.City[..Math.Min(z.City.Length, 80)];
            z.Lat = Math.Clamp(z.Lat, -90, 90); z.Lon = Math.Clamp(z.Lon, -180, 180); z.Days = Math.Clamp(z.Days, 0, 3);
            if (z.Model is not ("sante" or "evenement" or "rappel" or "bienvenue")) z.Model = "info";
            z.Title = Cut(z.Title, 80); z.Hours = Cut(z.Hours, 40); z.Where = Cut(z.Where, 80);
            if (z.Type is not ("media" or "model") || s.Media.All(m => m.Id != z.MediaId)) z.MediaId = null;
            if (z.Type != "playlist" || s.Playlists.All(p => p.Id != z.PlaylistId)) z.PlaylistId = null;
            if (z.Type is not ("ticker" or "text" or "clock" or "weather" or "agenda" or "model") && z.MediaId is null && z.PlaylistId is null) z.Type = "empty";
        }
        return this;
    }

    static string Cut(string? t, int max) => t is null ? "" : t[..Math.Min(t.Length, max)];

    /// <summary>Ce que reçoit un écran : la composition avec ses fichiers et ses durées.</summary>
    public object Resolve(State s, Weather w, Agendas g) => new
    {
        Portrait, Background, Fill,
        zones = Zones.Where(z => z.Type != "empty").Select(z => new
        {
            z.Id, z.X, z.Y, z.W, z.H, z.Type, z.Fit, z.Fade, z.Sound, z.Text, z.Color, z.Background, z.Size, z.Speed, z.Clear, z.Clock, z.ShowSeconds, z.City, z.Days, z.Look, z.Scroll, z.AgendaView, z.AgendaDays, z.ShowPlace,
            model = z.Type == "model" ? new { kind = z.Model, z.Title, z.Day, z.Hours, z.Where, photo = Picture(s, z.MediaId) is not null, logo = Picture(s, s.Brand.LogoId) is not null, s.Brand.Name, s.Brand.Color, s.Brand.Accent } : null,
            transition = z.Transition is "" ? z.Fade ? "fade" : "none" : z.Transition,
            agendaTitle = z.AgendaTitle is "" ? s.Agendas.Find(a => a.Id == z.AgendaId)?.Name : z.AgendaTitle,
            // Le lieu ne part vers les écrans que si on a choisi de le montrer.
            events = z.Type == "agenda" ? g.Get(z.AgendaId)?.Where(e => e.Start < DateTimeOffset.UtcNow.AddDays(z.AgendaDays + 8).ToUnixTimeMilliseconds()).Select(e => z.ShowPlace ? e : e with { Place = "" }).ToArray() : null,
            weather = z.Type == "weather" ? w.Get(Weather.Key(z.Lat, z.Lon)) : null,
            items = z.Type switch
            {
                // La photo puis le logo : chaque appareil copie ces fichiers comme les autres.
                "model" => new[] { z.MediaId, s.Brand.LogoId }.Select(i => Picture(s, i)).OfType<SceneFile>().ToArray(),
                "media" => Files(s, z.MediaId, z.Seconds, "").ToArray(),
                "playlist" => (s.Playlists.Find(p => p.Id == z.PlaylistId)?.Items ?? []).SelectMany(i => Files(s, i.MediaId, i.Seconds, i.Pages)).ToArray(),
                _ => []
            }
        }).ToArray()
    };

    static SceneFile? Picture(State s, string? id) => id is not null && s.Media.Find(m => m.Id == id) is { Kind: "image", Status: "ready" } m ? new("image", "/media/" + m.Files[0], 10) : null;

    static IEnumerable<SceneFile> Files(State s, string? id, int seconds, string pages)
    {
        if (s.Media.Find(m => m.Id == id) is not { } m || m.Ends <= DateTimeOffset.Now) return [];
        var kind = m.Kind == "video" ? "video" : "image";
        var chosen = m.Kind == "pdf" ? PageNumbers(pages, m.Files.Length).Select(n => m.Files[n - 1]) : m.Files;
        return chosen.Select(f => new SceneFile(kind, "/media/" + f, seconds, m.Ends?.ToUnixTimeMilliseconds()));
    }

    static IEnumerable<int> PageNumbers(string pages, int count)
    {
        var list = new List<int>();
        foreach (Match m in PagePattern().Matches(pages ?? ""))
        {
            if (!int.TryParse(m.Groups[1].Value, out var a)) continue;
            var b = m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out var e) ? Math.Min(e, count) : a;
            for (var n = Math.Max(a, 1); n <= b && n <= count && list.Count < 1000; n++) list.Add(n);
        }
        return list.Count > 0 ? list : Enumerable.Range(1, count);
    }

    public static string Hex(string? v, string other) => v is not null && HexPattern().IsMatch(v) ? v : other;
    [GeneratedRegex(@"^#[0-9a-fA-F]{6}\z")] private static partial Regex HexPattern();
    [GeneratedRegex(@"(\d+)(?:\s*-\s*(\d+))?")] private static partial Regex PagePattern();
}

/// <summary>Until : fin d'affichage, en millisecondes depuis 1970, respectée même sans serveur.</summary>
record SceneFile(string Kind, string Src, int Seconds, long? Until = null);

/// <summary>Charte de l'établissement, reprise par toutes les affiches.</summary>
class Brand
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#08434c";
    public string Accent { get; set; } = "#ffb81c";
    public string? LogoId { get; set; }
}

class Layout
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public Scene Draft { get; set; } = new();
    public Scene? Published { get; set; }
    [JsonIgnore] public IEnumerable<Scene> Scenes => Published is null ? [Draft] : [Draft, Published];
    [JsonIgnore] public bool Changed => Published is null || JsonSerializer.Serialize(Draft) != JsonSerializer.Serialize(Published);
}

class Screen
{
    public string Id { get; set; } = "";
    public string Login { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string? TokenHash { get; set; }
    public string? LayoutId { get; set; }
    public int IntervalMinutes { get; set; } = 5;
    public bool CaptureRequested { get; set; }
    public DateTimeOffset? LastSeen { get; set; }
    public string? Version { get; set; }
    public DateTimeOffset? LastCapture { get; set; }
    /// <summary>Mise à jour demandée depuis la page Écrans.</summary>
    public bool UpdateRequested { get; set; }
    /// <summary>Erreur déjà connue au moment de la demande.</summary>
    [JsonIgnore] public string UpdateBefore { get; set; } = "";
    /// <summary>Ce que le PC en dit : vide si son client ne sait pas se mettre à jour, sinon « pret », « en cours » ou une erreur.</summary>
    [JsonIgnore] public string Update { get; set; } = "";
}

/// <summary>Contenu affiché sur une tranche horaire, à la place de la présentation permanente.</summary>
class Slot
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string? OwnerId { get; set; }
    public string[] ScreenIds { get; set; } = [];
    /// <summary>Une composition publiée, ou un contenu créé pour l'occasion.</summary>
    public string? LayoutId { get; set; }
    public Scene? Scene { get; set; }
    /// <summary>Faux : seulement le jour Date. Vrai : les jours choisis, de Date à Until.</summary>
    public bool Repeat { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly? Until { get; set; }
    /// <summary>1 pour lundi, 7 pour dimanche.</summary>
    public int[] Days { get; set; } = [];
    public TimeOnly From { get; set; }
    /// <summary>00:00 veut dire minuit, à la fin de la journée.</summary>
    public TimeOnly To { get; set; }

    int Start => From.Hour * 60 + From.Minute;
    int End => To == TimeOnly.MinValue ? 1440 : To.Hour * 60 + To.Minute;
    [JsonIgnore] public bool ValidHours => End > Start;
    public bool Occurs(DateOnly d) => Repeat
        ? d >= Date && (Until is null || d <= Until) && Days.Contains(d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek) : d == Date;
    public bool ActiveAt(DateTime t) => Occurs(DateOnly.FromDateTime(t)) && t.Hour * 60 + t.Minute is var m && m >= Start && m < End;
    /// <summary>Débuts et fins des prochains créneaux, en millisecondes depuis 1970.</summary>
    public long[][] Times(DateOnly first, int days) => Enumerable.Range(0, days).Select(i => first.AddDays(i)).Where(Occurs)
        .Select(d => new[] { Start, End }.Select(m => new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue).AddMinutes(m)).ToUnixTimeMilliseconds()).ToArray()).ToArray();
    DateOnly? Last => Repeat ? Until : Date;
    public bool Finished(DateTime t) => Last is { } l && l.ToDateTime(TimeOnly.MinValue).AddMinutes(End) <= t;
    /// <summary>Premier jour commun, s'il y en a un.</summary>
    public DateOnly? Meets(Slot o)
    {
        if (Start >= o.End || o.Start >= End) return null;
        var first = Date > o.Date ? Date : o.Date;
        for (var i = 0; i < 7; i++) if (first.DayNumber + i <= DateOnly.MaxValue.DayNumber && Occurs(first.AddDays(i)) && o.Occurs(first.AddDays(i))) return first.AddDays(i);
        return null;
    }
}

/// <summary>Agenda Google. Path contient l'adresse secrète : elle reste sur le serveur.</summary>
class Agenda
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
}

class State
{
    /// <summary>Contact transmis au service météo, qui l'exige pour prévenir en cas de problème.</summary>
    public string? WeatherContact { get; set; }
    public List<Slot> Slots { get; set; } = [];

    /// <summary>Programmation en cours. Celle d'un jour précis passe avant celle qui se répète.</summary>
    public Slot? Current(string screenId, DateTime t) => Slots.Where(p => p.ScreenIds.Contains(screenId) && p.ActiveAt(t) && SceneOf(p)?.HasContent(this) == true)
        .OrderBy(p => p.Repeat).FirstOrDefault();
    /// <summary>Programmations des prochains jours, pour qu'un écran les suive même si le serveur ne répond plus.</summary>
    public IEnumerable<(Scene Scene, long[][] Times)> Upcoming(string screenId, DateTime t) => Slots
        .Where(p => p.ScreenIds.Contains(screenId) && SceneOf(p)?.HasContent(this) == true).OrderBy(p => p.Repeat)
        .Select(p => (SceneOf(p)!, p.Times(DateOnly.FromDateTime(t), 7))).Where(p => p.Item2.Length > 0);
    public Scene? SceneOf(Slot p) => p.Scene ?? Layouts.Find(l => l.Id == p.LayoutId)?.Published;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? AdminHash { get; set; }
    public List<User> Users { get; set; } = [];
    public List<Folder> Folders { get; set; } = [];
    public List<Media> Media { get; set; } = [];
    public List<Playlist> Playlists { get; set; } = [];
    public List<Layout> Layouts { get; set; } = [];
    public List<Screen> Screens { get; set; } = [];
    public List<Agenda> Agendas { get; set; } = [];
    public List<Proposal> Proposals { get; set; } = [];
    public PosteState Pc { get; set; } = new();
    public LdapSettings Ldap { get; set; } = new();
    public MailSettings Mail { get; set; } = new();
    public Brand Brand { get; set; } = new();
    /// <summary>Pages de gestion seulement en connexion chiffrée.</summary>
    public bool HttpsOnly { get; set; }

    /// <summary>Liste unique du premier prototype, reprise une seule fois.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<OldMedia>? Playlist { get; set; }

    /// <summary>Range un fichier prêt, ou lui fait prendre la place de l'ancien. Rend les fichiers devenus inutiles.</summary>
    public string[] Settle(Media m)
    {
        if (m.ReplacesId is null) return [];
        var target = Media.Find(x => x.Id == m.ReplacesId);
        m.ReplacesId = null;
        if (target is null) return []; // l'ancien a été supprimé entre-temps : le nouveau reste un média ordinaire
        var old = target.Files;
        (target.Files, target.Kind, target.Size, target.Added, target.Deck, target.Note) = (m.Files, m.Kind, m.Size, DateTimeOffset.UtcNow, m.Deck, m.Note);
        Media.Remove(m);
        return old;
    }

    public bool Upgrade()
    {
        if (AdminHash is not null) Users.Add(new User { Id = Guid.NewGuid().ToString("N"), Login = "admin", PasswordHash = AdminHash, Role = "admin" });
        AdminHash = null;
        if (Playlist is { Count: > 0 })
        {
            Media = Playlist.Select(o => new Media { Id = o.Id, Name = Path.GetFileNameWithoutExtension(o.Name), Kind = o.Kind, Files = [o.File] }).ToList();
            var list = new Playlist
            {
                Id = Guid.NewGuid().ToString("N"), Name = "Ma première liste",
                Items = Playlist.Select(o => new PlaylistItem { MediaId = o.Id, Seconds = Math.Max(1, o.Seconds) }).ToList()
            };
            var scene = new Scene { Zones = [new Zone { Id = Guid.NewGuid().ToString("N"), W = 100, H = 100, Type = "playlist", PlaylistId = list.Id, Fit = "contain" }] };
            var layout = new Layout { Id = Guid.NewGuid().ToString("N"), Name = "Plein écran", Draft = scene, Published = scene.Copy() };
            Playlists.Add(list);
            Layouts.Add(layout);
            foreach (var x in Screens) x.LayoutId = layout.Id;
        }
        Playlist = null;
        return true;
    }
}

record OldMedia(string Id, string Name, string File, string Kind, int Seconds);

/// <summary>Données dans un fichier JSON, écrit de façon atomique.</summary>
class Store
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    readonly Lock gate = new();
    readonly string path;
    readonly State state;

    public Store(string path)
    {
        this.path = path;
        state = File.Exists(path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? new() : new();
        if (state.Playlist is not null || state.AdminHash is not null)
        {
            File.Copy(path, path + ".avant-etape-2", true);
            Write(s => s.Upgrade());
        }
    }

    public T Read<T>(Func<State, T> f) { lock (gate) return f(state); }
    /// <summary>Modifie sans écrire sur le disque (présence des écrans, toutes les 10 secondes).</summary>
    public T Touch<T>(Func<State, T> f) => Read(f);
    public T Write<T>(Func<State, T> f)
    {
        lock (gate)
        {
            var r = f(state);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(state, Json));
            File.Move(path + ".tmp", path, true);
            return r;
        }
    }
    public void Write(Action<State> f) => Write(s => { f(s); return true; });
}
