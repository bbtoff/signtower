using System.Drawing.Drawing2D;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SignTower.Poste;

/// <summary>Côté bureau : montre l'alerte, son rappel et les trailers. Aucune saisie, aucun son pour une alerte.</summary>
class Desk : ApplicationContext
{
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    readonly Control ui = new(); readonly System.Windows.Forms.Timer beat = new() { Interval = 250 };
    readonly DateTime born = DateTime.UtcNow; StreamWriter? writer;
    DeskOrders orders = new(null, [], false, 3, false, false);
    readonly List<Quiet> popups = []; readonly List<Reminder> reminders = [];
    string popped = "", understood = "", places = "", invited = ""; TrailerScreen? trailer; Invitation? invitation; int slow; DateTime notBefore;

    public Desk(string pipe)
    {
        _ = ui.Handle; beat.Tick += (_, _) => Beat(); beat.Start();
        _ = Listen(pipe);
    }

    async Task Listen(string name)
    {
        try
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Anonymous);
            await pipe.ConnectAsync(15_000).ConfigureAwait(false);
            writer = new(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, Encoding.UTF8);
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                if (JsonSerializer.Deserialize<DeskOrders>(line, Web) is { } o) ui.BeginInvoke(() => { orders = o; Apply(); });
        }
        catch (Exception e) when (e is IOException or TimeoutException or JsonException or InvalidOperationException) { }
        Environment.Exit(0); // le service s'est arrêté, ou n'a plus rien à montrer ici
    }

    void Say(string kind, string? value)
    {
        try { writer?.WriteLine(JsonSerializer.Serialize(new DeskEvent(kind, value), Web)); } catch (Exception e) when (e is IOException or ObjectDisposedException) { }
    }

    // ---------- Alerte ----------
    void Apply()
    {
        var a = orders.Alert; var key = a is null ? "" : a.Id + (a.End is null ? "" : "/fin");
        if (a is { End: null }) { StopTrailer(); invitation?.Close(); }
        if (key != popped) { popped = key; Clear(); if (a is not null) Pop(a); }
        else if (a is { End: null, Info: false } && understood == key) Remind(a);
        foreach (var r in reminders) r.Lost = orders.Lost;
        if (orders.Trailers.Length == 0) { StopTrailer(); invitation?.Close(); }
    }
    /// <summary>« Affiché » n'est dit que par le bureau visible : derrière un écran verrouillé, la fenêtre existe mais personne ne la voit.</summary>
    (string Kind, string Id)? owed;
    void Confirm() { if (owed is { } o && popups.Count > 0 && Native.InFront()) { owed = null; Say(o.Kind, o.Id); } }
    static string Layout() => string.Join(';', Screen.AllScreens.Select(s => s.Bounds.ToString()));
    void Clear() { foreach (var f in popups.Concat<Form>(reminders).ToArray()) f.Dispose(); popups.Clear(); reminders.Clear(); places = Layout(); }

    /// <summary>Le message sur chaque écran du PC, vidéoprojecteur compris.</summary>
    void Pop(AlertInfo a)
    {
        Clear(); var end = a.End;
        if (a is { Info: true, End: null, Style: "coin" or "haut" or "bas" or "plein" })
        {
            // Un message discret ne vient que sur l'écran principal, pas sur le vidéoprojecteur.
            foreach (var s in a.Style == "coin" ? [Screen.PrimaryScreen!] : Screen.AllScreens)
            {
                var n = new Note(s, a.Title, a.Text, a.Color, a.Style, a.Until); n.Done += () => { if (owed is { } o) { owed = null; Say(o.Kind, o.Id); } Clear(); understood = popped; Say("read", a.Id); };
                popups.Add(n); n.Show();
            }
            owed = ("shown", a.Id); Confirm(); return;
        }
        foreach (var s in Screen.AllScreens)
        {
            var p = new Popup(s, (a.Exercise ? "EXERCICE : " : "") + (end?.Title ?? a.Title), end?.Text ?? a.Text, end?.Color ?? a.Color, end is null && !a.Info ? "J'ai compris" : Quiet.Shut, a.Info && end is null ? a.Until : null);
            p.Done += () => { if (owed is { } o) { owed = null; Say(o.Kind, o.Id); } Clear(); if (end is null) { understood = popped; Say("read", a.Id); if (!a.Info) Remind(a); } };
            popups.Add(p); p.Show();
        }
        owed = (end is null ? "shown" : "end", a.Id); Confirm();
    }
    /// <summary>Bandeau qui reste jusqu'à la fin de l'alerte. Un clic rouvre le message.</summary>
    void Remind(AlertInfo a)
    {
        if (reminders.Count > 0 || popups.Count > 0) return;
        foreach (var s in Screen.AllScreens)
        {
            var r = new Reminder(s, (a.Exercise ? "EXERCICE : " : "") + a.Title + " en cours", a.Color) { Lost = orders.Lost };
            r.Again += () => Pop(a); reminders.Add(r); r.Show();
        }
    }

    // ---------- Trailers ----------
    void Beat()
    {
        if (++slow % 2 == 0) Confirm();
        if (popups.Count > 0 && orders.Alert is { Info: true, End: null, Until: { } until } && until <= DateTimeOffset.UtcNow) { Clear(); understood = popped; } // à l'heure annoncée, sans attendre personne
        if (slow % 6 == 0)
        {
            foreach (var f in popups.Concat<Form>(reminders)) Native.KeepOnTop(f);
            if (popups.Count + reminders.Count > 0 && places != Layout() && orders.Alert is { } a) { var closed = popups.Count == 0; Clear(); if (closed) Remind(a); else Pop(a); } // écran branché ou retiré
        }
        if (orders.Alert is { End: null, Info: false } || popups.Count > 0 || orders.Trailers.Length == 0) return;
        if (orders.Free)
        {
            if (trailer is null) { if (Native.IdleTime() >= TimeSpan.FromMinutes(orders.Idle) && DateTime.UtcNow > notBefore) StartTrailer(true, orders.Trailers); }
            else if (trailer.Moved()) StopTrailer(); // clavier ou souris : l'écran de connexion revient aussitôt
        }
        else if (trailer is null && invitation is null && DateTime.UtcNow - born > TimeSpan.FromMinutes(1) && slow % 20 == 0)
        {
            var set = string.Join(',', orders.Trailers.Select(t => t.Id));
            if (set == invited || !Native.MayNotify()) return; // une seule fois, et jamais pendant une présentation en plein écran
            invited = set; var t = orders.Trailers[Random.Shared.Next(orders.Trailers.Length)];
            invitation = new Invitation(t); invitation.FormClosed += (_, _) => invitation = null;
            invitation.Watch += () => { Say("view", t.Id); StartTrailer(false, [t]); }; invitation.Show();
        }
    }
    void StartTrailer(bool full, TrailerInfo[] list)
    {
        var s = trailer = new TrailerScreen(full, list, !full || orders.Sound);
        s.Playing += id => { Say("playing", full ? id : null); if (full) Say("play", id); };
        s.Problem += m => { Say("problem", m); notBefore = DateTime.UtcNow.AddMinutes(5); };
        s.FormClosed += (_, _) => { if (trailer == s) trailer = null; Say("playing", null); };
        s.Show();
    }
    void StopTrailer() => trailer?.Close();
}

