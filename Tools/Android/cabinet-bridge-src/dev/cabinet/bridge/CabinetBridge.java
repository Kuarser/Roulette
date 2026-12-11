package dev.cabinet.bridge;

import android.app.Activity;
import android.content.Context;
import android.hardware.display.DisplayManager;
import android.util.Log;
import android.view.Display;

import com.android.systemHelper.utils.UnityHelper;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.util.ArrayList;
import java.util.List;

import dev.cabinet.multiscreen.CabinetMonitor;
import dev.cabinet.multiscreen.ScreenRoles;

/**
 * cabinet-multiscreen 适配层：把库接到本工程。
 *
 * <p>职责只有三件：
 * <ol>
 *   <li>取 Activity（复用 AAR 里现成的 UnityHelper，不另建 JNI 桥）；</li>
 *   <li>拉取快照（C# 主动调用，不用 UnitySendMessage——它对空串静默丢弃）；</li>
 *   <li>把 Listener 的三个回调归一成一个 dirty 标记。</li>
 * </ol>
 *
 * <p>port 不对外暴露：C# 无法构造 android.view.Display，只能由本类内部自取。
 *
 * <p>EDID 配对依据 Display.getName() 与 /sys/class/drm 下连接器目录名：
 * port 通道在本机恒为 -1（DisplayAddress 不在公开 SDK），getName 是唯一可用的关联线索。
 */
public final class CabinetBridge implements CabinetMonitor.Listener {

    private static final String TAG = "CabinetBridge";
    private static final String DRM_ROOT = "/sys/class/drm";

    private static final String S_OK = "ok";
    private static final String S_READ_FAIL = "readFail";
    private static final String S_NO_EDID = "noEdid";
    private static final String S_PAIR_MISS = "pairMiss";

    private static CabinetBridge INSTANCE;
    private static CabinetMonitor monitor;
    private static boolean dirty;
    private static String rolesJson;
    private static String lastSnapshot;

    private CabinetBridge() {}

    /** 幂等启动。返回 false 表示本机不可用（Activity 取不到）。 */
    public static boolean start(String json) {
        rolesJson = json;
        if (INSTANCE != null) {
            // 已在运行：仅换配置并强制重算
            dirty = true;
            lastSnapshot = null;
            return true;
        }
        Activity activity = UnityHelper.getActivity();
        if (activity == null) {
            Log.e(TAG, "start aborted: UnityHelper.getActivity() returned null");
            return false;
        }
        INSTANCE = new CabinetBridge();
        monitor = new CabinetMonitor(activity, INSTANCE);
        monitor.start();
        dirty = true;
        lastSnapshot = null;
        Log.d(TAG, "started");
        return true;
    }

    public static void stop() {
        if (monitor != null) {
            monitor.stop();
            monitor = null;
        }
        INSTANCE = null;
        lastSnapshot = null;
        Log.d(TAG, "stopped");
    }

    public static boolean isDirty() {
        return dirty;
    }

    /** 有变化才重算；无变化直接返回上次结果。失败返回 null。 */
    public static String snapshot() {
        Activity activity = UnityHelper.getActivity();
        if (activity == null) {
            Log.e(TAG, "snapshot aborted: activity is null");
            return null;
        }
        if (!dirty && lastSnapshot != null) {
            return lastSnapshot;
        }
        try {
            lastSnapshot = buildSnapshot(activity).toString();
            dirty = false;
            Log.d(TAG, "snapshot " + lastSnapshot);
            return lastSnapshot;
        } catch (Throwable t) {
            Log.e(TAG, "snapshot failed", t);
            return null;
        }
    }

