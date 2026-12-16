package xyz.ideax.sandbox.plugin.roulette;

import android.app.Activity;
import android.app.AlertDialog;
import android.app.Presentation;
import android.content.Context;
import android.content.DialogInterface;
import android.content.SharedPreferences;
import android.hardware.display.DisplayManager;
import android.view.Display;
import android.view.Gravity;
import android.view.WindowManager;
import android.widget.TextView;
import dev.cabinet.multiscreen.CabinetMonitor;
import dev.cabinet.multiscreen.ScreenRoles;
import java.util.Arrays;

/** Cabinet-specific wiring and operator calibration. Roles are main, upper, deck, in that order. */
final class RouletteScreenProfile {
    private static final String MAIN = "daff1cccfe72b18a20b7c5dbb7e2d87426a3f9d5cadc21294ae3f92bb6ea5c88";
    private static final String UPPER = "a2bbf705c86863b04c1dafa4f5b200e84ecc7fb26ef881eef0b7ef6755a5d88b";
    // Port order: 0 = internal panel (DSI), 1 = topper (HDMI), 2 = iDeck (DP). Must match Display address port.
    private static final String[] CONNECTORS = {"DSI-1","HDMI-A-1","DP-1"};
    private static final String BACKUP = "screen-profile.txt";
    final Activity activity;
    private final SharedPreferences prefs;
    private final DisplayManager manager;
    private AlertDialog prompt;
    private final Presentation[] labels = new Presentation[2];
    private String shownFor;
    private boolean calibrationStarted;

