package io.github.bbtoff.signtower;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** TV allumée, ou application mise à jour : l'affichage se rouvre. */
public final class Boot extends BroadcastReceiver {
    @Override public void onReceive(Context c, Intent i) {
        Screen s = new Screen(c);
        boolean updated = Intent.ACTION_MY_PACKAGE_REPLACED.equals(i.getAction());
        if (s.connected() && (s.auto() || updated)) Guard.start(c, true);
    }
}
