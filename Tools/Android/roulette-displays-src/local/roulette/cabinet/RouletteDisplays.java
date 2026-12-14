package local.roulette.cabinet;

import android.app.Activity;
import android.app.Presentation;
import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.graphics.PixelFormat;
import android.graphics.drawable.ColorDrawable;
import android.hardware.display.DisplayManager;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;
import android.view.Display;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowManager;

import com.unity3d.player.UnityPlayer;

import java.util.Arrays;
import java.util.Comparator;

import dev.cabinet.multiscreen.CabinetMonitor;

/**
 * 机柜三屏原生输出桥。
 *
 * 背景：Unity 在 Android 上只调 Display.displays[i].Activate() 不足以把独立画面送到副屏，
 * 系统只会把主屏画面镜像过去（副屏上看到的是主屏元素，没有任何副屏 UI）。副屏必须由
 * android.app.Presentation 自己开窗口，再用 UnityPlayer.displayChanged(slot, surface)
 * 把该窗口的 Surface 挂成 Unity 的第 slot 号显示输出。
 *
 * slot 约定与 Unity 侧 canvas.targetDisplay 严格一致（按机柜实机接线）：
 *   slot 1 = 主游戏屏（original 台面） → Unity display 1
 *   slot 2 = iDeck                      → Unity display 2
 * 第一块屏（topper，Unity display 0）就是 Activity 主窗口本身，不需要 Presentation。
 *
 * 屏幕身份：默认按 displayId 升序取前两块副屏（第一块副屏＝第二屏＝主游戏，第二块＝第三屏＝iDeck），
 * 这与实机实测的可见顺序一致；需要钉死接线时，在 SharedPreferences「cabinet-displays」里写
 * slot1_port / slot2_port 两个 int 覆盖。
 */
public final class RouletteDisplays implements CabinetMonitor.Listener {
    private static final String TAG = "RouletteDisplays";
    private static final String PREFS = "cabinet-displays";

    /** 端口覆盖值 -1 表示不按端口认屏，退回按 displayId 排序。 */
    private static final int PORT_UNSET = -1;

    private static RouletteDisplays instance;

    private final Activity activity;
    private final DisplayManager manager;
    private final UnityPlayer player;
    private final CabinetMonitor monitor;
    private final SharedPreferences prefs;
    private final Output[] outputs = new Output[2];
    private boolean started;

    private RouletteDisplays(Activity host, UnityPlayer unity) {
        activity = host;
        player = unity;
        prefs = host.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        monitor = new CabinetMonitor(host, this);
        manager = (DisplayManager) host.getSystemService(Context.DISPLAY_SERVICE);
    }