    RouletteScreenProfile(Activity activity) {
        this.activity = activity;
        prefs = activity.getSharedPreferences("cabinet-screen-profile", Context.MODE_PRIVATE);
        manager = (DisplayManager)activity.getSystemService(Context.DISPLAY_SERVICE);
    }
    private static final class Scan {
        final Display[] screens = new Display[3];
        final int[] ids = new int[3];
        final ScreenRoles.Screen[] identities = new ScreenRoles.Screen[3];
        String key() {
            return Arrays.toString(ids) + identities[0].fingerprint + "/" + identities[1].fingerprint + "/" + identities[2].fingerprint;
        }
    }
    private Scan scan() {
        Scan scan = new Scan();
        for (Display d : manager.getDisplays()) {
            int port = CabinetMonitor.port(d);
            if (port < 0 || port >= 3 || !d.isValid()) continue;
            if (scan.screens[port] != null) return null;
            scan.screens[port] = d;
            scan.ids[port] = d.getDisplayId();
        }
        if (scan.ids[0] != Display.DEFAULT_DISPLAY) return null;
        for (int p=0; p<3; p++) {
            if (scan.screens[p] == null) {
                android.util.Log.i("RouletteScreenProfile", "scan missing display for port " + p);
                return null;
            }
            String hash = CabinetMonitor.edid("/sys/class/drm/card0-" + CONNECTORS[p] + "/edid");
            if (hash == null) {
                android.util.Log.i("RouletteScreenProfile", "scan unreadable EDID port=" + p + " connector=" + CONNECTORS[p]);
                return null;
            }
            // 只有内部面板（port0，DSI）没有 EDID；外接 topper/iDeck 必须读到 EDID 才可唯一识别。
            if (hash.isEmpty() && p != 0) {
                android.util.Log.i("RouletteScreenProfile", "scan empty EDID port=" + p + " connector=" + CONNECTORS[p]);
                return null;
            }
            scan.identities[p] = new ScreenRoles.Screen(p, hash);
        }
        android.util.Log.i("RouletteScreenProfile", "scan ids=" + Arrays.toString(scan.ids) +
            " edid=" + shortHash(scan.identities[0].fingerprint) + "," +
            shortHash(scan.identities[1].fingerprint) + "," + shortHash(scan.identities[2].fingerprint));
        return scan;
    }
    int[] routes(final Runnable retry) {
        final Scan s = scan();
        if (s == null) {
            android.util.Log.i("RouletteScreenProfile", "scan unavailable (waiting for displays/EDID)");
            clear();
            return null;
        }
        String[] defaults = {MAIN, UPPER, ""};
        int[] ports = {0, 2, 1};
        ScreenRoles.Screen[] profile = new ScreenRoles.Screen[3];
        for (int i=0; i<3; i++)
            profile[i] = new ScreenRoles.Screen(prefs.getInt("port"+i,ports[i]),prefs.getString("edid"+i,defaults[i]));
        int[] ids = ScreenRoles.resolve(profile, s.identities, s.ids);
        if (ids == null) {
            ScreenRoles.Screen[] backup = readBackup();
            if (backup != null) {
                int[] restored = ScreenRoles.resolve(backup, s.identities, s.ids);
                if (restored != null && restored[0] == Display.DEFAULT_DISPLAY) {
                    ids = restored;
                    persist(backup, new int[]{backup[0].port, backup[1].port, backup[2].port});
                    android.util.Log.i("RouletteScreenProfile", "profile restored from backup");
                }
            }
        }
        android.util.Log.i("RouletteScreenProfile", "routes ids=" + Arrays.toString(s.ids) +
            " ports=" + s.identities[0].port + "," + s.identities[1].port + "," + s.identities[2].port +
            " edid=" + shortHash(s.identities[0].fingerprint) + "," + shortHash(s.identities[1].fingerprint) + "," + shortHash(s.identities[2].fingerprint) +
            " profile=" + shortHash(profile[0].fingerprint) + "," + shortHash(profile[1].fingerprint) + "," + shortHash(profile[2].fingerprint) +
            " resolved=" + (ids == null ? "null" : Arrays.toString(ids)));
        if (ids != null && ids[0] == Display.DEFAULT_DISPLAY) {
            clear();
            return new int[]{ids[1],ids[2]};
        }
        if (!s.key().equals(shownFor)) {
            clear();
            shownFor = s.key();
            prompt = new AlertDialog.Builder(activity).setTitle("三屏接线需要核对")
                .setMessage("请先确认此对话框在中间主屏。若主屏位置错误，请恢复主屏接线。若已更换屏幕，可标记两个副屏并重新校准。")
                .setPositiveButton("主屏正确，标记副屏", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) { mark(s, retry); }
                })
                .setNegativeButton("等待恢复接线", null).show();
        }
        return null;
    }
    private void mark(final Scan s, final Runnable retry) {
        Scan now = scan();
        if (now == null || !now.key().equals(s.key())) { clear(); retry.run(); return; }
        try {
            for (int i=0; i<2; i++) {
                Presentation label = new Presentation(activity,s.screens[i+1]);
                labels[i] = label;
                TextView text = new TextView(label.getContext());
                text.setText("屏幕 " + (i+1));
                text.setTextSize(80);
                text.setTextColor(-1);
                text.setBackgroundColor(0xff202020);
                text.setGravity(Gravity.CENTER);
                label.setContentView(text);
                label.show();
            }
            calibrationStarted = true;
            prompt = new AlertDialog.Builder(activity).setTitle("后方顶屏现在显示哪个编号？")
                .setItems(new String[]{"屏幕 1","屏幕 2"}, new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int index) { save(s, index+1, retry); }
                })
                .setNegativeButton("取消", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface d, int w) { clear(); }
                })
                .setOnCancelListener(new DialogInterface.OnCancelListener() {
                    @Override public void onCancel(DialogInterface d) { clear(); }
                }).show();
        } catch (WindowManager.InvalidDisplayException | WindowManager.BadTokenException lost) {
            clear(); retry.run();
        }
    }
    private void save(Scan old,int upper,Runnable retry) {
        Scan now = scan();
        if (calibrationStarted && now != null && now.key().equals(old.key())) {
            int[] ports = {0,upper,3-upper};
            ScreenRoles.Screen[] chosen = {now.identities[0],now.identities[upper],now.identities[3-upper]};
            if (ScreenRoles.resolve(chosen,now.identities,now.ids) != null) {
                // commit() 同步落盘，避免校准后立刻重启时只写了一半导致丢配置。
                boolean ok = persist(chosen, ports);
                android.util.Log.i("RouletteScreenProfile", "calibration saved ok=" + ok +
                    " upper=" + upper + " ports=" + Arrays.toString(ports) +
                    " edid=" + chosen[0].fingerprint + "," + chosen[1].fingerprint + "," + chosen[2].fingerprint);
            } else {
                android.widget.Toast.makeText(activity,"屏幕标识重复，请恢复已确认的接线。",android.widget.Toast.LENGTH_LONG).show();
            }
        }
        clear(); retry.run();
    }
    private boolean persist(ScreenRoles.Screen[] chosen, int[] ports) {
        SharedPreferences.Editor editor = prefs.edit();
        for (int i=0; i<3; i++) editor.putInt("port"+i,ports[i]).putString("edid"+i,chosen[i].fingerprint);
        // 同步写入，确保校准后立刻重启/断电也不会丢。
        boolean ok = editor.commit();
        writeBackup(chosen);
        return ok;
    }

    private void writeBackup(ScreenRoles.Screen[] chosen) {
        try {
            java.io.File dir = activity.getExternalFilesDir(null);
            if (dir == null) return;
            if (!dir.exists() && !dir.mkdirs()) return;
            java.io.File file = new java.io.File(dir, BACKUP);
            StringBuilder sb = new StringBuilder();
            for (int i=0; i<3; i++) {
                sb.append("port").append(i).append('=').append(chosen[i].port).append('\n');
                sb.append("edid").append(i).append('=').append(chosen[i].fingerprint).append('\n');
            }
            java.io.FileOutputStream out = new java.io.FileOutputStream(file);
            try { out.write(sb.toString().getBytes("UTF-8")); } finally { out.close(); }
            android.util.Log.i("RouletteScreenProfile", "backup written " + file + " ports=" +
                chosen[0].port + "," + chosen[1].port + "," + chosen[2].port);
        } catch (Exception e) {
            android.util.Log.w("RouletteScreenProfile", "backup write failed", e);
        }
    }

    private ScreenRoles.Screen[] readBackup() {
        try {
            java.io.File dir = activity.getExternalFilesDir(null);
            if (dir == null) return null;
            java.io.File file = new java.io.File(dir, BACKUP);
            if (!file.exists()) return null;
            java.io.BufferedReader reader = new java.io.BufferedReader(new java.io.InputStreamReader(
                new java.io.FileInputStream(file), "UTF-8"));
            int[] ports = new int[3];
            String[] edids = new String[3];
            int seenPorts = 0, seenEdids = 0;
            try {
                String line;
                while ((line = reader.readLine()) != null) {
                    int eq = line.indexOf('=');
                    if (eq <= 0) continue;
                    String key = line.substring(0, eq).trim();
                    String value = line.substring(eq + 1).trim();
                    if (key.startsWith("port") && key.length() == 5) {
                        int i = key.charAt(4) - '0';
                        if (i >= 0 && i < 3) { ports[i] = Integer.parseInt(value); seenPorts++; }
                    } else if (key.startsWith("edid") && key.length() == 5) {
                        int i = key.charAt(4) - '0';
                        if (i >= 0 && i < 3) { edids[i] = value; seenEdids++; }
                    }
                }
            } finally { reader.close(); }
            if (seenPorts != 3 || seenEdids != 3) return null;
            ScreenRoles.Screen[] result = new ScreenRoles.Screen[3];
            for (int i=0; i<3; i++) result[i] = new ScreenRoles.Screen(ports[i], edids[i]);
            return result;
        } catch (Exception e) {
            android.util.Log.w("RouletteScreenProfile", "backup read failed", e);
            return null;
        }
    }

    private static String shortHash(String hash) {
        if (hash == null) return "null";
        if (hash.isEmpty()) return "<empty>";
        return hash.length() <= 8 ? hash : hash.substring(0, 8);
    }

    void clear() {
        calibrationStarted = false;
        shownFor = null;
        if (prompt != null) { prompt.dismiss(); prompt = null; }
        for (int i=0;i<labels.length;i++) if (labels[i]!=null) { labels[i].dismiss(); labels[i]=null; }
    }
}
