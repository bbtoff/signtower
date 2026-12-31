package io.github.bbtoff.signtower;

import java.io.BufferedInputStream;
import java.io.BufferedOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.io.RandomAccessFile;
import java.net.HttpURLConnection;
import java.net.InetAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.HashMap;
import java.util.LinkedHashSet;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Relais entre l'affichage et le serveur, ouvert sur la TV seulement (127.0.0.1).
 * Il garde une copie de la page, de la programmation des 7 prochains jours et des médias :
 * si le serveur ne répond plus, l'affichage continue, même après un redémarrage de la TV.
 * Sans rien d'Android, pour être essayé sur un PC.
 */
final class Local {
    private static final String SCENE = "/api/screen/scene", POLICY = "default-src 'self'; img-src 'self' android-webview-video-poster:; style-src 'self' 'unsafe-inline'";
    private static final long MARGIN = 300_000_000; // place toujours laissée libre sur la TV
    private static final Pattern LINK = Pattern.compile("\"/media/([0-9A-Za-z][0-9A-Za-z._-]*)\"");
    private static final Map<String, String> PAGES = new HashMap<>();
    static {
        PAGES.put("/player.html", "text/html; charset=utf-8"); PAGES.put("/style.css", "text/css");
        for (String js : new String[] {"player", "scene", "widgets", "util"}) PAGES.put("/" + js + ".js", "text/javascript");
        PAGES.put("/signtower.webp", "image/webp"); PAGES.put("/signtower.svg", "image/svg+xml");
        PAGES.put(SCENE, "application/json; charset=utf-8");
    }

    private final Remote remote;
    private final String secret;
    private final File pages, medias;
    private final ServerSocket door;
    private final ExecutorService hands = Executors.newCachedThreadPool();
    private final AtomicBoolean copying = new AtomicBoolean();
    private volatile boolean closed;
    private volatile long down; // dernier échec : évite d'attendre le serveur pour chaque fichier
    /** Dernière demande de l'affichage. S'il ne demande plus rien, il est bloqué. */
    volatile long asked = System.nanoTime();

    /** @param secret cookie exigé : une autre application de la TV ne peut pas utiliser ce relais. */
    Local(Remote remote, File folder, String secret) throws IOException {
        this.remote = remote; this.secret = secret;
        File copies = new File(folder, "copie"), root = new File(copies, key(remote.root));
        File[] others = copies.listFiles(); // TV passée sur un autre serveur : l'ancienne copie ne sert plus
        if (others != null) for (File o : others) if (!o.equals(root)) wipe(o);
        pages = new File(root, "page"); medias = new File(root, "medias");
        if (!pages.isDirectory() && !pages.mkdirs() || !medias.isDirectory() && !medias.mkdirs()) throw new IOException("la mémoire de la TV refuse l'écriture");
        door = new ServerSocket(0, 50, InetAddress.getByAddress(new byte[] {127, 0, 0, 1}));
        Thread t = new Thread(this::listen, "relais"); t.setDaemon(true); t.start();
    }

    String root() { return "http://127.0.0.1:" + door.getLocalPort(); }
    void close() { closed = true; try { door.close(); } catch (IOException e) { /* déjà fermé */ } hands.shutdownNow(); }

    private void listen() {
        while (!closed) try { Socket s = door.accept(); hands.execute(() -> serve(s)); }
        catch (IOException | RuntimeException e) { if (closed) return; try { Thread.sleep(200); } catch (InterruptedException x) { return; } }
    }

