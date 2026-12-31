package io.github.bbtoff.signtower;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.MalformedURLException;
import java.net.Proxy;
import java.net.URL;

/** Échanges avec le serveur SignTower. Sans rien d'Android, pour être essayé sur un PC. */
final class Remote {
    final String root, token;
    Remote(String root, String token) { this.root = root; this.token = token; }

    static final class Refused extends IOException {
        final int code;
        Refused(int code) { super("réponse " + code); this.code = code; }
    }

    /** « 192.168.1.10 » suffit : http et le port habituel sont ajoutés. Rien si l'adresse n'est pas valable. */
    static String address(String typed) {
        String t = typed.trim();
        if (t.isEmpty() || t.contains(" ")) return null;
        boolean full = t.contains("://");
        try {
            URL u = new URL(full ? t : "http://" + t);
            if (!u.getProtocol().equals("http") && !u.getProtocol().equals("https") || u.getHost().isEmpty() || u.getUserInfo() != null) return null;
            int port = u.getPort() >= 0 ? u.getPort() : full ? -1 : 8085;
            return u.getProtocol() + "://" + u.getHost() + (port < 0 || port == u.getDefaultPort() ? "" : ":" + port);
        } catch (MalformedURLException e) { return null; }
    }

    /** Le serveur est sur le réseau local : jamais de proxy, ni de redirection qui emporterait la clé ailleurs. */
    HttpURLConnection open(String method, String path, int timeout) throws IOException {
        HttpURLConnection c = (HttpURLConnection) new URL(root + path).openConnection(Proxy.NO_PROXY);
        c.setRequestMethod(method);
        c.setConnectTimeout(timeout); c.setReadTimeout(timeout);
        c.setInstanceFollowRedirects(false); c.setUseCaches(false);
        c.setRequestProperty("Accept-Encoding", "identity");
        if (token != null) c.setRequestProperty("Authorization", "Bearer " + token);
        return c;
    }

    byte[] send(HttpURLConnection c, byte[] body, String type) throws IOException {
        try {
            if (body != null) {
                c.setDoOutput(true); c.setFixedLengthStreamingMode(body.length); c.setRequestProperty("Content-Type", type);
                try (OutputStream o = c.getOutputStream()) { o.write(body); }
            }
            int code = c.getResponseCode();
            if (code < 200 || code > 299) throw new Refused(code);
            try (InputStream in = c.getInputStream()) { return all(in); }
        } finally { c.disconnect(); }
    }
    byte[] get(String path, int timeout) throws IOException { return send(open("GET", path, timeout), null, null); }

    static byte[] all(InputStream in) throws IOException {
        ByteArrayOutputStream o = new ByteArrayOutputStream(); byte[] b = new byte[16384]; int n;
        while ((n = in.read(b)) > 0) o.write(b, 0, n);
        return o.toByteArray();
    }
}