/// <summary>Fenêtre toujours au-dessus, qui ne prend jamais le clavier : un message n'interrompt pas une frappe en cours.</summary>
class Quiet : Form
{
    protected readonly Screen Where;
    protected float Scale1 => DeviceDpi / 96f;
    protected int Px(float n) => (int)MathF.Round(n * Scale1);
    protected Quiet(Screen where)
    {
        Where = where; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true; AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true;
        Bounds = new(where.Bounds.X + 50, where.Bounds.Y + 50, 10, 10);
    }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 8; p.ClassStyle |= 0x20000; return p; } } // sans activation, hors barre des tâches, au-dessus, ombre
    protected void Round(int radius)
    {
        using var p = Shape(new(0, 0, Width, Height), radius); Region?.Dispose(); Region = new(p);
    }
    protected static GraphicsPath Shape(Rectangle r, int d)
    {
        var p = new GraphicsPath(); p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    protected Font Face(float size, FontStyle s = FontStyle.Regular) => new("Segoe UI", size * Scale1, s, GraphicsUnit.Pixel);
    protected static readonly Color Ink = ColorTranslator.FromHtml("#12262f"), Soft = ColorTranslator.FromHtml("#5b6678"), Violet = ColorTranslator.FromHtml("#0b6b75");
    protected static Color Safe(string hex) { try { return ColorTranslator.FromHtml(hex); } catch (Exception e) when (e is ArgumentException or FormatException) { return Color.Firebrick; } }
    protected Button Push(string text, Color back, Color ink, float size)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = back, ForeColor = ink, Font = Face(size, FontStyle.Bold), Cursor = Cursors.Hand, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new(Px(18), Px(6), Px(18), Px(6)), TabStop = false };
        b.FlatAppearance.BorderSize = 0; return b;
    }

    // ---------- Temps restant d'un message sans urgence ----------
    public const string Shut = "×  Fermer";
    DateTimeOffset? until; System.Windows.Forms.Timer? clock; protected string Rest = ""; protected Rectangle Foot; protected Font Tiny = null!;
    static string Remains(DateTimeOffset end)
    {
        var s = Math.Max(1, (int)Math.Ceiling((end - DateTimeOffset.UtcNow).TotalSeconds)); var m = Math.Max(1, (s + 57) / 60); // l'heure du serveur est connue à deux secondes près
        return "Se ferme tout seul dans " + (s < 60 ? s + " s" : m < 60 ? m + " min" : m % 60 == 0 ? m / 60 + " h" : $"{m / 60} h {m % 60:00}");
    }
    /// <summary>À appeler avant de placer les éléments : rend la hauteur de la ligne, ou zéro s'il n'y a pas d'heure de fin.</summary>
    protected int Count(DateTimeOffset? end, float size)
    {
        Tiny = Face(size); if ((until = end) is null) return 0;
        Rest = Remains(end!.Value); clock = new() { Interval = 500 };
        clock.Tick += (_, _) => { var now = Remains(until!.Value); if (now == Rest) return; Rest = now; Invalidate(Foot); };
        clock.Start(); return TextRenderer.MeasureText("Se ferme", Tiny).Height;
    }
    protected void PaintRest(Graphics g, Color ink, TextFormatFlags side) { if (Rest != "") TextRenderer.DrawText(g, Rest, Tiny, Foot, ink, side | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix); }
    protected override void Dispose(bool disposing) { if (disposing) { clock?.Dispose(); Tiny?.Dispose(); } base.Dispose(disposing); }
}

