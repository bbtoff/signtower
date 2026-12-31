package io.github.bbtoff.signtower;

import android.annotation.SuppressLint;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.pm.PackageInfo;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.text.InputType;
import android.util.Log;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.PixelCopy;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.webkit.ConsoleMessage;
import android.webkit.CookieManager;
import android.webkit.RenderProcessGoneDetail;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.TextView;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.SecureRandom;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import org.json.JSONException;
import org.json.JSONObject;

/** Affichage plein écran, avec le même déroulement que le client Windows : connexion, attente du serveur, diffusion. */
public final class MainActivity extends Activity {
    private static final int INK = 0xff12262f, SOFT = 0xff5b6678, ACCENT = 0xff0b6b75, WRONG = 0xffb91c1c, NIGHT = 0xff08343e;
    /** Moteur web de la TV : avant la version 88, la page ne s'affiche pas. Avant la 105, l'heure, la météo et les textes sont trop petits. */
    private static final int OLDEST = 88, GOOD = 105;
    static volatile boolean visible;

    private final Handler ui = new Handler(Looper.getMainLooper());
    private final ExecutorService net = Executors.newSingleThreadExecutor(), files = Executors.newSingleThreadExecutor();
    private Screen screen;
    private Remote remote; // null tant que l'écran n'est pas connecté
    private Local local;
    private WebView web;
    private FrameLayout stage;
    private ScrollView splash;
    private LinearLayout form, code;
    private TextView title, detail, error, address, pin;
    private Pairing pairing;
    private ProgressBar wait;
    private EditText server, login, password;
    private Button connect, change, renew, anyway, other;
    private AlertDialog menu;
    private String secret, version;
    private long nextCapture = Long.MAX_VALUE, shownAt;
    private int minutes = 5;

