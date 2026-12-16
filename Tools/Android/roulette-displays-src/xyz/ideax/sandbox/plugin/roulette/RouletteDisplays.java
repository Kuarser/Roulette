package xyz.ideax.sandbox.plugin.roulette;

import android.app.Activity;
import android.app.Presentation;
import android.content.Context;
import android.content.pm.ActivityInfo;
import android.os.Build;
import android.hardware.display.DisplayManager;
import android.os.Bundle;
import dev.cabinet.multiscreen.CabinetMonitor;
import android.graphics.Color;
import android.graphics.PixelFormat;
import android.graphics.drawable.ColorDrawable;
import android.graphics.SurfaceTexture;
import android.view.MotionEvent;
import android.view.Surface;
import android.view.TextureView;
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

public final class RouletteDisplays implements CabinetMonitor.Listener {
    private static RouletteDisplays instance;
    static volatile String touchReceiver;
    private final Activity activity;
    private final DisplayManager manager;
    private final UnityPlayer player;
    private final CabinetMonitor monitor;
    private final RouletteScreenProfile profile;
    private boolean started, ready;
    private final Output[] outputs = new Output[2];

    private RouletteDisplays(Activity host, UnityPlayer unity) {
        activity = host;
        player = unity;
        monitor = new CabinetMonitor(host,this);
        profile = new RouletteScreenProfile(host);
        manager = (DisplayManager)host.getSystemService(Context.DISPLAY_SERVICE);
    }