    private static JSONObject buildSnapshot(Activity activity) throws Exception {
        DisplayManager dm = (DisplayManager) activity.getSystemService(Context.DISPLAY_SERVICE);
        Display[] displays = dm.getDisplays();
        List<EdidEntry> scanned = scanDrmEdids();

        JSONArray items = new JSONArray();
        String[] fingerprints = new String[displays.length];
        int[] ids = new int[displays.length];
        boolean allPaired = true;
        boolean anyBadEdid = false;

        for (int i = 0; i < displays.length; i++) {
            Display d = displays[i];
            ids[i] = d.getDisplayId();
            String name = d.getName();

            JSONObject item = new JSONObject();
            item.put("displayId", ids[i]);
            item.put("name", name == null ? JSONObject.NULL : name);
            item.put("port", CabinetMonitor.port(d));

            String path = matchEdidPath(name, scanned);
            if (path == null) {
                item.put("edidPath", JSONObject.NULL);
                item.put("edid", JSONObject.NULL);
                item.put("state", S_PAIR_MISS);
                allPaired = false;
            } else {
                String fp = CabinetMonitor.edid(path);
                item.put("edidPath", path);
                if (fp == null) {
                    item.put("edid", JSONObject.NULL);
                    item.put("state", S_READ_FAIL);
                    anyBadEdid = true;
                } else if (fp.isEmpty()) {
                    item.put("edid", "");
                    item.put("state", S_NO_EDID);
                    anyBadEdid = true;
                } else {
                    item.put("edid", fp);
                    item.put("state", S_OK);
                    fingerprints[i] = fp;
                }
            }
            items.put(item);
        }

        // 扫描到的全部 EDID 一并回传，配对失败时供人工核对
        JSONArray scannedJson = new JSONArray();
        for (EdidEntry e : scanned) {
            JSONObject o = new JSONObject();
            o.put("connector", e.connector);
            o.put("path", e.path);
            scannedJson.put(o);
        }

        JSONObject root = new JSONObject();
        root.put("displaysCount", displays.length);
        root.put("displays", items);
        root.put("edidsScanned", scannedJson);

        JSONArray resolved = null;
        String reason = null;
        if (!allPaired) {
            reason = "PAIR_MISS";
        } else if (anyBadEdid) {
            reason = "NO_EDID";
        } else {
            try {
                ScreenRoles.Screen[] profile = parseRoles();
                // resolve 在长度不等时会抛 IllegalArgumentException，先自己挡掉
                if (profile.length != displays.length) {
                    reason = "BAD_CONFIG";
                } else {
                    ScreenRoles.Screen[] connected = new ScreenRoles.Screen[displays.length];
                    for (int i = 0; i < displays.length; i++) {
                        connected[i] = new ScreenRoles.Screen(-1, fingerprints[i]);
                    }
                    int[] r = ScreenRoles.resolve(profile, connected, ids);
                    if (r == null) {
                        reason = "MISSING";
                    } else {
                        resolved = new JSONArray();
                        for (int v : r) {
                            resolved.put(v);
                        }
                    }
                }
            } catch (IllegalArgumentException bad) {
                reason = "BAD_CONFIG";
                Log.e(TAG, "resolve rejected config", bad);
            }
        }

        root.put("resolved", resolved == null ? JSONObject.NULL : resolved);
        root.put("reason", reason == null ? JSONObject.NULL : reason);
        return root;
    }

    private static ScreenRoles.Screen[] parseRoles() throws Exception {
        if (rolesJson == null) {
            return new ScreenRoles.Screen[0];
        }
        JSONArray arr = new JSONObject(rolesJson).getJSONArray("roles");
        ScreenRoles.Screen[] out = new ScreenRoles.Screen[arr.length()];
        for (int i = 0; i < arr.length(); i++) {
            JSONObject role = arr.getJSONObject(i);
            // port 固定 -1：本机 port 通道不可用，角色表只允许按 EDID 指纹匹配
            out[i] = new ScreenRoles.Screen(-1, role.getString("fingerprint"));
        }
        return out;
    }

    /**
     * 枚举 /sys/class/drm 下带 edid 文件的连接器目录。
     * 目录名形如 card0-HDMI-A-1，取第一个 '-' 之后的部分作为连接器名。
     */
    private static List<EdidEntry> scanDrmEdids() {
        List<EdidEntry> out = new ArrayList<>();
        File[] dirs = new File(DRM_ROOT).listFiles();
        if (dirs == null) {
            Log.e(TAG, "cannot list " + DRM_ROOT);
            return out;
        }
        for (File dir : dirs) {
            String n = dir.getName();
            int dash = n.indexOf('-');
            if (dash < 0) {
                continue; // card0 这类无连接器目录
            }
            File edid = new File(dir, "edid");
            if (!edid.isFile()) {
                continue;
            }
            out.add(new EdidEntry(edid.getAbsolutePath(), normalize(n.substring(dash + 1))));
        }
        return out;
    }

    private static String matchEdidPath(String displayName, List<EdidEntry> entries) {
        String key = normalize(displayName);
        if (key.isEmpty()) {
            return null;
        }
        for (EdidEntry e : entries) {
            if (e.connector.equals(key)) {
                return e.path;
            }
        }
        for (EdidEntry e : entries) {
            if (!e.connector.isEmpty() && (e.connector.contains(key) || key.contains(e.connector))) {
                return e.path;
            }
        }
        return null;
    }

    /** 去掉分隔符并转大写，让 "HDMI-A-1" 与 "HDMI-A-1" / "HDMI1" 尽量可比。 */
    private static String normalize(String s) {
        if (s == null) {
            return "";
        }
        StringBuilder b = new StringBuilder(s.length());
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            if (Character.isLetterOrDigit(c)) {
                b.append(Character.toUpperCase(c));
            }
        }
        return b.toString();
    }

    private static final class EdidEntry {
        final String path;
        final String connector;

        EdidEntry(String path, String connector) {
            this.path = path;
            this.connector = connector;
        }
    }

    // Listener 的三个抽象方法必须全部实现。
    // 回调注册在主 Looper 上，未捕获异常会直接崩进程，因此每个都兜住。
    @Override
    public void displayRemoved(int id) {
        try {
            dirty = true;
            Log.d(TAG, "displayRemoved id=" + id);
        } catch (Throwable t) {
            Log.e(TAG, "displayRemoved failed", t);
        }
    }

    @Override
    public void inputChanged(int id) {
        try {
            dirty = true;
            Log.d(TAG, "inputChanged id=" + id);
        } catch (Throwable t) {
            Log.e(TAG, "inputChanged failed", t);
        }
    }

    @Override
    public void reconcile() {
        try {
            dirty = true;
            Log.d(TAG, "reconcile");
        } catch (Throwable t) {
            Log.e(TAG, "reconcile failed", t);
        }
    }
}
