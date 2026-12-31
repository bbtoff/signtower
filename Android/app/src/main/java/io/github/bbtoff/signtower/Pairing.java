package io.github.bbtoff.signtower;

import java.io.BufferedInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.NetworkInterface;
import java.net.ServerSocket;
import java.net.Socket;
import java.net.SocketException;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Iterator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.SynchronousQueue;
import java.util.concurrent.ThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import javax.crypto.Mac;
import javax.crypto.spec.SecretKeySpec;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/**
 * Ajout de l'écran depuis le serveur : la TV affiche son adresse et un PIN, puis attend l'appel du serveur. Protocole 1, commun aux clients Windows, TV et Raspberry Pi.
 * Le PIN ne circule pas : le serveur prouve qu'il le connaît. Sans rien d'Android, pour être essayé sur un PC.
 */
final class Pairing {
    interface Owner {
        /** Le PIN a changé après trop d'erreurs. */
        void pinChanged();
        /** Enregistre la connexion. La réponse part au serveur ensuite. */
        void paired(String server, String token);
    }
    static final int PORT = 8087;
    private static final int TRIES = 5, LIMIT = 8192, NONCES = 8;
    private static final long PAUSE = 30_000, FRESH = 60_000;

    private final Owner owner;
    private final String name, version;
    private final ServerSocket door;
    private final SecureRandom random = new SecureRandom();
    private final Map<String, Long> nonces = new LinkedHashMap<>();
    // Quatre demandes à la fois au plus : au-delà, la liaison est fermée.
    private final ExecutorService hands = new ThreadPoolExecutor(0, 4, 10, TimeUnit.SECONDS, new SynchronousQueue<Runnable>());
    private volatile String pin;
    private volatile boolean closed;
    private int left = TRIES;
    private long pausedUntil;
    private boolean paired;

    Pairing(String name, String version, Owner owner) throws IOException { this(PORT, name, version, owner); }
    Pairing(int port, String name, String version, Owner owner) throws IOException {
        this.owner = owner; this.name = name; this.version = version; pin = draw();
        door = new ServerSocket();
        try { door.setReuseAddress(true); door.bind(new InetSocketAddress(port), 10); } catch (IOException e) { door.close(); throw e; }
        Thread t = new Thread(this::listen, "ajout"); t.setDaemon(true); t.start();
    }

    String pin() { return pin; }
    void close() { closed = true; try { door.close(); } catch (IOException e) { /* déjà fermé */ } hands.shutdown(); }
    private String draw() { return String.format(Locale.ROOT, "%06d", random.nextInt(1_000_000)); }
    private static long now() { return System.nanoTime() / 1_000_000; }

