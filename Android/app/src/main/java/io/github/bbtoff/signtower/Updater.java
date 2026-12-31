package io.github.bbtoff.signtower;

import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;
import android.os.Build;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/**
 * Mise à jour demandée depuis la page Écrans. Android refuse de lui-même tout APK qui n'est pas signé par la même clé que celui-ci.
 * La première fois, il faut accepter avec la télécommande ; ensuite, Android 12 et plus peut s'en passer.
 */
final class Updater {
    static volatile String state = "pret";
    private static boolean running;

    static void fail(String why) { state = "erreur " + new SimpleDateFormat("HH:mm", Locale.FRANCE).format(new Date()) + " : " + why; }

    static synchronized void ask(Context c, Remote r) {
        if (running) return;
        running = true; state = "en cours";
        new Thread(() -> {
            try { install(c.getApplicationContext(), r); }
            catch (Remote.Refused e) { fail(e.code == 404 ? "ce serveur ne propose pas l'application TV" : "le serveur a refusé (" + e.code + ")"); }
            catch (IOException | RuntimeException e) { fail("la mise à jour n'a pas pu être installée (" + e.getMessage() + ")"); }
            finally { synchronized (Updater.class) { running = false; } }
        }, "mise-a-jour").start();
    }

    private static void install(Context c, Remote r) throws IOException {
        if (Build.VERSION.SDK_INT >= 26 && !c.getPackageManager().canRequestPackageInstalls()) { fail("sur la TV, autorisez SignTower dans « Installer des applis inconnues »"); return; }
        HttpURLConnection h = r.open("GET", "/tv", 30000);
        PackageInstaller installer = c.getPackageManager().getPackageInstaller();
        int id = -1;
        try {
            if (h.getResponseCode() != 200) throw new Remote.Refused(h.getResponseCode());
            PackageInstaller.SessionParams p = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
            p.setAppPackageName(c.getPackageName());
            if (Build.VERSION.SDK_INT >= 31) p.setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_NOT_REQUIRED);
            id = installer.createSession(p);
            try (PackageInstaller.Session s = installer.openSession(id)) {
                try (InputStream in = h.getInputStream(); OutputStream out = s.openWrite("SignTower", 0, h.getContentLength())) {
                    byte[] b = new byte[65536]; int n;
                    while ((n = in.read(b)) > 0) out.write(b, 0, n);
                    s.fsync(out);
                }
                state = "en cours : à accepter sur la TV si elle le demande";
                s.commit(PendingIntent.getBroadcast(c, id, new Intent(c, Result.class),
                    PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 31 ? PendingIntent.FLAG_MUTABLE : 0)).getIntentSender());
            }
        } catch (IOException | RuntimeException e) { if (id >= 0) try { installer.abandonSession(id); } catch (RuntimeException x) { /* déjà fermée */ } throw e; }
        finally { h.disconnect(); }
    }

    /** Réponse d'Android. En cas de réussite, l'application est relancée par Boot. */
    public static final class Result extends BroadcastReceiver {
        @SuppressWarnings("deprecation") @Override public void onReceive(Context c, Intent i) {
            int s = i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
            if (s == PackageInstaller.STATUS_PENDING_USER_ACTION) {
                Intent confirm = i.getParcelableExtra(Intent.EXTRA_INTENT);
                try { c.startActivity(confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)); } catch (RuntimeException e) { fail("la TV n'a pas pu demander l'accord"); }
            }
            else if (s == PackageInstaller.STATUS_FAILURE_ABORTED) fail("refusée sur la TV");
            else if (s == PackageInstaller.STATUS_FAILURE_CONFLICT || s == PackageInstaller.STATUS_FAILURE_INCOMPATIBLE) fail("cet APK n'a pas la même signature, ou ne convient pas à cette TV");
            else if (s == PackageInstaller.STATUS_FAILURE_STORAGE) fail("il n'y a plus assez de place sur la TV");
            else if (s != PackageInstaller.STATUS_SUCCESS) fail("Android l'a refusée (" + i.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) + ")");
        }
    }
}
