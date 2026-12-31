package io.github.bbtoff.signtower;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.ServiceInfo;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.Process;
import android.util.Log;

/** Rouvre l'affichage au démarrage et quand la TV sort de veille. Rester au premier plan évite qu'Android l'arrête. */
public final class Guard extends Service {
    private final Handler later = new Handler(Looper.getMainLooper());
    private final BroadcastReceiver wake = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent i) { if (new Screen(c).auto()) open(); }
    };

    static void start(Context c, boolean open) {
        Intent i = new Intent(c, Guard.class).putExtra("ouvrir", open);
        try { if (Build.VERSION.SDK_INT >= 26) c.startForegroundService(i); else c.startService(i); }
        catch (RuntimeException e) { Log.w("SignTower", "Service refusé", e); if (open) show(c); }
    }
    /** Une erreur imprévue ne doit pas laisser une fenêtre « SignTower s'est arrêté » sur la TV : l'application s'arrête, Android relance ce service, l'affichage revient. */
    static void restartOnError() {
        Thread.setDefaultUncaughtExceptionHandler((t, e) -> { Log.e("SignTower", "Arrêt sur erreur", e); Process.killProcess(Process.myPid()); });
    }
    static void show(Context c) {
        try { c.startActivity(new Intent(c, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)); }
        catch (RuntimeException e) { Log.w("SignTower", "Ouverture refusée", e); }
    }

    @Override public void onCreate() {
        super.onCreate(); restartOnError();
        Notification.Builder n;
        if (Build.VERSION.SDK_INT >= 26) {
            getSystemService(NotificationManager.class).createNotificationChannel(new NotificationChannel("affichage", "Affichage", NotificationManager.IMPORTANCE_LOW));
            n = new Notification.Builder(this, "affichage");
        } else n = new Notification.Builder(this);
        int flags = Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0;
        n.setSmallIcon(R.drawable.notification).setContentTitle("SignTower").setContentText("L'affichage de cette TV est actif.")
            .setContentIntent(PendingIntent.getActivity(this, 0, new Intent(this, MainActivity.class), flags));
        if (Build.VERSION.SDK_INT >= 34) startForeground(1, n.build(), ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE); else startForeground(1, n.build());
        registerReceiver(wake, new IntentFilter(Intent.ACTION_SCREEN_ON)); // envoyé par Android seulement
    }
    @Override public int onStartCommand(Intent i, int flags, int id) {
        // Sans intention, Android relance le service après un arrêt brutal de l'application : l'affichage revient s'il était là.
        if (i == null ? new Screen(this).shown() : i.getBooleanExtra("ouvrir", false)) open();
        return START_STICKY;
    }
    /** L'accueil de la TV s'affiche parfois après nous : on insiste un peu, puis on laisse la main. */
    private void open() {
        later.removeCallbacksAndMessages(null);
        for (int s : new int[] {0, 5, 15, 30}) later.postDelayed(() -> { if (!MainActivity.visible) show(this); }, s * 1000L);
    }
    @Override public void onDestroy() { later.removeCallbacksAndMessages(null); unregisterReceiver(wake); super.onDestroy(); }
    @Override public IBinder onBind(Intent i) { return null; }
}
