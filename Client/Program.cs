using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SignTower.Client;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--service")) { System.ServiceProcess.ServiceBase.Run(new Maintenance()); return; }
        // Une seule copie à la fois. L'attente laisse l'ancienne se fermer lors d'un redémarrage automatique.
        using var single = new Mutex(false, "SignTower.Client");
        try { if (!single.WaitOne(TimeSpan.FromSeconds(8))) return; }
        catch (AbandonedMutexException) { /* l'ancienne copie s'est arrêtée brutalement : la place est libre */ }
        ApplicationConfiguration.Initialize();
        if (args.Contains("--reinitialiser")) Session.Forget();
        Application.Run(new PlayerForm());
    }
}

/// <summary>Adresse du serveur et clé d'accès, chiffrées par Windows pour l'utilisateur courant.</summary>
record Session(string Server, string Token)
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SignTower");
    static readonly string FilePath = Path.Combine(Folder, "session.bin");

    public static Session? Load()
    {
        try { return JsonSerializer.Deserialize<Session>(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }
    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(FilePath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(this), null, DataProtectionScope.CurrentUser));
    }
    public static void Forget() { if (File.Exists(FilePath)) File.Delete(FilePath); }
}

/// <summary>Écran d'accueil en plein écran : première connexion, puis attente du serveur.</summary>
class Splash : Panel
{
    static readonly Color Night = ColorTranslator.FromHtml("#08343e"), Ink = ColorTranslator.FromHtml("#12262f"), Accent = ColorTranslator.FromHtml("#0b6b75"), Soft = ColorTranslator.FromHtml("#5b6678");
    readonly PictureBox logo = new() { Image = Image.FromStream(typeof(Splash).Assembly.GetManifestResourceStream("logo")!), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(380, 289), Anchor = AnchorStyles.None, Margin = new Padding(0, 0, 0, 10) };
    readonly Label title = Words("", 20, Ink, FontStyle.Bold), detail = Words("", 12, Soft), error = Words("", 11, ColorTranslator.FromHtml("#b91c1c"));
    readonly TableLayoutPanel page = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.None, BackColor = Color.White, Padding = new Padding(48, 28, 48, 36) };
    readonly TableLayoutPanel form = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.None, Margin = new Padding(0, 18, 0, 0) };
    readonly ProgressBar wait = new() { Style = ProgressBarStyle.Marquee, Width = 260, Height = 6, Anchor = AnchorStyles.None, Margin = new Padding(0, 28, 0, 0), MarqueeAnimationSpeed = 30 };
    readonly TextBox server = Field(false), login = Field(false), password = Field(true);
    readonly Button connect = Push("Connecter cet écran", true), quit = Push("Quitter", false), change = Push("Changer de serveur", false);
    // Ajout depuis le serveur : l'adresse et le PIN à recopier.
    readonly Label address = Words("", 34, Ink, FontStyle.Bold), others = Words("", 11, Soft), pin = Words("", 44, Accent, FontStyle.Bold);
    readonly TableLayoutPanel call = new() { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.None, Margin = new Padding(0, 14, 0, 0) };
    readonly Button byHand = Push("Saisir un identifiant à la place", false), byPin = Push("Code PIN", false), quit2 = Push("Quitter", false);
    readonly System.Windows.Forms.Timer look = new() { Interval = 5000 };
    Ajout? ajout; string reason = "";
    public event Action<Session>? Connected;
    public event Action? Quit, Change;

    public Splash()
    {
        Dock = DockStyle.Fill; BackColor = Night;
        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 1, BackColor = Night };
        center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); center.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var (t, c) in new (string, Control)[] { ("Adresse du serveur (exemple : 192.168.1.10)", server), ("Identifiant de l'écran", login), ("Mot de passe", password) })
        {
            var l = Words(t, 11, Ink); l.Anchor = AnchorStyles.Left; l.Margin = new Padding(0, 10, 0, 4);
            form.Controls.Add(l); form.Controls.Add(c);
        }
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 20, 0, 0) };
        buttons.Controls.AddRange([connect, byPin, quit]);
        foreach (var (t, c) in new (string, Control)[] { ("Adresse de cet écran", address), ("", others), ("Code PIN", pin) }) { if (t != "") { var l = Words(t, 12, Soft); l.Margin = new Padding(0, 8, 0, 0); call.Controls.Add(l); } call.Controls.Add(c); }
        var choices = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.None, Margin = new Padding(0, 18, 0, 0) }; choices.Controls.AddRange([byHand, quit2]); call.Controls.Add(choices);
        form.Controls.Add(error); form.Controls.Add(buttons);
        detail.TextAlign = ContentAlignment.MiddleCenter; detail.MaximumSize = new Size(520, 0);
        change.Margin = new Padding(0, 34, 0, 0); change.Anchor = AnchorStyles.None;
        foreach (Control c in new Control[] { logo, title, detail, wait, call, form, change }) page.Controls.Add(c);
        center.Controls.Add(page); Controls.Add(center);
        error.MaximumSize = new Size(420, 0);
        page.SizeChanged += (_, _) => Round();
        connect.Click += async (_, _) => await Connect();
        quit.Click += (_, _) => Quit?.Invoke();
        change.Click += (_, _) => Change?.Invoke();
        quit2.Click += (_, _) => Quit?.Invoke(); byPin.Click += (_, _) => Show(true);
        byHand.Click += (_, _) => { Show(false); (server.Text == "" ? server : login).Focus(); };
        look.Tick += (_, _) => Fill(); // câble rebranché, nouvelle adresse
        foreach (var f in new[] { server, login, password })
            f.KeyDown += async (_, e) => { if (e.KeyCode != Keys.Enter) return; e.SuppressKeyPress = true; await Connect(); };
    }

    /// <summary>Carte aux coins arrondis, comme les autres outils de la famille.</summary>
    void Round()
    {
        const int r = 36;
        using var p = new GraphicsPath();
        p.AddArc(0, 0, r, r, 180, 90); p.AddArc(page.Width - r, 0, r, r, 270, 90); p.AddArc(page.Width - r, page.Height - r, r, r, 0, 90); p.AddArc(0, page.Height - r, r, r, 90, 90); p.CloseFigure();
        page.Region?.Dispose(); page.Region = new Region(p);
    }

    static Label Words(string t, float size, Color c, FontStyle s = FontStyle.Regular) => new() { Text = t, AutoSize = true, ForeColor = c, Font = new Font("Segoe UI", size, s), Anchor = AnchorStyles.None, Margin = new Padding(0, 0, 0, 10) };
    static TextBox Field(bool secret) => new() { Width = 420, Font = new Font("Segoe UI", 14), UseSystemPasswordChar = secret, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0) };
    static Button Push(string t, bool main)
    {
        var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 12, main ? FontStyle.Bold : FontStyle.Regular), Padding = new Padding(14, 6, 14, 6), Margin = new Padding(0, 0, 12, 0), BackColor = main ? Accent : Color.White, ForeColor = main ? Color.White : Ink, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = main ? Accent : ColorTranslator.FromHtml("#c5ccd9");
        return b;
    }

    /// <summary>Cet écran n'est relié à rien : il montre son adresse et son PIN, et attend l'appel du serveur.</summary>
    public void Ask(string why, string? known)
    {
        reason = why; error.Text = ""; if (known is not null) server.Text = known;
        password.Clear(); Close(); Session? made = null;
        ajout = new Ajout(typeof(Splash).Assembly.GetName().Version!.ToString(3), (root, token) =>
        {
            try { made = new Session(root, token); made.Save(); return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return false; }
        });
        ajout.Changed += () => Later(Fill);
        ajout.Linked += () => Later(() => { if (made is null) return; Close(); Connected?.Invoke(made); });
        Show(true);
    }
    void Later(Action a) { if (IsHandleCreated && !IsDisposed) try { BeginInvoke(a); } catch (InvalidOperationException) { /* fenêtre en cours de fermeture */ } }
    void Close() { look.Stop(); ajout?.Dispose(); ajout = null; }
    void Show(bool withPin)
    {
        title.Text = withPin ? "Ajouter cet écran" : "Connecter cet écran";
        detail.Text = reason + (reason == "" ? "" : "\n\n") + (withPin ? "Dans SignTower, ouvrez l'onglet Écrans, « Ajouter un écran », et recopiez cette adresse et ce code." : "Entrez l'identifiant créé dans SignTower, onglet Écrans.");
        logo.Size = LogicalToDeviceUnits(new Size(250, 190)); // tout doit tenir sur un petit écran
        Fill(); look.Start(); Mode(!withPin); call.Visible = withPin; wait.Visible = false;
    }
    void Fill()
    {
        if (ajout is null) return; var all = Ajout.Addresses();
        address.Text = all.Length == 0 ? "Pas de réseau" : all[0]; others.Text = all.Length > 1 ? "ou " + string.Join(", ", all.Skip(1).Take(3)) : ""; others.Visible = all.Length > 1;
        pin.Text = ajout.Pin[..3] + " " + ajout.Pin[3..];
    }
    protected override void Dispose(bool disposing) { if (disposing) { Close(); look.Dispose(); } base.Dispose(disposing); }
    public void Wait(string t, string d, bool canChange) { logo.Size = LogicalToDeviceUnits(new Size(380, 289)); title.Text = t; detail.Text = d; Mode(false); change.Visible = canChange; }
    void Mode(bool ask) { call.Visible = false; form.Visible = ask; wait.Visible = !ask; change.Visible = false; Visible = true; BringToFront(); }

    async Task Connect()
    {
        if (!connect.Enabled) return;
        error.Text = "";
        if (Address(server.Text) is not { } root) { error.Text = "Cette adresse n'est pas valable. Elle est indiquée dans la fenêtre d'état du serveur."; return; }
        connect.Enabled = false; connect.Text = "Connexion…";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            using var r = await http.PostAsJsonAsync(root + "/api/screen/login", new { login = login.Text, password = password.Text });
            if (r.StatusCode == HttpStatusCode.Unauthorized) error.Text = "Identifiant ou mot de passe incorrect.";
            else if (r.StatusCode == HttpStatusCode.TooManyRequests) error.Text = "Trop d'essais. Attendez une minute.";
            else
            {
                r.EnsureSuccessStatusCode();
                var s = new Session(root, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!);
                s.Save(); Close();
                Connected?.Invoke(s);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { error.Text = "Le serveur ne répond pas à cette adresse. Vérifiez l'adresse et le réseau."; }
        catch (Exception e) when (e is JsonException or KeyNotFoundException) { error.Text = "Cette adresse n'est pas celle d'un serveur SignTower."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { error.Text = "La connexion n'a pas pu être enregistrée sur ce PC : " + e.Message; }
        finally { if (!IsDisposed) { connect.Enabled = true; connect.Text = "Connecter cet écran"; } }
    }

    /// <summary>« 192.168.1.10 » suffit : http et le port habituel sont ajoutés.</summary>
    static string? Address(string typed)
    {
        var t = typed.Trim();
        if (t == "") return null;
        var full = t.Contains("://");
        if (!Uri.TryCreate(full ? t : "http://" + t, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host == "") return null;
        return !full && u.IsDefaultPort && !t.Contains(":80") ? $"http://{u.Host}:8085" : u.GetLeftPart(UriPartial.Authority);
    }
}

class PlayerForm : Form
{
    const string Policy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' https://" + Offline.Host + "; media-src 'self' https://" + Offline.Host + "; frame-ancestors 'self'";
    static readonly string Version = typeof(PlayerForm).Assembly.GetName().Version!.ToString(3);
    Session? session;
    readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = ColorTranslator.FromHtml("#08343e") };
    readonly Splash splash = new();
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(20) };
    readonly System.Windows.Forms.Timer tick = new() { Interval = 10_000 };
    readonly System.Windows.Forms.Timer reload = new() { Interval = 5_000 };
    DateTime nextCapture = DateTime.MaxValue;
    int interval = 5;
    bool busy, ready, introduced; DateTime asked;
    Offline? offline;

    public PlayerForm()
    {
        http.DefaultRequestHeaders.Add("X-SignTower-Version", Version);
        Text = "SignTower";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        BackColor = ColorTranslator.FromHtml("#08343e");
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen!.Bounds;
        Controls.Add(web); Controls.Add(splash);
        splash.Connected += s => { session = s; Open(); };
        splash.Quit += Close;
        splash.Change += () => { reload.Stop(); tick.Stop(); var old = session?.Server; session = null; Ask("", old); };
        tick.Tick += async (_, _) => await Tick();
        reload.Tick += (_, _) => { reload.Stop(); Navigate(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += Resized; // téléviseur rallumé ou définition changée
    }
    void Resized(object? s, EventArgs e) { if (!IsDisposed) BeginInvoke(() => Bounds = Screen.PrimaryScreen!.Bounds); }

    void Ask(string why, string? server) { TopMost = false; splash.Ask(why, server); Activate(); }

    /// <summary>Ouvre l'affichage avec la session enregistrée. L'accueil reste visible jusqu'à la première page reçue.</summary>
    void Open()
    {
        TopMost = true; nextCapture = DateTime.MaxValue;
        splash.Wait("Connexion au serveur…", session!.Server, false);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        if (!ready) return;
        var server = new Uri(session.Server);
        var cookies = web.CoreWebView2.CookieManager;
        var cookie = cookies.CreateCookie("dv_screen", session.Token, server.Host, "/");
        cookie.IsHttpOnly = true;
        cookie.SameSite = CoreWebView2CookieSameSiteKind.Strict;
        cookie.IsSecure = server.Scheme == "https";
        cookies.AddOrUpdateCookie(cookie);
        offline?.Dispose();
        offline = new Offline(Offline.Folder(Session.Folder), session.Server, session.Token);
        web.CoreWebView2.SetVirtualHostNameToFolderMapping(Offline.Host, offline.Medias, CoreWebView2HostResourceAccessKind.DenyCors);
        web.CoreWebView2.AddWebResourceRequestedFilter(session.Server + "/*", CoreWebView2WebResourceContext.All);
        Navigate();
        tick.Start();
        _ = Tick();
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        KeepAwake(true);
        Native.RegisterHotKey(Handle, 1, Native.ModControl | Native.ModShift, (uint)Keys.Q);
        session = Session.Load();
        if (session is null) Ask("", null); else Open();
        CoreWebView2Environment env;
        try
        {
            env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Session.Folder, "WebView2"),
                new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
            await web.EnsureCoreWebView2Async(env);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            TopMost = false;
            MessageBox.Show(this, "Le composant Microsoft Edge WebView2 manque sur ce PC. Relancez l'installateur de SignTower avec une connexion internet, ou installez « WebView2 Runtime » depuis le site de Microsoft.", "SignTower");
            Close();
            return;
        }
        catch (Exception x)
        {
            TopMost = false;
            MessageBox.Show(this, "L'affichage n'a pas pu démarrer : " + x.Message, "SignTower");
            Close();
            return;
        }
        var core = web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.NavigationCompleted += (_, a) =>
        {
            if (session is null || web.Source.Scheme == "about") return;
            if (a.IsSuccess) { splash.Visible = false; if (nextCapture == DateTime.MaxValue) nextCapture = DateTime.UtcNow.AddSeconds(10); }
            else
            {
                splash.Wait("Le serveur ne répond pas", $"SignTower réessaie tout seul toutes les 5 secondes.\n{session.Server}", true);
                reload.Start();
            }
        };
        core.ProcessFailed += (_, _) => { if (session is not null) reload.Start(); };
        core.WebResourceRequested += async (_, a) =>
        {
            // La page passe par la copie locale : elle s'affiche donc aussi quand le serveur est absent.
            var u = new Uri(a.Request.Uri);
            if (offline is not { } copy || session is not { } s || u.GetLeftPart(UriPartial.Authority) != s.Server || !Offline.Handles(u.AbsolutePath)) return;
            using var _d = a.GetDeferral();
            if (await copy.Get(u.AbsolutePath) is { } r && !IsDisposed)
                a.Response = env.CreateWebResourceResponse(new MemoryStream(r.Body), 200, "OK",
                    $"Content-Type: {r.Type}\nCache-Control: no-store\nContent-Security-Policy: {Policy}" + (r.Offline ? "\nX-Copie-Locale: 1" : ""));
        };
        ready = true;
        if (session is not null) Open();
    }

    void Navigate()
    {
        if (session is null) return;
        try { web.CoreWebView2.Navigate(session.Server + "/player.html"); }
        catch (Exception x) when (x is InvalidOperationException or COMException)
        {
            // Le moteur d'affichage s'est arrêté : seul un redémarrage complet le relance.
            System.Diagnostics.Process.Start(Environment.ProcessPath!);
            Close();
        }
    }

    async Task Tick()
    {
        if (busy || session is not { } s) return;
        busy = true;
        try
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, s.Server + "/api/screen/config");
            var state = Handover.State(); if (state != "") ask.Headers.Add("X-SignTower-Update", Uri.EscapeDataString(state));
            using var r = await http.SendAsync(ask);
            if (s != session) return; // la connexion a changé entre-temps
            if (r.StatusCode == HttpStatusCode.Unauthorized)
            {
                tick.Stop(); reload.Stop(); Session.Forget(); session = null;
                web.CoreWebView2.Navigate("about:blank");
                Ask("Cet écran n'est plus reconnu par le serveur : il a été supprimé, ou un autre PC a pris sa place.", s.Server);
                return;
            }
            r.EnsureSuccessStatusCode();
            _ = offline?.Sync();
            var c = await r.Content.ReadFromJsonAsync<JsonElement>();
            if (!introduced) { Handover.Ask("connexion", s.Server); introduced = true; }
            if (c.TryGetProperty("update", out var u) && u.ValueKind == JsonValueKind.True && !state.StartsWith("en cours") && DateTime.UtcNow - asked > TimeSpan.FromMinutes(1)) { asked = DateTime.UtcNow; Handover.Ask("mise-a-jour", s.Server); }
            var minutes = c.GetProperty("intervalMinutes").GetInt32();
            if (minutes != interval)
            {
                interval = minutes;
                var sooner = DateTime.UtcNow.AddMinutes(interval);
                if (nextCapture != DateTime.MaxValue && sooner < nextCapture) nextCapture = sooner;
            }
            if (c.GetProperty("captureNow").GetBoolean() || DateTime.UtcNow >= nextCapture)
            {
                await SendCapture(s);
                nextCapture = DateTime.UtcNow.AddMinutes(interval);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or COMException or InvalidOperationException or ArgumentException)
        {
            // Réseau coupé ou affichage pas encore prêt : nouvel essai au prochain passage.
        }
        finally { busy = false; }
    }

    async Task SendCapture(Session s)
    {
        using var raw = new MemoryStream();
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, raw);
        raw.Position = 0;
        using var full = Image.FromStream(raw);
        var scale = Math.Min(1.0, 1280.0 / Math.Max(full.Width, full.Height));
        using var small = new Bitmap(Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)));
        using (var g = Graphics.FromImage(small)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(full, 0, 0, small.Width, small.Height); }
        using var jpg = new MemoryStream();
        small.Save(jpg, ImageFormat.Jpeg);
        using var body = new ByteArrayContent(jpg.ToArray());
        body.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        using var r = await http.PostAsync(s.Server + "/api/screen/capture", body);
        r.EnsureSuccessStatusCode();
    }

    /// <summary>Garde le PC et l'affichage actifs, et suspend l'économiseur d'écran, tant que le programme tourne.</summary>
    static void KeepAwake(bool on)
    {
        Native.SetThreadExecutionState(on ? Native.EsContinuous | Native.EsSystem | Native.EsDisplay : Native.EsContinuous);
        if (on)
        {
            Native.SystemParametersInfo(Native.SpiGetScreenSaveActive, 0, ref saverWasOn, 0);
            Native.SystemParametersInfo(Native.SpiSetScreenSaveActive, 0, 0, 0); // non enregistré dans le profil
        }
        else if (saverWasOn != 0) Native.SystemParametersInfo(Native.SpiSetScreenSaveActive, 1, 0, 0);
    }
    static int saverWasOn;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WmHotKey) { Close(); return; }
        base.WndProc(ref m);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        tick.Stop(); reload.Stop();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= Resized;
        Native.UnregisterHotKey(Handle, 1);
        KeepAwake(false);
        http.Dispose(); offline?.Dispose();
        base.OnFormClosed(e);
    }
}

static class Native
{
    public const uint EsContinuous = 0x80000000, EsSystem = 1, EsDisplay = 2, ModControl = 2, ModShift = 4;
    public const uint SpiGetScreenSaveActive = 0x10, SpiSetScreenSaveActive = 0x11;
    public const int WmHotKey = 0x312;
    [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint flags);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SystemParametersInfo(uint action, uint p, ref int value, uint ini);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] public static extern bool SystemParametersInfo(uint action, uint p, nint value, uint ini);
}