    private void serve(Socket s) {
        try (Socket socket = s; InputStream in = new BufferedInputStream(socket.getInputStream()); OutputStream out = new BufferedOutputStream(socket.getOutputStream(), 65536)) {
            socket.setSoTimeout(30000);
            String[] first = line(in).split(" ");
            Map<String, String> head = new HashMap<>();
            for (String l; !(l = line(in)).isEmpty(); ) { int i = l.indexOf(':'); if (i > 0 && head.size() < 100) head.put(l.substring(0, i).toLowerCase(Locale.ROOT), l.substring(i + 1).trim()); }
            if (first.length < 2) return;
            String path = first[1].split("\\?")[0];
            if (!Arrays.asList(String.valueOf(head.get("cookie")).split("; *")).contains("relais=" + secret)) answer(out, 403, null, null, false);
            else if (first[0].equals("GET") && PAGES.containsKey(path)) {
                if (path.equals(SCENE)) asked = System.nanoTime();
                Page p = page(path);
                answer(out, p.code, p.body, PAGES.get(path), p.copy);
            }
            else if (first[0].equals("GET") && LINK.matcher('"' + path + '"').matches()) media(path.substring(7), head.get("range"), out);
            else if (first[0].equals("POST") && path.equals("/api/screen/alert")) { // « message d'urgence affiché »
                try { remote.send(remote.open("POST", first[1], 5000), new byte[0], "text/plain"); answer(out, 204, null, null, false); }
                catch (Remote.Refused e) { answer(out, e.code, null, null, false); }
                catch (IOException e) { answer(out, 502, null, null, false); }
            }
            else answer(out, 404, null, null, false);
            out.flush();
        } catch (IOException | RuntimeException e) { /* l'affichage a changé de contenu entre-temps */ }
    }