    /** Adresses de la TV sur le réseau, câble d'abord. */
    static List<String> addresses() {
        List<String> wired = new ArrayList<>(), others = new ArrayList<>();
        try {
            for (NetworkInterface n : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!n.isUp() || n.isLoopback() || n.isPointToPoint()) continue;
                for (InetAddress a : Collections.list(n.getInetAddresses()))
                    if (a instanceof Inet4Address && !a.isLinkLocalAddress()) (n.getName().startsWith("eth") ? wired : others).add(a.getHostAddress());
            }
        } catch (SocketException | RuntimeException e) { /* pas encore de réseau */ }
        wired.addAll(others); return wired;
    }

    private void listen() {
        while (!closed) try {
            Socket s = door.accept();
            try { hands.execute(() -> serve(s)); } catch (RuntimeException e) { s.close(); }
        } catch (IOException e) { if (closed) return; try { Thread.sleep(200); } catch (InterruptedException x) { return; } }
    }

    private static final class Answer {
        final int code; final JSONObject body;
        Answer(int code, JSONObject body) { this.code = code; this.body = body; }
    }
    private static Answer error(int code, String why) throws JSONException { return new Answer(code, new JSONObject().put("erreur", why)); }

    private void serve(Socket s) {
        try (Socket socket = s; InputStream in = new BufferedInputStream(socket.getInputStream()); OutputStream out = socket.getOutputStream()) {
            socket.setSoTimeout(5000);
            long end = now() + 10_000; // une demande qui traîne ne garde pas la place
            int[] budget = {LIMIT};
            String[] first = line(in, budget, end).split(" ");
            int size = 0;
            for (String l; !(l = line(in, budget, end)).isEmpty(); ) if (l.toLowerCase(Locale.ROOT).startsWith("content-length:")) size = Integer.parseInt(l.substring(15).trim());
            Answer a;
            if (first.length < 2 || !first[1].equals("/ajout") || !first[0].equals("GET") && !first[0].equals("POST")) a = error(404, "inconnu");
            else if (paused()) a = error(429, "attente");
            else if (first[0].equals("GET")) a = new Answer(200, new JSONObject().put("app", "SignTower").put("protocole", 1).put("type", "tv").put("nom", name).put("version", version).put("nonce", nonce()));
            else if (size <= 0 || size > LIMIT) a = error(400, "demande");
            else {
                byte[] b = new byte[size];
                for (int n = 0, r; n < size; n += r) { if (now() > end || (r = in.read(b, n, size - n)) < 0) return; }
                JSONObject o;
                try { o = new JSONObject(new String(b, StandardCharsets.UTF_8)); } catch (JSONException e) { o = null; }
                a = o == null ? error(400, "demande") : join(o, socket.getInetAddress().getHostAddress());
            }
            byte[] body = a.body.toString().getBytes(StandardCharsets.UTF_8);
            out.write(("HTTP/1.1 " + a.code + " SignTower\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + body.length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n").getBytes(StandardCharsets.ISO_8859_1));
            out.write(body); out.flush();
        } catch (Exception e) { /* demande interrompue ou incompréhensible */ }
    }
    private static String line(InputStream in, int[] budget, long end) throws IOException {
        StringBuilder b = new StringBuilder(); int c;
        while ((c = in.read()) != '\n') { if (c < 0 || --budget[0] < 0 || now() > end) throw new IOException("demande incomplète"); if (c != '\r') b.append((char) c); }
        return b.toString();
    }

    private synchronized String nonce() {
        byte[] b = new byte[16]; random.nextBytes(b);
        String n = hex(b).toLowerCase(Locale.ROOT); nonces.put(n, now());
        for (Iterator<String> i = nonces.keySet().iterator(); nonces.size() > NONCES; ) { i.next(); i.remove(); }
        return n;
    }

    private synchronized boolean paused() { return now() < pausedUntil; }

    /** Une seule demande à la fois : deux serveurs ne peuvent pas prendre la même TV. */
    private synchronized Answer join(JSONObject o, String caller) throws JSONException {
        if (paired || closed) return error(409, "relie");
        if (now() < pausedUntil) return error(429, "attente");
        String nonce = o.optString("nonce"), code = o.optString("code"), key = o.optString("cle"), proof = o.optString("preuve");
        int port = o.optInt("port"); JSONArray list = o.optJSONArray("serveurs");
        if (list == null || list.length() > 20 || port < 1 || port > 65535 || !code.matches("[0-9A-F]{64}") || !key.matches("[0-9A-F]{64}")) return error(400, "demande");
        List<String> servers = new ArrayList<>();
        for (int i = 0; i < list.length(); i++) { String u = list.optString(i); if (!u.matches("https?://[^\\s/]+/?")) return error(400, "demande"); servers.add(u); }
        Long born = nonces.remove(nonce); // ne sert qu'une fois
        if (born == null || now() - born > FRESH) return error(410, "nonce");
        byte[] said = proof.getBytes(StandardCharsets.UTF_8), right = proof(pin, nonce, servers, port, code, key).getBytes(StandardCharsets.UTF_8);
        if (!MessageDigest.isEqual(said, right)) {
            Answer a = new Answer(403, new JSONObject().put("erreur", "pin").put("reste", --left));
            if (left == 0) { left = TRIES; pin = draw(); nonces.clear(); pausedUntil = now() + PAUSE; owner.pinChanged(); }
            return a;
        }
        servers.add("http://" + (caller.contains(":") ? "[" + caller.split("%")[0] + "]" : caller) + ":" + port);
        long end = now() + 26_000; // le serveur attend 30 secondes
        byte[] body = new JSONObject().put("code", code).toString().getBytes(StandardCharsets.UTF_8);
        for (String u : servers) {
            String root = Remote.address(u);
            if (root == null || now() > end) continue;
            try {
                Remote r = new Remote(root, null);
                String token = new JSONObject(new String(r.send(r.open("POST", "/api/screen/ajout", 4000), body, "application/json"), StandardCharsets.UTF_8)).getString("token");
                if (closed) return error(409, "relie"); // l'écran a quitté l'attente entre-temps
                owner.paired(root, token); paired = true;
                return new Answer(200, new JSONObject().put("serveur", root));
            } catch (Exception e) { /* adresse suivante */ }
        }
        return error(502, "serveur");
    }

    static String proof(String pin, String nonce, List<String> servers, int port, String code, String key) {
        StringBuilder all = new StringBuilder(); for (String s : servers) all.append(all.length() > 0 ? " " : "").append(s);
        try {
            Mac m = Mac.getInstance("HmacSHA256"); m.init(new SecretKeySpec(pin.getBytes(StandardCharsets.US_ASCII), "HmacSHA256"));
            return hex(m.doFinal(("SignTower ajout 1\n" + nonce + "\n" + all + "\n" + port + "\n" + code + "\n" + key).getBytes(StandardCharsets.UTF_8)));
        } catch (GeneralSecurityException e) { throw new IllegalStateException(e); }
    }
    private static String hex(byte[] b) {
        StringBuilder s = new StringBuilder(); for (byte x : b) s.append(Character.forDigit(x >> 4 & 15, 16)).append(Character.forDigit(x & 15, 16));
        return s.toString().toUpperCase(Locale.ROOT);
    }
}