    /** Unity 侧在 Start 里调用一次。重复调用是幂等的，会先拆掉旧挂接。 */
    public static void bind() {
        final Activity host = UnityPlayer.currentActivity;
        if (host == null) {
            Log.e(TAG, "当前 Activity 为空，跳过三屏挂接");
            return;
        }
        host.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                if (instance != null) instance.close();
                UnityPlayer unity = find(host.getWindow().getDecorView());
                if (unity == null) {
                    Log.e(TAG, "decorView 里找不到 UnityPlayer，跳过三屏挂接");
                    return;
                }
                instance = new RouletteDisplays(host, unity);
                instance.resume();
            }
        });
    }

    /** Unity 侧销毁时调用，两个 Surface 先摘掉再 dismiss。 */
    public static void unbind() {
        new Handler(Looper.getMainLooper()).post(new Runnable() {
            @Override
            public void run() {
                if (instance != null) instance.close();
                instance = null;
            }
        });
    }

    /** 当前是否已挂上 iDeck（slot 2）输出，供 Unity 侧打日志判断。 */
    public static boolean deckAttached() {
        RouletteDisplays current = instance;
        return current != null && current.outputs[1] != null && current.outputs[1].isShowing();
    }

    private static UnityPlayer find(View view) {
        if (view instanceof UnityPlayer) return (UnityPlayer) view;
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++) {
                UnityPlayer found = find(group.getChildAt(i));
                if (found != null) return found;
            }
        }
        return null;
    }

    private void resume() {
        started = true;
        monitor.start();
        reconcile();
    }

    private void close() {
        started = false;
        monitor.stop();
        for (int i = 0; i < outputs.length; i++) detach(i);
    }

    private void detach(int i) {
        Output old = outputs[i];
        if (old == null) return;
        outputs[i] = null;
        // 顺序不能反：先摘 Unity 的 Surface，再关窗口。
        player.displayChanged(i + 1, null);
        old.dismiss();
    }

    // ---------------------------------------------------------------- 路由

    @Override
    public void reconcile() {
        if (!started) return;
        Display[] presentation = manager.getDisplays(
                DisplayManager.DISPLAY_CATEGORY_PRESENTATION);
        // 不用 Comparator.comparingInt(Display::getDisplayId)：-bootclasspath android.jar
        // 下 LambdaMetafactory 不可见，lambda/方法引用编译不过。匿名类等价且不依赖脱糖。
        Arrays.sort(presentation, new Comparator<Display>() {
            @Override
            public int compare(Display left, Display right) {
                return Integer.compare(left.getDisplayId(), right.getDisplayId());
            }
        });
        Display[] targets = resolveTargets(presentation);
        for (int i = 0; i < outputs.length; i++) {
            Display next = targets[i];
            Output old = outputs[i];
            if (old != null && next != null && old.isShowing()
                    && old.getDisplay().getDisplayId() == next.getDisplayId()) continue;
            detach(i);
            if (next == null) continue;
            outputs[i] = new Output(next, i + 1);
            try {
                outputs[i].show();
            } catch (WindowManager.InvalidDisplayException removed) {
                // 副屏在弹窗过程中被拔掉：留空并让监听器稍后重试。
                outputs[i] = null;
                monitor.refreshAfter(350);
            }
        }
    }

    private Display[] resolveTargets(Display[] presentation) {
        int slot1Port = prefs.getInt("slot1_port", PORT_UNSET);
        int slot2Port = prefs.getInt("slot2_port", PORT_UNSET);
        Display slot1 = slot1Port >= 0 ? byPort(slot1Port) : null;
        Display slot2 = slot2Port >= 0 ? byPort(slot2Port) : null;
        if (slot1 != null && slot2 != null
                && slot1.getDisplayId() != slot2.getDisplayId()
                && slot1.getDisplayId() != Display.DEFAULT_DISPLAY
                && slot2.getDisplayId() != Display.DEFAULT_DISPLAY) {
            Log.i(TAG, "按端口路由 主游戏屏=display" + slot1.getDisplayId() + "(port " + slot1Port
                    + ") iDeck=display" + slot2.getDisplayId() + "(port " + slot2Port + ")");
            return new Display[]{slot1, slot2};
        }
        // 按 displayId 升序：第一块副屏＝第二屏＝主游戏，第二块＝第三屏＝iDeck。
        Display fallback1 = presentation.length > 0 ? presentation[0] : null;
        Display fallback2 = presentation.length > 1 ? presentation[1] : null;
        Log.i(TAG, "按 displayId 排序路由 主游戏屏=display" + idOf(fallback1)
                + " iDeck=display" + idOf(fallback2)
                + "（要钉死接线可写 prefs slot1_port / slot2_port）");
        return new Display[]{fallback1, fallback2};
    }

    private Display byPort(int port) {
        for (Display display : manager.getDisplays()) {
            if (!display.isValid()) continue;
            if (CabinetMonitor.port(display) == port) return display;
        }
        return null;
    }

    private static String idOf(Display display) {
        return display == null ? "无" : Integer.toString(display.getDisplayId());
    }

    // ---------------------------------------------------------------- 监听

    @Override
    public void displayRemoved(int displayId) {
        for (int i = 0; i < outputs.length; i++) {
            if (outputs[i] != null && outputs[i].getDisplay().getDisplayId() == displayId) detach(i);
        }
    }

    /** 触摸仍走既有 USB 通道（SandboxPlugin 独占 HID），这里不参与输入分发。 */
    @Override
    public void inputChanged(int deviceId) {
    }

    /**
     * 供 Unity 侧诊断：一行看清两个 slot 各挂在哪块 display、是否在显示。
     * slot 为「无」= Presentation 没建起来；有 id 但「未显示」= 窗口被系统拒绝或已被 dismiss。
     */
    public static String status() {
        RouletteDisplays current = instance;
        if (current == null) return "未绑定";
        StringBuilder text = new StringBuilder("slot1=");
        appendOutput(text, current.outputs[0]);
        text.append(" slot2=");
        appendOutput(text, current.outputs[1]);
        return text.toString();
    }

    private static void appendOutput(StringBuilder text, Output output) {
        if (output == null) {
            text.append("无");
            return;
        }
        Display display = output.getDisplay();
        text.append(display == null ? "?" : Integer.toString(display.getDisplayId()));
        text.append(output.isShowing() ? "/显示中" : "/未显示");
    }

    // ---------------------------------------------------------------- 输出

    private final class Output extends Presentation implements SurfaceHolder.Callback {
        private final int slot;

        Output(Display screen, int slot) {
            super(activity, screen);
            this.slot = slot;
        }

        @Override
        protected void onCreate(Bundle state) {
            super.onCreate(state);
            getWindow().addFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN
                    | WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE);
            getWindow().setBackgroundDrawable(new ColorDrawable(Color.BLACK));
            getWindow().setFormat(PixelFormat.OPAQUE);
            // 两块副屏都可能需要触摸（主游戏下注面 / iDeck 按键），这里不加 NOT_TOUCHABLE。
            SurfaceView surface = new SurfaceView(getContext());
            surface.getHolder().addCallback(this);
            setContentView(surface);
        }

        @Override
        public void surfaceCreated(SurfaceHolder holder) {
        }

        @Override
        public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {
            if (!started || outputs[slot - 1] != this) return;
            boolean attached = player.displayChanged(slot, holder.getSurface());
            Log.i(TAG, "slot=" + slot + " display=" + getDisplay().getDisplayId()
                    + " buffer=" + width + "x" + height + " attached=" + attached);
        }

        @Override
        public void surfaceDestroyed(SurfaceHolder holder) {
            if (outputs[slot - 1] == this) player.displayChanged(slot, null);
        }
    }
}
