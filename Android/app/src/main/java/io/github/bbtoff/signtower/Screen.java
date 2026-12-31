package io.github.bbtoff.signtower;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Build;
import android.provider.Settings;

/** Réglages de cette TV, dans l'espace privé de l'application. */
final class Screen {
    private final SharedPreferences p;
    private final Context c;
    Screen(Context c) { this.c = c.getApplicationContext(); p = this.c.getSharedPreferences("ecran", Context.MODE_PRIVATE); }

    String server() { return p.getString("serveur", null); }
    String token() { return p.getString("cle", null); }
    boolean connected() { return token() != null; }
    void save(String server, String token) { p.edit().putString("serveur", server).putString("cle", token).commit(); }
    /** L'adresse reste proposée pour la connexion suivante. */
    void forget() { p.edit().remove("cle").commit(); }

    boolean auto() { return p.getBoolean("auto", true); }
    void auto(boolean on) { p.edit().putBoolean("auto", on).apply(); }
    /** Vrai quand l'affichage occupe la TV : s'il s'arrête sans prévenir, il se rouvre. */
    boolean shown() { return p.getBoolean("affiche", false); }
    void shown(boolean yes) { p.edit().putBoolean("affiche", yes).apply(); }
    int rotation() { return p.getInt("rotation", 0); }
    void rotation(int degrees) { p.edit().putInt("rotation", degrees).apply(); }
    boolean told() { return p.getBoolean("explique", false); }
    void told(boolean yes) { p.edit().putBoolean("explique", yes).apply(); }

    /** Moteur web ancien, accepté tel quel avec le bouton « Afficher quand même ». */
    int oldEngine() { return p.getInt("moteur", 0); }
    void oldEngine(int version) { p.edit().putInt("moteur", version).apply(); }

    /** Vrai si Android laisse l'application s'ouvrir seule. */
    boolean mayOpenAlone() { return Build.VERSION.SDK_INT < 29 || Settings.canDrawOverlays(c); }
}