class Popup : Quiet
{
    readonly string title, text; readonly Color color; readonly Button ok; Font big = null!, body = null!; Rectangle head, inner;
    public event Action? Done;
    public Popup(Screen s, string title, string text, string color, string button, DateTimeOffset? until) : base(s)
    {
        (this.title, this.text, this.color) = (title, text, Safe(color)); BackColor = Color.White; Text = "SignTower";
        _ = Handle; big = Face(34, FontStyle.Bold); body = Face(23);
        var w = Math.Min(Px(680), s.Bounds.Width - Px(40)); const TextFormatFlags f = TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter;
        var h1 = TextRenderer.MeasureText(title, big, new(w - Px(40), 9999), f).Height + Px(36);
        var h2 = TextRenderer.MeasureText(text, body, new(w - Px(80), 9999), f).Height;
        ok = Push(button, Ink, Color.White, 20); ok.Click += (_, _) => BeginInvoke(() => Done?.Invoke()); Controls.Add(ok); ok.Size = ok.PreferredSize;
        head = new(0, 0, w, h1); inner = new(Px(40), h1 + Px(28), w - Px(80), h2 + 4); ok.Location = new((w - ok.Width) / 2, inner.Bottom + Px(26));
        var line = Count(until, 15); if (line > 0) Foot = new(Px(20), ok.Bottom + Px(12), w - Px(40), line);
        var h = (line > 0 ? Foot : ok.Bounds).Bottom + Px(line > 0 ? 18 : 30); Bounds = new(s.Bounds.X + (s.Bounds.Width - w) / 2, s.Bounds.Y + (s.Bounds.Height - h) / 2, w, h); Round(Px(22));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        const TextFormatFlags f = TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter;
        using var b = new SolidBrush(color); e.Graphics.FillRectangle(b, head);
        TextRenderer.DrawText(e.Graphics, title, big, new Rectangle(head.X + Px(20), head.Y + Px(18), head.Width - Px(40), head.Height), Color.White, f);
        TextRenderer.DrawText(e.Graphics, text, body, inner, Ink, f); PaintRest(e.Graphics, Soft, TextFormatFlags.HorizontalCenter);
        using var pen = new Pen(color, Px(4)); using var edge = Shape(new(1, 1, Width - 3, Height - 3), Px(22)); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.DrawPath(pen, edge);
    }
    protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) e.Cancel = true; base.OnFormClosing(e); } // pas de fermeture par Alt+F4
}

