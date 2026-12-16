package xyz.ideax.sandbox.plugin.roulette;

import android.view.InputDevice;
import dev.cabinet.multiscreen.CabinetMonitor;
import dev.cabinet.multiscreen.ScreenRoles;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.Surface;
import android.view.View;
import android.util.Log;
import android.os.Build;
import com.unity3d.player.UnityPlayer;
import xyz.ideax.sandbox.plugin.SandboxServiceInterface;

public final class RouletteActivity extends SandboxServiceInterface {
    private volatile String cabinetMenuReceiver;
    public void setCabinetMenuReceiver(String receiver) { cabinetMenuReceiver = receiver; }

    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        InputDevice device = event.getDevice();
        String receiver = cabinetMenuReceiver;
        if (receiver != null && !receiver.isEmpty() && device != null &&
                "adc-keys".equals(device.getName()) && event.getKeyCode() == KeyEvent.KEYCODE_MENU) {
            if (event.getAction() == KeyEvent.ACTION_DOWN && event.getRepeatCount() == 0)
                UnityPlayer.UnitySendMessage(receiver, "ReceiveCabinetSet", "");
            return true;
        }
        return super.dispatchKeyEvent(event);
    }
    /** Trusted in-process cabinet owner. Credit changes and payout completion belong to
     * the platform. Receipt queries must survive a process restart. Submit is idempotent
     * for the same board and token; result 0=pending/unknown, 1=completed, 2=rejected,
     * 3=definitively never submitted (safe to submit the same token). */
    public interface CabinetOwner {
        void submit(String board, String token, String operation, long amount, String revision);
        int receipt(String board, String token);
    }
    private static volatile CabinetOwner cabinetOwner;

    public static void setCabinetOwner(CabinetOwner owner) { cabinetOwner = owner; }
    public boolean hasCabinetOwner() { return cabinetOwner != null; }

    public void submitCabinetAction(String board, String token, String operation, long amount, String revision) {
        CabinetOwner owner = cabinetOwner;
        if (owner != null) owner.submit(board, token, operation, amount, revision);
    }
    public int cabinetActionReceipt(String board, String token) {
        CabinetOwner owner = cabinetOwner;
        return owner == null ? 0 : owner.receipt(board, token);
    }

    private int lastHelloWords = -1;

    @Override public String sandboxRead() {
        String json = super.sandboxRead();
        if (json == null || json.isEmpty()) return json;
        try {
            org.json.JSONObject packet = new org.json.JSONObject(json);
            if (packet.optInt("cmd") == 20100 && packet.optInt("source") == 2
                    && packet.optInt("target") == 1) {
                org.json.JSONArray data = packet.optJSONArray("data");
                int words = data == null ? 0 : data.length();
                if (words != lastHelloWords) {
                    Log.i("RouletteSBox", "20100 reply words=" + words + " expected=14");
                    lastHelloWords = words;
                }
            }
        } catch (org.json.JSONException ignored) {
            // The managed SDK still receives the original packet for validation.
        }
        return json;
    }

    private MotionEvent activeMainTouch;
    void cancelMainTouch() {
        if (activeMainTouch == null) return;
        activeMainTouch.setAction(MotionEvent.ACTION_CANCEL);
        super.dispatchTouchEvent(activeMainTouch);
        activeMainTouch.recycle();
        activeMainTouch = null;
    }
    private void rememberMainTouch(MotionEvent event) {
        if (activeMainTouch!=null) activeMainTouch.recycle();
        int action=event.getActionMasked();
        activeMainTouch = action==MotionEvent.ACTION_UP || action==MotionEvent.ACTION_CANCEL
            ? null : MotionEvent.obtain(event);
    }

    private static final ScreenRoles.Touch[] controllers = {
        new ScreenRoles.Touch(0x222a,1,null), new ScreenRoles.Touch(0x0914,0x1000,null),
        new ScreenRoles.Touch(0x0596,0x0502,null)
    };

    // 本机 iDeck 的触摸板是串口 MicroTouch（0030:0000），不在原三款 USB deck 控制器列表里。
    // 之前它被当成未知触摸设备（role=-1）在 dispatchTouchEvent 里直接吞掉，导致 iDeck 屏点击完全无响应。
    private static boolean isMicroTouchDeck(InputDevice device) {
        return device != null && device.getVendorId() == 0x0030 && device.getProductId() == 0x0000;
    }
    private static int touchRole(InputDevice device) {
        if (device == null || !RouletteDisplays.routesReady()) return -1;
        if (isMicroTouchDeck(device)) return 1;
        int role = CabinetMonitor.touchRole(controllers,device.getId());
        if (role > 0) {
            // Both supported deck models occupy the same cabinet role.
            for (int id : InputDevice.getDeviceIds()) {
                InputDevice other=InputDevice.getDevice(id);
                if (other==null || other.isVirtual() || id==device.getId() || !other.supportsSource(InputDevice.SOURCE_TOUCHSCREEN)) continue;
                for (int i=1;i<controllers.length;i++)
                    if (other.getVendorId()==controllers[i].vendor && other.getProductId()==controllers[i].product) return -1;
            }
        }
        return role;
    }

    @Override protected void onPause() { RouletteDisplays.activityPaused(); super.onPause(); }
    @Override protected void onResume() { super.onResume(); RouletteDisplays.activityResumed(); }

    private static boolean isCabinetTouchMouse(MotionEvent event) {
        InputDevice device = event.getDevice();
        if (device == null || device.isVirtual() || !event.isFromSource(InputDevice.SOURCE_MOUSE) ||
            device.getVendorId() != controllers[0].vendor || device.getProductId() != controllers[0].product)
            return false;
        for (int id : InputDevice.getDeviceIds()) {
            InputDevice touch = InputDevice.getDevice(id);
            if (touch != null && !touch.isVirtual() && touch.supportsSource(InputDevice.SOURCE_TOUCHSCREEN) &&
                touch.getVendorId() == device.getVendorId() && touch.getProductId() == device.getProductId())
                return true;
        }
        return false;
    }
    @Override public boolean dispatchGenericMotionEvent(MotionEvent event) {
        if ("rk3576_sbox".equals(Build.DEVICE) && isCabinetTouchMouse(event)) return true;
        return super.dispatchGenericMotionEvent(event);
    }
    // 主屏面板是 90° 竖装 + 显示设备 rotation=0，ILITEK 触摸的轴相对游戏画面旋转了 90°。
    // 实测四角（Unity 左下原点）：期望 (0,1080)/(0,0)/(1920,1080)/(1920,0) 对应的真实触摸
    // 分别是 (1920,1080)/(0,1080)/(1920,0)/(0,0)。换算到 Android 左上原点：
    //   x' = W * (y / H),  y' = H * (1 - x / W)
    private MotionEvent rotateMainTouch(MotionEvent event) {
        android.view.View decor = getWindow().getDecorView();
        int w = decor.getWidth();
        int h = decor.getHeight();
        if (w <= 0 || h <= 0) return event;
        int count = event.getPointerCount();
        MotionEvent.PointerProperties[] properties = new MotionEvent.PointerProperties[count];
        MotionEvent.PointerCoords[] coords = new MotionEvent.PointerCoords[count];
        for (int i = 0; i < count; i++) {
            properties[i] = new MotionEvent.PointerProperties();
            event.getPointerProperties(i, properties[i]);
            coords[i] = new MotionEvent.PointerCoords();
            event.getPointerCoords(i, coords[i]);
            float x = coords[i].x;
            float y = coords[i].y;
            coords[i].x = w * (y / (float) h);
            coords[i].y = h * (1f - x / (float) w);
            coords[i].orientation += 90f;
        }
        return MotionEvent.obtain(event.getDownTime(), event.getEventTime(), event.getAction(),
            count, properties, coords, event.getMetaState(), event.getButtonState(),
            1f, 1f, event.getDeviceId(), event.getEdgeFlags(), event.getSource(), event.getFlags());
    }
    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        if (!"rk3576_sbox".equals(Build.DEVICE)) return super.dispatchTouchEvent(event);
        if (isCabinetTouchMouse(event)) return true;
        InputDevice device = event.getDevice();
        int role = touchRole(device);
        if (event.getActionMasked() == MotionEvent.ACTION_DOWN) {
            Log.i("RouletteTouch", "down device=" + (device == null ? "null" :
                device.getName() + "(" + Integer.toHexString(device.getVendorId()) + ":" +
                Integer.toHexString(device.getProductId()) + ")") +
                " virtual=" + (device != null && device.isVirtual()) +
                " source=0x" + Integer.toHexString(event.getSource()) +
                " role=" + role + " x=" + event.getX() + " y=" + event.getY() +
                " screen=" + getWindow().getDecorView().getWidth() + "x" +
                getWindow().getDecorView().getHeight());
        }
        if (role>0) {
            if (RouletteDisplays.deckReady() && RouletteDisplays.fullFrame(getWindowManager().getDefaultDisplay(),getWindow().getDecorView()) && event.isFromSource(InputDevice.SOURCE_TOUCHSCREEN)) {
                sendDeckTouch(event, getWindow().getDecorView(),
                    getWindowManager().getDefaultDisplay().getRotation());
            }
            return true;
        }
        if (event.isFromSource(InputDevice.SOURCE_TOUCHSCREEN) && device != null && !device.isVirtual()) {
            if (role!=0) { cancelMainTouch(); return true; }
            MotionEvent mapped = rotateMainTouch(event);
            rememberMainTouch(mapped);
            if (event.getActionMasked() == MotionEvent.ACTION_DOWN) {
                Log.i("RouletteTouch", "main rotate raw=(" + event.getX() + "," + event.getY() +
                    ") mapped=(" + mapped.getX() + "," + mapped.getY() + ")");
            }
            boolean handled = super.dispatchTouchEvent(mapped);
            mapped.recycle();
            return handled;
        }
        return super.dispatchTouchEvent(event);
    }

    // In-process platform callback, supplied with the actual RCG terms by the cabinet owner.
    public boolean requestResidualCredit(long balance, long target, int option) {
        String receiver = RouletteDisplays.touchReceiver;
        if (receiver == null || balance <= 0 || balance > 0xffffffffL ||
                target <= 0 || target > 0xffffffffL || option < 4 || option > 7) return false;
        UnityPlayer.UnitySendMessage(receiver, "ReceiveAndroidResidualCredit",
                balance + "," + target + "," + option);
        return true; // queued for Unity; the board decides acceptance
    }

    private static long deckDownTime = -1;
    private static int deckDevice = -1;
    private static View deckOrigin;
    static void resetDeckContact() { deckOrigin = null; }
    static void sendDeckTouch(MotionEvent event, View view, int rotation) {
        int role = touchRole(event.getDevice());
        if (!RouletteDisplays.deckReady() || role<=0 || !event.isFromSource(InputDevice.SOURCE_TOUCHSCREEN)
                || view.getWidth() == 0 || view.getHeight() == 0) {
            if (event.getActionMasked() == MotionEvent.ACTION_DOWN) {
                Log.i("RouletteTouch", "deck reject ready=" + RouletteDisplays.deckReady() +
                    " role=" + role + " source=0x" + Integer.toHexString(event.getSource()) +
                    " view=" + view.getWidth() + "x" + view.getHeight() +
                    " device=" + (event.getDevice() == null ? "null" : event.getDevice().getName()));
            }
            return;
        }
        int action = event.getActionMasked();
        int index = event.getActionIndex();
        // Panel buttons are single-contact controls. Cancel the gesture if another finger joins.
        if (action == MotionEvent.ACTION_POINTER_DOWN) action = MotionEvent.ACTION_CANCEL;
        if (action != MotionEvent.ACTION_CANCEL && event.getPointerCount() != 1) return;
        if (action != MotionEvent.ACTION_DOWN && action != MotionEvent.ACTION_UP
                && action != MotionEvent.ACTION_MOVE && action != MotionEvent.ACTION_CANCEL) return;
        if (action == MotionEvent.ACTION_DOWN) {
            if (event.getDownTime()==deckDownTime && event.getDeviceId()==deckDevice) return;
            if (deckOrigin!=null && RouletteDisplays.touchReceiver!=null)
                UnityPlayer.UnitySendMessage(RouletteDisplays.touchReceiver,"ReceiveAndroidDeckTouch","3,0,0");
            deckDownTime=event.getDownTime();
            deckDevice=event.getDeviceId();
            deckOrigin=view;
        } else if (view!=deckOrigin || deckDevice!=event.getDeviceId() || deckDownTime!=event.getDownTime()) return;
        if (action==MotionEvent.ACTION_UP || action==MotionEvent.ACTION_CANCEL) deckOrigin=null;
        float x = event.getX(index) / view.getWidth();
        float y = event.getY(index) / view.getHeight();
        float u = x, v = y;
        if (rotation == Surface.ROTATION_270) { u = y; v = 1f - x; }
        if (rotation == Surface.ROTATION_90) { u = 1f - y; v = x; }
        if (rotation == Surface.ROTATION_180) { u = 1f - x; v = 1f - y; }
        if (action == MotionEvent.ACTION_DOWN)
            Log.i("RouletteTouch", "deck normalized u=" + u + " v=" + v +
                " raw x=" + event.getX(index) + " y=" + event.getY(index) +
                " view=" + view.getWidth() + "x" + view.getHeight() +
                " rot=" + rotation + " device=" +
                (event.getDevice() == null ? "null" : event.getDevice().getName()));
        String receiver = RouletteDisplays.touchReceiver;
        if (receiver != null) UnityPlayer.UnitySendMessage(receiver, "ReceiveAndroidDeckTouch",
            action + "," + u + "," + v);
    }
}