    private static String line(InputStream in) throws IOException {
        StringBuilder b = new StringBuilder(); int c;
        while ((c = in.read()) != '\n') { if (c < 0 || b.length() > 8192) throw new IOException("demande incomplète"); if (c != '\r') b.append((char) c); }
        return b.toString();
    }
    private static void answer(OutputStream out, int code, byte[] body, String type, boolean copy) throws IOException {
        int size = body == null ? 0 : body.length;
        head(out, code, type, (copy ? "X-Copie-Locale: 1\r\n" : "") + (code == 204 ? "" : "Content-Length: " + size + "\r\n"));
        if (size > 0) out.write(body);
    }
    private static void head(OutputStream out, int code, String type, String more) throws IOException {
        out.write(("HTTP/1.1 " + code + " SignTower\r\n" + (type == null ? "" : "Content-Type: " + type + "\r\n") + more
            + "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: " + POLICY + "\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.ISO_8859_1));
    }

    static final class Page {
        final int code; final byte[] body; final boolean copy;
        Page(int code, byte[] body, boolean copy) { this.code = code; this.body = body; this.copy = copy; }
    }
    /** La réponse du serveur, ou sa dernière copie s'il est injoignable. */
    Page page(String path) {
        File file = new File(pages, path.substring(1).replace('/', '-'));
        if (path.equals(SCENE) || down == 0 || System.nanoTime() - down > 10_000_000_000L || !file.exists()) try {
            byte[] body = remote.get(path, 5000);
            down = 0;
            if (!file.exists() || !Arrays.equals(read(file), body)) write(file, body);
            return new Page(200, body, false);
        } catch (Remote.Refused e) {
            if (e.code < 500) return new Page(e.code, null, false); // 401 : le programme demandera une nouvelle connexion
        } catch (IOException e) { down = System.nanoTime() | 1; }
        try { return new Page(200, read(file), true); } catch (IOException e) { return new Page(502, null, false); }
    }

    private void media(String name, String range, OutputStream out) throws IOException {
        File file = new File(medias, name);
        if (!file.exists()) { relay(name, range, out); return; }
        try (RandomAccessFile f = new RandomAccessFile(file, "r")) {
            long size = f.length(), from = 0, to = size - 1; boolean part = false;
            Matcher m = Pattern.compile("bytes=(\\d*)-(\\d*)").matcher(String.valueOf(range));
            if (m.matches() && !(m.group(1).isEmpty() && m.group(2).isEmpty())) {
                part = true;
                if (m.group(1).isEmpty()) from = Math.max(0, size - Long.parseLong(m.group(2)));
                else { from = Long.parseLong(m.group(1)); if (!m.group(2).isEmpty()) to = Math.min(to, Long.parseLong(m.group(2))); }
                if (from > to) { head(out, 416, null, "Content-Range: bytes */" + size + "\r\nContent-Length: 0\r\n"); return; }
            }
            head(out, part ? 206 : 200, mime(name), "Accept-Ranges: bytes\r\nContent-Length: " + (to - from + 1) + "\r\n" + (part ? "Content-Range: bytes " + from + "-" + to + "/" + size + "\r\n" : ""));
            f.seek(from);
            byte[] b = new byte[65536]; long left = to - from + 1; int n;
            while (left > 0 && (n = f.read(b, 0, (int) Math.min(b.length, left))) > 0) { out.write(b, 0, n); left -= n; }
        }
    }
    /** Média pas encore copié : lu directement sur le serveur. */
    private void relay(String name, String range, OutputStream out) throws IOException {
        HttpURLConnection c = remote.open("GET", "/media/" + name, 15000);
        try {
            if (range != null) c.setRequestProperty("Range", range);
            int code;
            try { code = c.getResponseCode(); } catch (IOException e) { answer(out, 502, null, null, false); return; }
            if (code != 200 && code != 206) { answer(out, code, null, null, false); return; }
            StringBuilder more = new StringBuilder("Accept-Ranges: bytes\r\n");
            for (String h : new String[] {"Content-Length", "Content-Range"}) if (c.getHeaderField(h) != null) more.append(h).append(": ").append(c.getHeaderField(h)).append("\r\n");
            head(out, code, mime(name), more.toString());
            try (InputStream in = c.getInputStream()) { byte[] b = new byte[65536]; int n; while ((n = in.read(b)) > 0) out.write(b, 0, n); }
        } finally { c.disconnect(); }
    }

    /** Copie les médias qui manquent et retire ceux qui ne servent plus. Une seule copie à la fois. */
    void sync() {
        File scene = new File(pages, SCENE.substring(1).replace('/', '-'));
        if (!scene.exists() || !copying.compareAndSet(false, true)) return;
        try {
            Set<String> wanted = new LinkedHashSet<>();
            for (Matcher m = LINK.matcher(new String(read(scene), StandardCharsets.UTF_8)); m.find(); ) wanted.add(m.group(1));
            File[] here = medias.listFiles();
            if (here != null) for (File f : here) if (!wanted.contains(f.getName())) f.delete(); // d'abord : une TV a peu de place
            for (String name : wanted) if (!closed && !new File(medias, name).exists()) copy(name);
        } catch (IOException e) { /* nouvel essai au prochain passage */ }
        finally { copying.set(false); }
    }
    private void copy(String name) throws IOException {
        HttpURLConnection c = remote.open("GET", "/media/" + name, 30000);
        try {
            if (c.getResponseCode() != 200) return;
            String length = c.getHeaderField("Content-Length");
            long size = length == null ? 0 : Long.parseLong(length);
            if (medias.getUsableSpace() < size + MARGIN) return; // ce média restera lu sur le serveur
            File part = new File(medias, name + ".part");
            try (InputStream in = c.getInputStream(); FileOutputStream out = new FileOutputStream(part)) {
                byte[] b = new byte[65536]; int n;
                while ((n = in.read(b)) > 0) { if (closed) return; out.write(b, 0, n); }
                out.getFD().sync();
            }
            if (size > 0 && part.length() != size || !part.renameTo(new File(medias, name))) throw new IOException("copie incomplète");
        } finally { c.disconnect(); }
    }

    private static String mime(String name) {
        switch (name.substring(name.lastIndexOf('.') + 1)) {
            case "jpg": case "jpeg": return "image/jpeg";
            case "png": return "image/png";
            case "gif": return "image/gif";
            case "webp": return "image/webp";
            case "mp4": return "video/mp4";
            case "webm": return "video/webm";
            default: return "application/octet-stream";
        }
    }
    private static byte[] read(File f) throws IOException { try (InputStream in = new FileInputStream(f)) { return Remote.all(in); } }
    /** Passe par un second fichier : une coupure de courant ne laisse jamais une copie à moitié écrite. */
    private synchronized void write(File f, byte[] body) {
        File tmp = new File(f.getPath() + ".tmp");
        try { try (FileOutputStream o = new FileOutputStream(tmp)) { o.write(body); o.getFD().sync(); } tmp.renameTo(f); }
        catch (IOException e) { /* mémoire pleine : l'affichage continue avec la réponse reçue */ }
    }
    private static void wipe(File f) { File[] in = f.listFiles(); if (in != null) for (File x : in) wipe(x); f.delete(); }
    private static String key(String s) {
        try {
            StringBuilder b = new StringBuilder();
            for (byte x : Arrays.copyOf(MessageDigest.getInstance("SHA-256").digest(s.getBytes(StandardCharsets.UTF_8)), 6)) b.append(String.format(Locale.ROOT, "%02x", x));
            return b.toString();
        } catch (java.security.NoSuchAlgorithmException e) { throw new IllegalStateException(e); }
    }
}