/// <summary>Message global : carte dans un coin, bandeau en haut ou en bas, ou plein écran.</summary>
class Note : Quiet
{
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;
    readonly string title, text, style; readonly Color color; Rectangle top, inner; Font big = null!, body = null!;
    public event Action? Done;
    public Note(Screen s, string title, string text, string color, string style, DateTimeOffset? until) : base(s)
    {
        (this.title, this.text, this.style, this.color) = (title, text, style, Safe(color)); var full = style == "plein"; var card = style == "coin"; Text = "SignTower"; BackColor = card ? Color.White : this.color;
        _ = Handle; big = Face(full ? 76 : card ? 20 : 24, FontStyle.Bold); body = Face(full ? 38 : card ? 16 : 19);
        var ok = Push(Shut, card ? Ink : Color.White, card ? Color.White : Ink, full ? 24 : 14); ok.Click += (_, _) => BeginInvoke(() => Done?.Invoke()); Controls.Add(ok); ok.Size = ok.PreferredSize;
        var line = Count(until, full ? 24 : card ? 13 : 14);
        int Tall(string t, Font f, int w) => TextRenderer.MeasureText(t, f, new(w, 9999), Wrap).Height;
        if (card)
        {
            var a = s.WorkingArea; var w = Math.Min(Px(420), a.Width - Px(40)); var x = Px(22); var wide = w - 2 * x;
            top = new(x, Px(22), wide, Tall(title, big, wide)); inner = new(x, top.Bottom + Px(6), wide, Tall(text, body, wide) + 2); ok.Location = new(w - x - ok.Width, inner.Bottom + Px(14));
            Foot = new(x, ok.Top, ok.Left - x - Px(8), ok.Height);
            var h = ok.Bottom + Px(18); Bounds = new(a.Right - w - Px(20), a.Bottom - h - Px(20), w, h); Round(Px(18));
        }
        else if (full)
        {
            Bounds = s.Bounds; var x = Width / 12; var wide = Width - 2 * x; var h1 = Tall(title, big, wide); var h2 = Tall(text, body, wide) + 4; var y = Math.Max(Px(20), (Height - h1 - h2 - ok.Height - line - Px(100)) / 2);
            top = new(x, y, wide, h1); inner = new(x, top.Bottom + Px(30), wide, h2); ok.Location = new((Width - ok.Width) / 2, Math.Min(inner.Bottom + Px(50), Height - ok.Height - line - Px(40))); Foot = new(x, ok.Bottom + Px(20), wide, line);
        }
        else
        {
            var a = style == "haut" ? s.Bounds : s.WorkingArea; var x = Px(28); var wide = a.Width - 3 * x - ok.Width; // en bas, la barre des tâches reste accessible
            top = new(x, Px(12), wide, Tall(title, big, wide)); inner = new(x, top.Bottom + Px(2), wide, Tall(text, body, wide) + 2); Foot = new(x, inner.Bottom + Px(4), wide, line); var h = Foot.Bottom + Px(line > 0 ? 10 : 14);
            Bounds = new(a.X, style == "haut" ? a.Y : a.Bottom - h, a.Width, h); ok.Location = new(a.Width - x - ok.Width, (h - ok.Height) / 2);
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var card = style == "coin"; var f = style == "plein" ? Wrap | TextFormatFlags.HorizontalCenter : Wrap;
        if (card) { using var bar = new SolidBrush(color); e.Graphics.FillRectangle(bar, 0, 0, Width, Px(7)); }
        TextRenderer.DrawText(e.Graphics, title, big, top, card ? Ink : Color.White, f); TextRenderer.DrawText(e.Graphics, text, body, inner, card ? Soft : Color.White, f);
        PaintRest(e.Graphics, card ? Soft : Color.White, style == "plein" ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
    }
    protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) e.Cancel = true; base.OnFormClosing(e); }
}