    // ---------- Vie de l'application ----------
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state); Guard.restartOnError();
        screen = new Screen(this);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON); // pas de veille ni d'économiseur tant que l'affichage est visible
        byte[] b = new byte[16]; new SecureRandom().nextBytes(b);
        StringBuilder s = new StringBuilder(); for (byte x : b) s.append(Character.forDigit(x >> 4 & 15, 16)).append(Character.forDigit(x & 15, 16)); secret = s.toString();
        try { version = getPackageManager().getPackageInfo(getPackageName(), 0).versionName; } catch (Exception e) { version = "0"; }
        FrameLayout root = new FrameLayout(this); root.setBackgroundColor(NIGHT);
        stage = new FrameLayout(this); root.addView(stage, new FrameLayout.LayoutParams(-1, -1));
        stage.addOnLayoutChangeListener((v, l, t, r, bo, ol, ot, or, ob) -> { if (r - l != or - ol || bo - t != ob - ot) ui.post(this::turn); });
        root.addView(splash = welcome(), new FrameLayout.LayoutParams(-1, -1));
        setContentView(root);
        if (screen.connected()) open(); else pair("");
    }
    @Override protected void onStart() {
        super.onStart(); visible = true; screen.shown(true);
        if (web != null) web.onResume();
        if (local != null) local.asked = System.nanoTime();
        ui.removeCallbacks(tick); ui.post(tick);
        if (started && remote == null && screen.connected() && !asking()) open(); // retour du Play Store
        if (code.getVisibility() == View.VISIBLE) expect();
        started = true;
    }
    private boolean started;
    @Override protected void onStop() {
        super.onStop(); visible = false; screen.shown(false); ui.removeCallbacks(tick); unexpect(); // un PIN que personne ne voit ne sert plus
        if (web != null) web.onPause(); // la vidéo et le son s'arrêtent quand quelqu'un prend la TV
    }
    @Override protected void onDestroy() {
        unexpect(); shut(); ui.removeCallbacksAndMessages(null); net.shutdownNow(); files.shutdownNow(); super.onDestroy();
    }
    @Override public void onWindowFocusChanged(boolean on) { super.onWindowFocusChanged(on); if (on) bars(); }
    @SuppressWarnings("deprecation") private void bars() {
        getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY | View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
            | View.SYSTEM_UI_FLAG_LAYOUT_STABLE | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION);
    }

    // ---------- Accueil : première connexion, puis attente du serveur ----------
    private int dp(float v) { return Math.round(v * getResources().getDisplayMetrics().density); }
    private TextView words(int size, int color, boolean bold) {
        TextView t = new TextView(this); t.setTextSize(size); t.setTextColor(color); t.setGravity(Gravity.CENTER); if (bold) t.setTypeface(Typeface.DEFAULT_BOLD); return t;
    }
    private static LinearLayout.LayoutParams at(int w, int h, int top) { LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(w, h); p.topMargin = top; p.gravity = Gravity.CENTER_HORIZONTAL; return p; }
    private EditText field(String hint, int type) {
        EditText e = new EditText(this); e.setHint(hint); e.setInputType(type); e.setSingleLine(true); e.setTextSize(16); e.setTextColor(INK); e.setHintTextColor(SOFT);
        e.setImeOptions(EditorInfo.IME_ACTION_NEXT | EditorInfo.IME_FLAG_NO_FULLSCREEN);
        form.addView(e, at(-1, -2, dp(4))); return e;
    }
    private Button push(String text) { Button b = new Button(this); b.setText(text); b.setAllCaps(false); b.setTextSize(16); return b; }

    private ScrollView welcome() {
        LinearLayout card = new LinearLayout(this); card.setOrientation(LinearLayout.VERTICAL); card.setPadding(dp(32), dp(16), dp(32), dp(20));
        GradientDrawable round = new GradientDrawable(); round.setColor(Color.WHITE); round.setCornerRadius(dp(18)); card.setBackground(round);
        ImageView logo = new ImageView(this); logo.setImageResource(R.drawable.logo); logo.setAdjustViewBounds(true);
        card.addView(logo, at(dp(150), dp(110), 0));
        card.addView(title = words(20, INK, true), at(-1, -2, dp(4)));
        card.addView(detail = words(14, SOFT, false), at(-1, -2, dp(6)));
        card.addView(wait = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal), at(dp(220), -2, dp(18))); wait.setIndeterminate(true);
        code = new LinearLayout(this); code.setOrientation(LinearLayout.VERTICAL); card.addView(code, at(-1, -2, dp(12)));
        code.addView(words(14, SOFT, false), at(-1, -2, 0)); ((TextView) code.getChildAt(0)).setText("Adresse IP");
        code.addView(address = words(34, INK, true), at(-1, -2, 0));
        code.addView(words(14, SOFT, false), at(-1, -2, dp(8))); ((TextView) code.getChildAt(2)).setText("Code PIN");
        code.addView(pin = words(44, ACCENT, true), at(-1, -2, 0));
        form = new LinearLayout(this); form.setOrientation(LinearLayout.VERTICAL); card.addView(form, at(-1, -2, dp(8)));
        server = field("Adresse du serveur (exemple : 192.168.1.10)", InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        login = field("Identifiant de l'écran", InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        password = field("Mot de passe", InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD);
        password.setImeOptions(EditorInfo.IME_ACTION_DONE | EditorInfo.IME_FLAG_NO_FULLSCREEN);
        password.setOnEditorActionListener((v, action, e) -> {
            if (e != null && e.getAction() != KeyEvent.ACTION_DOWN) return true;
            ((InputMethodManager) getSystemService(INPUT_METHOD_SERVICE)).hideSoftInputFromWindow(v.getWindowToken(), 0); connect(); return true;
        });
        form.addView(error = words(14, WRONG, false), at(-1, -2, dp(6)));
        form.addView(connect = push("Connecter cet écran"), at(-1, -2, dp(6)));
        connect.setOnClickListener(v -> connect());
        card.addView(renew = push("Mettre à jour dans le Play Store"), at(-2, -2, dp(14))); renew.setOnClickListener(v -> store());
        card.addView(anyway = push("Afficher quand même"), at(-2, -2, dp(2))); anyway.setOnClickListener(v -> { screen.oldEngine(engine()); play(); });
        card.addView(change = push("Changer de serveur"), at(-2, -2, dp(18)));
        change.setOnClickListener(v -> changeServer());
        card.addView(other = push(""), at(-2, -2, dp(14)));
        other.setOnClickListener(v -> { if (code.getVisibility() == View.VISIBLE) ask("L'administrateur crée l'identifiant dans SignTower, onglet Écrans."); else pair(""); });
        FrameLayout middle = new FrameLayout(this); middle.addView(card, new FrameLayout.LayoutParams(dp(440), -2, Gravity.CENTER));
        ScrollView all = new ScrollView(this); all.setFillViewport(true); all.setBackgroundColor(NIGHT); all.addView(middle, new FrameLayout.LayoutParams(-1, -1));
        return all;
    }
    // ----- Ajout depuis le serveur : rien à saisir sur la TV -----
    private void pair(String why) {
        title.setText("Ajouter cet écran"); detail.setText((why.isEmpty() ? "" : why + "\n") + "Dans SignTower, onglet Écrans, indiquez cette adresse et ce code."
            + (screen.connected() ? "\nTouche Retour pour garder la connexion actuelle." : ""));
        mode(code); other.setText("Saisir l'adresse du serveur ici"); other.setVisibility(View.VISIBLE); other.requestFocus();
        expect();
    }
    private boolean asking() { return splash.getVisibility() == View.VISIBLE && (form.getVisibility() == View.VISIBLE || code.getVisibility() == View.VISIBLE); }
    private void expect() { ui.removeCallbacks(network); ui.post(network); }
    private void unexpect() { ui.removeCallbacks(network); if (pairing != null) pairing.close(); pairing = null; }
    /** Le réseau arrive parfois après l'application, et l'adresse peut changer. */
    private final Runnable network = new Runnable() {
        @Override public void run() {
            if (code.getVisibility() != View.VISIBLE || !visible) return;
            if (pairing == null) try { pairing = new Pairing(Build.MODEL, version, owner()); } catch (IOException e) { Log.w("SignTower", "Ajout impossible", e); }
            java.util.List<String> all = Pairing.addresses();
            String now = all.isEmpty() ? "TV sans réseau" : all.get(0);
            if (!now.contentEquals(address.getText())) address.setText(now);
            show();
            ui.postDelayed(this, 5000);
        }
    };
    private void show() { String p = pairing == null ? "" : pairing.pin(); String t = p.isEmpty() ? "indisponible" : p.substring(0, 3) + " " + p.substring(3); if (!t.contentEquals(pin.getText())) pin.setText(t); }
    private Pairing.Owner owner() {
        return new Pairing.Owner() {
            @Override public void pinChanged() { ui.post(MainActivity.this::show); }
            @Override public void paired(String server, String token) {
                screen.save(server, token);
                ui.postDelayed(() -> { if (!isFinishing()) open(); }, 500); // la réponse au serveur part d'abord
            }
        };
    }

    // ----- Saisie sur la TV, si le serveur ne peut pas l'appeler -----
    private void ask(String why) {
        unexpect();
        title.setText("Connecter cet écran"); detail.setText(why); error.setText(""); password.setText("");
        if (screen.server() != null) server.setText(screen.server());
        mode(form); other.setText("Revenir au code PIN"); other.setVisibility(View.VISIBLE); (server.getText().length() == 0 ? server : login).requestFocus();
    }
    private void waiting(String t, String d, boolean canChange) {
        title.setText(t); detail.setText(d); mode(null);
        change.setVisibility(canChange ? View.VISIBLE : View.GONE); if (canChange) change.requestFocus();
    }
    /** @param part la partie de l'accueil à montrer : le code, la saisie, ou rien pendant une attente. */
    private void mode(View part) {
        for (View v : new View[] {code, form}) v.setVisibility(v == part ? View.VISIBLE : View.GONE);
        wait.setVisibility(part == null ? View.VISIBLE : View.GONE); splash.setVisibility(View.VISIBLE);
        for (Button b : new Button[] {change, renew, anyway, other}) b.setVisibility(View.GONE);
        ui.removeCallbacks(playSoon);
    }
    private void changeServer() {
        shut(); // la connexion actuelle est gardée jusqu'à la réussite de la nouvelle : la touche Retour y ramène
        pair("");
    }

    private void connect() {
        if (!connect.isEnabled()) return;
        error.setText("");
        String root = Remote.address(server.getText().toString());
        if (root == null) { error.setText("Cette adresse n'est pas valable. Elle est indiquée dans la fenêtre d'état du serveur."); return; }
        connect.setEnabled(false); connect.setText("Connexion…");
        String who = login.getText().toString(), pass = password.getText().toString();
        net.execute(() -> {
            String wrong = null;
            try {
                Remote r = new Remote(root, null);
                byte[] body = new JSONObject().put("login", who).put("password", pass).toString().getBytes(StandardCharsets.UTF_8);
                String token = new JSONObject(new String(r.send(r.open("POST", "/api/screen/login", 15000), body, "application/json"), StandardCharsets.UTF_8)).getString("token");
                screen.save(root, token);
            }
            catch (Remote.Refused e) { wrong = e.code == 401 ? "Identifiant ou mot de passe incorrect." : e.code == 429 ? "Trop d'essais. Attendez une minute." : "Cette adresse n'est pas celle d'un serveur SignTower."; }
            catch (IOException e) { wrong = "Le serveur ne répond pas à cette adresse. Vérifiez l'adresse et le réseau de la TV."; }
            catch (JSONException | RuntimeException e) { wrong = "Cette adresse n'est pas celle d'un serveur SignTower."; }
            String said = wrong;
            ui.post(() -> { connect.setEnabled(true); connect.setText("Connecter cet écran"); if (said != null) error.setText(said); else if (!isFinishing()) open(); });
        });
    }

    // ---------- Diffusion ----------
    /** Ouvre l'affichage avec la connexion enregistrée. L'accueil reste visible jusqu'à la première page reçue. */
    private void open() {
        unexpect(); shut();
        waiting("Connexion au serveur…", screen.server(), false);
        int engine = engine();
        if (engine < GOOD && (engine < OLDEST || screen.oldEngine() != engine)) {
            boolean usable = engine >= OLDEST;
            waiting("Le moteur web de cette TV est à mettre à jour", "Dans le Play Store, mettez à jour « Android System WebView »" + (engine > 0 ? " (version " + engine + " ici, " + GOOD + " au minimum)" : "")
                + ", puis revenez dans SignTower." + (usable ? "\nSinon, l'heure, la météo et les textes seront trop petits. Sans réponse, l'affichage commence dans une minute." : ""), true);
            wait.setVisibility(View.GONE); renew.setVisibility(View.VISIBLE); renew.requestFocus();
            if (usable) { anyway.setVisibility(View.VISIBLE); ui.postDelayed(playSoon, 60000); } // personne devant la TV : mieux vaut afficher
            return;
        }
        play();
    }
    private void store() {
        PackageInfo p = Build.VERSION.SDK_INT >= 26 ? WebView.getCurrentWebViewPackage() : null;
        String id = p == null ? "com.google.android.webview" : p.packageName;
        ui.removeCallbacks(playSoon);
        for (String u : new String[] {"market://details?id=" + id, "https://play.google.com/store/apps/details?id=" + id})
            try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(u))); return; } catch (ActivityNotFoundException | SecurityException e) { /* le suivant */ }
        detail.setText("Cette TV n'a pas le Play Store. Cherchez une mise à jour dans ses paramètres.");
    }
    private final Runnable playSoon = this::play;
    private void play() {
        waiting("Connexion au serveur…", screen.server(), false);
        remote = new Remote(screen.server(), screen.token()); nextCapture = Long.MAX_VALUE;
        try { local = new Local(remote, getFilesDir(), secret); }
        catch (IOException e) { waiting("L'affichage n'a pas pu démarrer", String.valueOf(e.getMessage()), true); ui.postDelayed(this::retry, 10000); return; }
        Guard.start(this, false);
        load();
        ui.removeCallbacks(tick); ui.post(tick);
    }
    private void retry() { if (local == null && screen.connected() && !isFinishing()) open(); }
    private void shut() {
        ui.removeCallbacks(reload); remote = null;
        if (local != null) local.close(); local = null;
        drop();
    }
    private void drop() { if (web == null) return; WebView w = web; web = null; stage.removeView(w); w.destroy(); }

    private final Runnable reload = this::load;
    /** La page est demandée une première fois ici : on sait ainsi si le serveur, ou une copie, peut la donner. */
    private void load() {
        Local l = local; if (l == null) return;
        files.execute(() -> {
            boolean ok = l.page("/player.html").code == 200;
            ui.post(() -> {
                if (l != local) return;
                if (ok) { show(l); return; }
                waiting("Le serveur ne répond pas", "SignTower réessaie tout seul toutes les 5 secondes.\n" + screen.server(), true);
                ui.removeCallbacks(reload); ui.postDelayed(reload, 5000);
            });
        });
    }

    @SuppressLint("SetJavaScriptEnabled") private void show(Local l) {
        drop();
        try { web = new WebView(this); } catch (RuntimeException e) { waiting("Le moteur web de la TV ne répond pas", "SignTower réessaie tout seul.", true); ui.postDelayed(reload, 10000); return; }
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true); s.setMediaPlaybackRequiresUserGesture(false); s.setCacheMode(WebSettings.LOAD_NO_CACHE);
        s.setAllowFileAccess(false); s.setAllowContentAccess(false); s.setTextZoom(100);
        web.setBackgroundColor(NIGHT); web.setFocusable(false); web.setVerticalScrollBarEnabled(false); web.setHorizontalScrollBarEnabled(false);
        web.setOnLongClickListener(v -> true);
        web.setWebChromeClient(new WebChromeClient() {
            @Override public boolean onConsoleMessage(ConsoleMessage m) { if (m.messageLevel() == ConsoleMessage.MessageLevel.ERROR) Log.w("SignTower", "Page : " + m.message() + " (" + m.lineNumber() + ")"); return true; }
            @Override public Bitmap getDefaultVideoPoster() { return Bitmap.createBitmap(1, 1, Bitmap.Config.ARGB_8888); } // pas de gros bouton « lecture » entre deux vidéos
        });
        web.setWebViewClient(new WebViewClient() {
            @Override public void onPageFinished(WebView v, String url) {
                if (v != web) return;
                splash.setVisibility(View.GONE); bars();
                if (nextCapture == Long.MAX_VALUE) nextCapture = System.nanoTime() + TimeUnit.SECONDS.toNanos(10);
                explain();
            }
            @SuppressWarnings("deprecation") @Override public boolean shouldOverrideUrlLoading(WebView v, String url) { return !url.startsWith(l.root()); }
            @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) { return !r.getUrl().toString().startsWith(l.root() + "/"); }
            /** Moteur web arrêté, par manque de mémoire par exemple : on en reprend un neuf. */
            @Override public boolean onRenderProcessGone(WebView v, RenderProcessGoneDetail d) { if (v == web) { drop(); ui.postDelayed(reload, 2000); } return true; }
        });
        CookieManager.getInstance().setCookie(l.root(), "relais=" + secret + "; Path=/; HttpOnly; SameSite=Strict");
        stage.addView(web); turn();
        l.asked = shownAt = System.nanoTime();
        web.loadUrl(l.root() + "/player.html");
    }

    /** Une TV ne sait pas tourner son image : l'affichage le fait pour les écrans montés à la verticale. */
    private void turn() {
        if (web == null) return;
        int w = stage.getWidth(), h = stage.getHeight(), r = screen.rotation(); if (w == 0) return;
        boolean side = r % 180 != 0;
        web.setLayoutParams(new FrameLayout.LayoutParams(side ? h : w, side ? w : h, Gravity.CENTER)); web.setRotation(r);
    }

    private static int engine() {
        if (Build.VERSION.SDK_INT >= 26) {
            PackageInfo p = WebView.getCurrentWebViewPackage(); if (p == null || p.versionName == null) return 0;
            Matcher m = Pattern.compile("^(\\d+)\\.").matcher(p.versionName); return m.find() ? Integer.parseInt(m.group(1)) : OLDEST;
        }
        return OLDEST; // inconnu : on essaie
    }

    // ---------- Échange avec le serveur, toutes les 10 secondes ----------
    private boolean busy;
    private final Runnable tick = new Runnable() {
        @Override public void run() {
            ui.removeCallbacks(this); if (!visible) return;
            ui.postDelayed(this, 10000);
            Remote r = remote; Local l = local; if (r == null || l == null) return;
            // L'affichage demande sa programmation toutes les 5 secondes. Une minute et demie de silence : il est bloqué.
            if (web != null && System.nanoTime() - Math.max(l.asked, shownAt) > 90_000_000_000L) { Log.w("SignTower", "Affichage bloqué, relancé"); drop(); load(); }
            if (busy) return;
            busy = true;
            net.execute(() -> { try { exchange(r, l); } finally { ui.post(() -> busy = false); } });
        }
    };
    private void exchange(Remote r, Local l) {
        try {
            java.net.HttpURLConnection c = r.open("GET", "/api/screen/config", 20000);
            c.setRequestProperty("X-SignTower-Version", version); c.setRequestProperty("X-SignTower-Update", Uri.encode(Updater.state));
            JSONObject o = new JSONObject(new String(r.send(c, null, null), StandardCharsets.UTF_8));
            files.execute(l::sync);
            int every = o.getInt("intervalMinutes"); boolean now = o.getBoolean("captureNow");
            if (o.optBoolean("update") && !Updater.state.startsWith("en cours")) Updater.ask(this, r);
            ui.post(() -> {
                if (r != remote) return;
                long next = System.nanoTime() + TimeUnit.MINUTES.toNanos(every);
                if (every != minutes) { minutes = every; if (nextCapture != Long.MAX_VALUE && next < nextCapture) nextCapture = next; }
                if (now || System.nanoTime() >= nextCapture && nextCapture != Long.MAX_VALUE) { nextCapture = next; capture(r); }
            });
        }
        catch (Remote.Refused e) {
            if (e.code == 401) ui.post(() -> {
                if (r != remote) return;
                shut(); screen.forget();
                pair("Cet écran n'est plus reconnu par le serveur : il a été supprimé, ou son identifiant sert sur un autre écran.");
            });
        }
        catch (IOException | JSONException | RuntimeException e) { /* réseau coupé : nouvel essai au prochain passage */ }
    }

    // ---------- Capture ----------
    private void capture(Remote r) {
        View v = getWindow().getDecorView(); int w = v.getWidth(), h = v.getHeight(); if (w == 0 || h == 0) return;
        float scale = Math.min(1f, 1280f / Math.max(w, h));
        Bitmap b = Bitmap.createBitmap(Math.max(1, Math.round(w * scale)), Math.max(1, Math.round(h * scale)), Bitmap.Config.ARGB_8888);
        if (Build.VERSION.SDK_INT >= 26) {
            // Copie de l'image réellement affichée, vidéos comprises.
            try { PixelCopy.request(getWindow(), b, code -> { if (code == PixelCopy.SUCCESS) upload(r, b); else Log.w("SignTower", "Capture impossible : " + code); }, ui); }
            catch (IllegalArgumentException e) { Log.w("SignTower", "Capture impossible", e); }
        } else { Canvas c = new Canvas(b); c.scale(scale, scale); v.draw(c); upload(r, b); } // avant Android 8, les vidéos y restent noires
    }
    private void upload(Remote r, Bitmap shot) {
        int turned = splash.getVisibility() == View.VISIBLE ? 0 : screen.rotation();
        net.execute(() -> {
            Bitmap b = shot;
            if (turned != 0) { Matrix m = new Matrix(); m.setRotate(-turned); b = Bitmap.createBitmap(shot, 0, 0, shot.getWidth(), shot.getHeight(), m, true); }
            ByteArrayOutputStream o = new ByteArrayOutputStream(); b.compress(Bitmap.CompressFormat.JPEG, 80, o);
            try { r.send(r.open("POST", "/api/screen/capture", 20000), o.toByteArray(), "image/jpeg"); }
            catch (IOException e) { Log.w("SignTower", "Capture non envoyée : " + e.getMessage()); }
        });
    }

    // ---------- Télécommande ----------
    @SuppressWarnings("deprecation") @Override public void onBackPressed() { if (asking() && screen.connected()) open(); else if (asking() && form.getVisibility() == View.VISIBLE) pair(""); else options(); }
    @Override public boolean onKeyUp(int key, KeyEvent e) {
        if (splash.getVisibility() != View.VISIBLE && (key == KeyEvent.KEYCODE_DPAD_CENTER || key == KeyEvent.KEYCODE_ENTER || key == KeyEvent.KEYCODE_MENU)) { options(); return true; }
        return super.onKeyUp(key, e);
    }
    private void options() {
        if (menu != null && menu.isShowing() || isFinishing()) return;
        boolean ready = screen.mayOpenAlone();
        String[] turned = {"horizontal", "vertical", "horizontal, à l'envers", "vertical, dans l'autre sens"};
        String[] items = {"Revenir à l'affichage", "Ouvrir SignTower avec la TV : " + (!screen.auto() ? "non" : ready ? "oui" : "oui, mais Android le bloque encore"),
            "Sens de l'écran : " + turned[screen.rotation() / 90], "Changer de serveur", "Quitter SignTower"};
        menu = new AlertDialog.Builder(this).setTitle("SignTower " + version).setItems(items, (d, i) -> {
            if (i == 1) { if (!screen.auto()) { screen.auto(true); if (!ready) guide(); } else if (!ready) guide(); else screen.auto(false); }
            if (i == 2) { screen.rotation((screen.rotation() + 90) % 360); turn(); }
            if (i == 3) sure();
            if (i == 4) { stopService(new Intent(this, Guard.class)); finish(); }
        }).create();
        menu.show(); AlertDialog m = menu; ui.postDelayed(() -> { if (m.isShowing()) m.dismiss(); }, 60000); // personne : l'affichage reprend
    }
    private void sure() {
        if (remote == null) return;
        new AlertDialog.Builder(this).setTitle("Changer de serveur ?").setMessage("La TV affichera son adresse et un code PIN, à indiquer dans l'onglet Écrans du nouveau serveur.")
            .setPositiveButton("Changer", (d, i) -> changeServer()).setNegativeButton("Annuler", null).show();
    }

    /** Une seule fois, après la première connexion. */
    private void explain() { if (!screen.told() && !screen.mayOpenAlone()) { screen.told(true); guide(); } }
    private void guide() {
        boolean tcl = "TCL".equalsIgnoreCase(Build.MANUFACTURER) || "TCL".equalsIgnoreCase(Build.BRAND);
        new AlertDialog.Builder(this).setTitle("Ouvrir SignTower en même temps que la TV")
            .setMessage("Android demande votre accord. Dans la liste qui va s'ouvrir, activez SignTower sous « Superposition à d'autres applis ».\n\nSi rien ne s'ouvre : Paramètres > Applications > Accès spéciaux des applications."
                + (tcl ? "\n\nSur une TCL, ouvrez aussi « Safety Guard » si elle est présente, puis Permission shield > Auto launch permission, et autorisez SignTower." : ""))
            .setPositiveButton("Ouvrir les réglages", (d, i) -> {
                Uri me = Uri.parse("package:" + getPackageName());
                for (Intent s : new Intent[] {new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, me), new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION),
                    new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, me), new Intent(Settings.ACTION_SETTINGS)})
                    try { startActivity(s); return; } catch (ActivityNotFoundException | SecurityException e) { /* absent de cette TV : le suivant */ }
            }).setNegativeButton("Plus tard", null).show();
    }
}