    private static UnityPlayer find(View view) {
        if (view instanceof UnityPlayer) return (UnityPlayer)view;
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup)view;
            for (int i = 0; i < group.getChildCount(); i++) {
                UnityPlayer found = find(group.getChildAt(i));
                if (found != null) return found;
            }
        }
        return null;
    }

    public static void bind(String receiver) {
        touchReceiver = receiver;
        final Activity host = UnityPlayer.currentActivity;
        host.runOnUiThread(new Runnable() {
            @Override public void run() {
                if (instance != null) instance.close();
                host.setRequestedOrientation(ActivityInfo.SCREEN_ORIENTATION_LANDSCAPE);
                UnityPlayer unity = find(host.getWindow().getDecorView());
                if (unity == null) return;
                instance = new RouletteDisplays(host, unity);
                instance.resume();
            }
        });
    }

    public static void unbind() {
        touchReceiver = null;
        new android.os.Handler(Looper.getMainLooper()).post(new Runnable() {
            @Override public void run() {
                if (instance != null) instance.close();
                instance = null;
            }
        });
    }

    private void close() {
        started = ready = false;
        monitor.stop();
        profile.clear();
        cancelInput();
        for (int i=0;i<outputs.length;i++) detach(i);
    }

    private void detach(int i) {
        Output old = outputs[i];
        if (old == null) return;
        outputs[i] = null;
        player.displayChanged(i+1,null);
        old.dismiss();
    }

    private void cancelInput() {
        RouletteActivity.resetDeckContact();
        if (activity instanceof RouletteActivity) ((RouletteActivity)activity).cancelMainTouch();
        if (touchReceiver != null)
            UnityPlayer.UnitySendMessage(touchReceiver,"ReceiveAndroidDeckTouch","3,0,0");
    }

    static boolean deckReady() {
        Output deck = instance==null ? null : instance.outputs[0];
        return routesReady() && deck!=null && deck.attached && deck.isShowing();
    }
    /** Unity 侧诊断用：iDeck 输出是否已挂上。 */
    public static boolean deckAttached() { return deckReady(); }
    /** Unity 侧诊断用：两个 slot 的路由与显示状态摘要。 */
    public static String status() {
        RouletteDisplays current = instance;
        if (current == null) return "未绑定";
        StringBuilder text = new StringBuilder();
        for (int i = 0; i < current.outputs.length; i++) {
            if (i > 0) text.append(' ');
            text.append("slot").append(i + 1).append('=');
            Output output = current.outputs[i];
            if (output == null) { text.append("无"); continue; }
            Display display = output.getDisplay();
            text.append(display == null ? "?" : Integer.toString(display.getDisplayId()));
            text.append(output.isShowing() ? "/显示中" : "/未显示");
        }
        return text.toString();
    }
    static boolean fullFrame(Display display,View view) {
        if (!display.isValid() || !view.isAttachedToWindow()) return false;
        android.graphics.Point size = new android.graphics.Point();
        display.getRealSize(size);
        int[] origin = new int[2];
        view.getLocationOnScreen(origin);
        return origin[0]==0 && origin[1]==0 && size.x==view.getWidth() && size.y==view.getHeight();
    }
    static boolean routesReady() { return instance != null && instance.ready; }
    static void activityPaused() { if (instance != null) instance.close(); }
    static void activityResumed() { if (instance != null) instance.resume(); }
    private void resume() {
        started = true;
        monitor.start();
        reconcile();
    }
    public void inputChanged(int id) { cancelInput(); }
    public void displayRemoved(int id) {
        ready = false;
        cancelInput();
        for (int i=0;i<outputs.length;i++)
            if (outputs[i]!=null && outputs[i].getDisplay().getDisplayId()==id) detach(i);
    }
    public void reconcile() {
        if (!started) return;
        Display[] screens = manager.getDisplays(DisplayManager.DISPLAY_CATEGORY_PRESENTATION);
        Arrays.sort(screens, new Comparator<Display>() {
            @Override public int compare(Display left, Display right) {
                return Integer.compare(left.getDisplayId(), right.getDisplayId());
            }
        });
        boolean cabinet = "rk3576_sbox".equals(Build.DEVICE);
        int[] routes = null;
        if (cabinet) {
            routes = profile.routes(new Runnable() {
                @Override public void run() { reconcile(); }
            });
        }
        ready = !cabinet || routes != null;
        if (!ready) monitor.refreshAfter(1500);
        for (int i=0;i<outputs.length;i++) {
            Display next = cabinet ? (routes==null ? null : manager.getDisplay(routes[1-i]))
                                   : (i < screens.length ? screens[i] : null);
            Output old = outputs[i];
            if (old != null && next != null && old.isShowing()
                    && old.getDisplay().getDisplayId() == next.getDisplayId()) continue;
            detach(i);
            if (next != null) {
                outputs[i] = new Output(next, i + 1);
                try { outputs[i].show(); }
                catch (WindowManager.InvalidDisplayException removed) { outputs[i] = null; ready=false; monitor.refreshAfter(350); }
            }
        }
    }

    private final class Output extends Presentation implements SurfaceHolder.Callback, TextureView.SurfaceTextureListener {
        private final int slot;
        private Surface textureSurface;
        private boolean attached;
        Output(Display screen, int slot) { super(activity, screen); this.slot = slot; }
        protected void onCreate(Bundle state) {
            super.onCreate(state);
            getWindow().addFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN | WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE);
            getWindow().setBackgroundDrawable(new ColorDrawable(Color.BLACK));
            getWindow().setFormat(PixelFormat.OPAQUE);
            if (slot == 1 && "rk3576_sbox".equals(Build.DEVICE)) {
                TextureView deck = new TextureView(getContext());
                deck.setOpaque(true);
                deck.setSurfaceTextureListener(this);
                deck.setOnTouchListener(new View.OnTouchListener() {
                    @Override public boolean onTouch(View view, MotionEvent event) {
                        if (event.getActionMasked() == MotionEvent.ACTION_DOWN) {
                            Log.i("RouletteTouch", "presentation slot1 onTouch device=" +
                                (event.getDevice() == null ? "null" : event.getDevice().getName()) +
                                " x=" + event.getX() + " y=" + event.getY() +
                                " view=" + view.getWidth() + "x" + view.getHeight() +
                                " active=" + (outputs[0] == Output.this) + " ready=" + ready);
                        }
                        if (outputs[0] == Output.this && ready)
                            RouletteActivity.sendDeckTouch(event, view, Surface.ROTATION_0);
                        return true;
                    }
                });
                setContentView(deck);
            } else {
                SurfaceView surface = new SurfaceView(getContext());
                surface.getHolder().addCallback(this);
                if (slot == 2) getWindow().addFlags(WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
                setContentView(surface);
            }
        }
        private void attach(Surface surface,int width,int height) {
            if (!started || outputs[slot-1]!=this) return;
            attached = player.displayChanged(slot,surface);
            Log.i("RouletteDisplays","slot="+slot+" display="+getDisplay().getDisplayId()+" buffer="+width+"x"+height+" attached="+attached);
        }
        public void onSurfaceTextureAvailable(SurfaceTexture t,int w,int h) {
            textureSurface = new Surface(t);
            attach(textureSurface,w,h);
        }
        public void onSurfaceTextureSizeChanged(SurfaceTexture t,int w,int h) { attach(textureSurface,w,h); }
        public boolean onSurfaceTextureDestroyed(SurfaceTexture t) {
            if (outputs[slot-1]==this) player.displayChanged(slot,null);
            attached = false;
            if (textureSurface!=null) textureSurface.release();
            textureSurface=null;
            return true;
        }
        public void onSurfaceTextureUpdated(SurfaceTexture t) {}
        public void surfaceCreated(SurfaceHolder holder) {}
        public void surfaceChanged(SurfaceHolder holder, int format, int width, int height) {
            attach(holder.getSurface(),width,height);
        }
        public void surfaceDestroyed(SurfaceHolder holder) {
            if (outputs[slot - 1] == this) player.displayChanged(slot, null);
        }
    }
}