class Reminder : Quiet
{
    readonly string text; readonly Color color; Font font = null!; bool lost;
    public event Action? Again;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public bool Lost { get => lost; set { if (lost == value) return; lost = value; Fit(); Invalidate(); } }
    string Line => "●  " + text + (lost ? ". Liaison avec le serveur perdue : suivez les consignes du personnel." : ".  Revoir le message");
    public Reminder(Screen s, string text, string color) : base(s)
    {
        (this.text, this.color) = (text, Safe(color)); BackColor = this.color; Cursor = Cursors.Hand; Text = "SignTower";
        _ = Handle; font = Face(18, FontStyle.Bold); Fit(); Click += (_, _) => BeginInvoke(() => Again?.Invoke());
    }
    void Fit()
    {
        var w = Math.Min(TextRenderer.MeasureText(Line, font).Width + Px(48), Where.Bounds.Width); var h = Px(40);
        Bounds = new(Where.Bounds.X + (Where.Bounds.Width - w) / 2, Where.Bounds.Y + Px(6), w, h); Round(Px(20));
    }
    protected override void OnPaint(PaintEventArgs e) => TextRenderer.DrawText(e.Graphics, Line, font, ClientRectangle, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
}

/// <summary>Petite carte en bas à droite. Sans réponse, elle disparaît au bout d'une minute.</summary>
class Invitation : Quiet
{
    readonly TrailerInfo t; readonly Font small, big, info; readonly System.Windows.Forms.Timer life = new() { Interval = 60_000 };
    public event Action? Watch;
    public Invitation(TrailerInfo t) : base(Screen.PrimaryScreen!)
    {
        this.t = t; BackColor = Color.White; Text = "SignTower"; _ = Handle; small = Face(13, FontStyle.Bold); big = Face(20, FontStyle.Bold); info = Face(15);
        var a = Where.WorkingArea; var w = Px(400); var yes = Push("Voir la bande-annonce", Violet, Color.White, 14); var no = Push("Plus tard", Color.White, Soft, 14);
        Controls.Add(yes); Controls.Add(no); yes.Size = yes.PreferredSize; no.Size = no.PreferredSize;
        var y = Px(20) + small.Height + Px(6) + TextRenderer.MeasureText(t.Title, big, new(w - Px(48), 999), TextFormatFlags.WordBreak).Height + (t.Info == "" ? 0 : Px(4) + TextRenderer.MeasureText(t.Info, info, new(w - Px(48), 999), TextFormatFlags.WordBreak).Height) + Px(16);
        yes.Location = new(Px(24), y); no.Location = new(yes.Right + Px(8), y); var h = yes.Bottom + Px(20);
        Bounds = new(a.Right - w - Px(20), a.Bottom - h - Px(20), w, h); Round(Px(18));
        yes.Click += (_, _) => { Close(); Watch?.Invoke(); }; no.Click += (_, _) => Close(); life.Tick += (_, _) => Close(); life.Start();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var x = Px(24); var w = Width - Px(48); var y = Px(20); using var bar = new SolidBrush(Violet); e.Graphics.FillRectangle(bar, 0, 0, Width, Px(5));
        TextRenderer.DrawText(e.Graphics, "À L'AFFICHE", small, new Point(x, y), Violet); y += small.Height + Px(6);
        var h = TextRenderer.MeasureText(t.Title, big, new(w, 999), TextFormatFlags.WordBreak).Height; TextRenderer.DrawText(e.Graphics, t.Title, big, new Rectangle(x, y, w, h), Ink, TextFormatFlags.WordBreak);
        if (t.Info != "") TextRenderer.DrawText(e.Graphics, t.Info, info, new Rectangle(x, y + h + Px(4), w, Px(80)), Soft, TextFormatFlags.WordBreak);
    }
    protected override void OnFormClosed(FormClosedEventArgs e) { life.Dispose(); base.OnFormClosed(e); }
}

/// <summary>Plein écran sur un PC libre, ou simple fenêtre pour qui l'a demandé.</summary>
class TrailerScreen : Form
{
    readonly TrailerInfo[] list; readonly bool full; readonly int first; readonly Panel picture = new() { Dock = DockStyle.Fill, BackColor = Color.Black }; readonly System.Windows.Forms.Timer guard = new() { Interval = 5000 }; readonly List<Form> covers = [];
    Video? video; int next, failures; bool played; int mode; long lastPosition = -1;
    uint input = Native.LastInput(); readonly DateTime opened = DateTime.UtcNow;
    /// <summary>L'ouverture de la fenêtre peut compter elle-même comme un mouvement : la première seconde et demie ne compte pas.</summary>
    public bool Moved() { var now = Native.LastInput(); if (DateTime.UtcNow - opened < TimeSpan.FromSeconds(1.5)) input = now; return now != input; }
    public event Action<string>? Playing, Problem;
    public TrailerScreen(bool full, TrailerInfo[] list, bool sound)
    {
        (this.full, this.list) = (full, list); mode = first = sound ? 0 : 1; BackColor = Color.Black; Text = full ? "SignTower" : list[0].Title; ShowInTaskbar = !full; Controls.Add(picture);
        if (full) { FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Bounds = Screen.PrimaryScreen!.Bounds; TopMost = true; Cursor = picture.Cursor = Native.NoCursor; }
        else { StartPosition = FormStartPosition.CenterScreen; ClientSize = new(960 * DeviceDpi / 96, 540 * DeviceDpi / 96); Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); }
        guard.Tick += (_, _) => Check();
    }
    protected override bool ShowWithoutActivation => full; // devant l'écran de connexion, le clavier reste à Windows
    protected override CreateParams CreateParams { get { var p = base.CreateParams; if (full) p.ExStyle |= 0x08000000 | 0x80 | 8; return p; } }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (full)
        {
            Native.SetThreadExecutionState(0x80000003); // l'écran ne s'éteint pas pendant la lecture
            foreach (var s in Screen.AllScreens.Where(s => !s.Primary)) { var c = new Cover(s); covers.Add(c); c.Show(this); }
        }
        guard.Start(); Next();
    }
    void Next()
    {
        video?.Dispose(); video = null; if (IsDisposed || Disposing) return;
        if (!full && played) { Close(); return; }
        if (failures >= list.Length) { Problem?.Invoke("cette vidéo n'est pas lue par Windows sur ce PC."); Close(); return; }
        var t = list[next++ % list.Length]; lastPosition = -1; played = false;
        try { video = new Video(t.File, picture.Handle, mode); }
        catch (Exception e) when (e is COMException or DllNotFoundException or EntryPointNotFoundException or InvalidCastException) { Fail(); return; }
        video.Started += () => { if (played) return; played = true; failures = 0; Playing?.Invoke(t.Id); };
        video.Ended += () => BeginInvoke(Next); video.Failed += Fail;
    }
    /// <summary>Un PC sans haut-parleur refuse la piste audio : la même vidéo est alors réessayée en silence.</summary>
    void Fail() { if (mode < 3) { mode++; next--; } else { mode = first; failures++; } BeginInvoke(Next); }
    /// <summary>Une vidéo figée ne reste pas à l'écran.</summary>
    void Check()
    {
        if (full) Native.KeepOnTop(this);
        if (video is null) return; var now = video.Position;
        if (now == lastPosition) { if (!played) Fail(); else BeginInvoke(Next); } lastPosition = now;
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        guard.Dispose(); video?.Dispose(); video = null; foreach (var c in covers) c.Close(); if (full) Native.SetThreadExecutionState(0x80000000); base.OnFormClosed(e);
    }
    class Cover : Quiet { public Cover(Screen s) : base(s) { BackColor = Color.Black; Bounds = s.Bounds; Cursor = Native.NoCursor; } }
}

/// <summary>Lecteur vidéo de Windows (Media Foundation) : rien d'autre à installer.</summary>
sealed class Video : IDisposable
{
    IPlayer? player; readonly Callback callback; bool gone;
    public event Action? Started, Ended, Failed;
    /// <param name="mode">0 : avec le son. 1 : sans piste audio. 2 et 3 : seulement la première, ou la deuxième piste.</param>
    public Video(string file, nint window, int mode)
    {
        callback = new(this);
        MFPCreateMediaPlayer(null, false, 0, callback, window, out player);
        Check(player!.CreateMediaItemFromURL(file, true, 0, out var item));
        try
        {
            // Sans son, la piste audio est retirée : beaucoup de PC n'ont pas de haut-parleur, et Windows refuserait la vidéo entière.
            if (mode > 0 && item.GetNumberOfStreams(out var n) == 0)
                for (var i = 0; i < n; i++)
                {
                    if (mode > 1) { item.SetStreamSelection(i, i == mode - 2); continue; }
                    var key = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"); var v = new PropVariant();
                    if (item.GetStreamAttribute(i, ref key, ref v) != 0 || v.Type != 72) continue;
                    var type = Marshal.PtrToStructure<Guid>((nint)v.Value); PropVariantClear(ref v);
                    if (type == new Guid("73647561-0000-0010-8000-00aa00389b71")) item.SetStreamSelection(i, false);
                }
            if (item.HasVideo(out _, out var seen) == 0 && seen == 0) throw new COMException("Pas de vidéo dans cette piste.");
            Check(player.SetMediaItem(item)); Check(player.Play());
        }
        finally { Marshal.ReleaseComObject(item); }
        static void Check(int code) { if (code < 0) Marshal.ThrowExceptionForHR(code); }
    }
    public long Position
    {
        get { var none = Guid.Empty; var v = new PropVariant(); return player?.GetPosition(ref none, ref v) == 0 ? v.Value : -1; }
    }
    void On(int kind, int result)
    {
        if (gone) return;
        if (result < 0 || kind == 10) Failed?.Invoke();
        else if (kind == 0) Started?.Invoke();
        else if (kind == 11) Ended?.Invoke();
    }
    public void Dispose()
    {
        if (gone) return; gone = true; var p = player; player = null; if (p is null) return;
        p.Shutdown(); Marshal.FinalReleaseComObject(p);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    class Callback(Video video) : ICallback { public void OnMediaPlayerEvent(nint e) => video.On(Marshal.ReadInt32(e), Marshal.ReadInt32(e, 4)); }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Type; ushort a, b, c; public long Value; long d; }
    [DllImport("mfplay.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void MFPCreateMediaPlayer(string? url, [MarshalAs(UnmanagedType.Bool)] bool start, int options, ICallback callback, nint window, out IPlayer player);
    [ComImport, Guid("766c8ffb-5fdb-4fea-a28d-b912996f51bd"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICallback { [PreserveSig] void OnMediaPlayerEvent(nint header); }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
    [ComImport, Guid("90eb3e6b-ecbf-45cc-b1da-c6fe3ea70d57"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IItem
    {
        [PreserveSig] int GetMediaPlayer(nint p); [PreserveSig] int GetURL(nint p); [PreserveSig] int GetObject(nint p); [PreserveSig] int GetUserData(nint p); [PreserveSig] int SetUserData(nint p);
        [PreserveSig] int GetStartStopPosition(nint a, nint b, nint c, nint d); [PreserveSig] int SetStartStopPosition(nint a, nint b, nint c, nint d);
        [PreserveSig] int HasVideo(out int has, out int selected); [PreserveSig] int HasAudio(nint a, nint b); [PreserveSig] int IsProtected(nint a); [PreserveSig] int GetDuration(nint a, nint b);
        [PreserveSig] int GetNumberOfStreams(out int n); [PreserveSig] int GetStreamSelection(int i, out int on); [PreserveSig] int SetStreamSelection(int i, [MarshalAs(UnmanagedType.Bool)] bool on);
        [PreserveSig] int GetStreamAttribute(int i, ref Guid key, ref PropVariant v);
    }
    // L'ordre des méthodes est celui de mfplay.h : ne pas y toucher.
    [ComImport, Guid("a714590a-58af-430a-85bf-44f5ec838d85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPlayer
    {
        [PreserveSig] int Play(); [PreserveSig] int Pause(); [PreserveSig] int Stop(); [PreserveSig] int FrameStep();
        [PreserveSig] int SetPosition(ref Guid type, ref PropVariant value); [PreserveSig] int GetPosition(ref Guid type, ref PropVariant value); [PreserveSig] int GetDuration(ref Guid type, ref PropVariant value);
        [PreserveSig] int SetRate(float rate); [PreserveSig] int GetRate(out float rate); [PreserveSig] int GetSupportedRates(int forward, out float slow, out float fast); [PreserveSig] int GetState(out int state);
        [PreserveSig] int CreateMediaItemFromURL([MarshalAs(UnmanagedType.LPWStr)] string url, [MarshalAs(UnmanagedType.Bool)] bool sync, nint data, out IItem item); [PreserveSig] int CreateMediaItemFromObject(nint o, int sync, nint data, nint item);
        [PreserveSig] int SetMediaItem(IItem item); [PreserveSig] int ClearMediaItem(); [PreserveSig] int GetMediaItem(nint item);
        [PreserveSig] int GetVolume(out float v); [PreserveSig] int SetVolume(float v); [PreserveSig] int GetBalance(out float v); [PreserveSig] int SetBalance(float v);
        [PreserveSig] int GetMute(out int v); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool v);
        [PreserveSig] int GetNativeVideoSize(nint a, nint b); [PreserveSig] int GetIdealVideoSize(nint a, nint b); [PreserveSig] int SetVideoSourceRect(nint r); [PreserveSig] int GetVideoSourceRect(nint r);
        [PreserveSig] int SetAspectRatioMode(int m); [PreserveSig] int GetAspectRatioMode(out int m); [PreserveSig] int GetVideoWindow(out nint h); [PreserveSig] int UpdateVideo();
        [PreserveSig] int SetBorderColor(int c); [PreserveSig] int GetBorderColor(out int c); [PreserveSig] int InsertEffect(nint e, int optional); [PreserveSig] int RemoveEffect(nint e); [PreserveSig] int RemoveAllEffects();
        [PreserveSig] int Shutdown();
    }
}

static class Native
{
    static readonly Lazy<Cursor> none = new(() => { using var b = new Bitmap(16, 16); return new Cursor(b.GetHicon()); });
    public static Cursor NoCursor => none.Value;
    public static void KeepOnTop(Form f) { if (f.IsHandleCreated && !f.IsDisposed) SetWindowPos(f.Handle, -1, 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002); }
    public static uint LastInput() { var i = new LASTINPUTINFO { cbSize = 8 }; return GetLastInputInfo(ref i) ? i.dwTime : 0; }
    public static TimeSpan IdleTime() => TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - LastInput()));
    /// <summary>Faux pendant une présentation, un jeu ou une vidéo en plein écran.</summary>
    public static bool MayNotify() => SHQueryUserNotificationState(out var s) != 0 || s is 5 or 6;
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize, dwTime; }
    /// <summary>Vrai si le bureau de ce programme est celui que l'écran montre en ce moment.</summary>
    public static bool InFront()
    {
        var input = OpenInputDesktop(0, false, 1); if (input == 0) return false; // refusé à une session ordinaire quand le PC est verrouillé
        try { return NameOf(input) is { } name && name == NameOf(GetThreadDesktop(GetCurrentThreadId())); } finally { CloseDesktop(input); }
    }
    static string? NameOf(nint desktop) { var name = new System.Text.StringBuilder(256); return GetUserObjectInformation(desktop, 2, name, 512, out _) ? name.ToString().ToLowerInvariant() : null; }
    [DllImport("user32.dll", SetLastError = true)] static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(nint d);
    [DllImport("user32.dll")] static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(nint h, int what, System.Text.StringBuilder text, int bytes, out int needed);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int hh, uint flags);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
}
