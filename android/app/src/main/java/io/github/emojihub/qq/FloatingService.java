package io.github.emojihub.qq;

import static io.github.emojihub.qq.Ui.*;

import android.app.*;
import android.content.*;
import android.content.pm.ServiceInfo;
import android.content.res.Configuration;
import android.graphics.*;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.widget.*;

import java.lang.ref.WeakReference;

/** A user-initiated session. No boot receiver, accessibility service or background restart. */
public final class FloatingService extends Service implements Panel.Host {
    private static final String STOP = "io.github.emojihub.qq.STOP", CHANNEL = "floating_panel";
    private static WeakReference<FloatingService> live = new WeakReference<>(null);
    private static boolean modal;
    private static final int NOTICE = 41;
    private Hub hub;
    private Context ui;
    private WindowManager wm;
    private View attached;
    private Panel panel;
    private WindowManager.LayoutParams params;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final AppOpsManager.OnOpChangedListener permission =
            (op, name) ->
                    handler.post(() -> {
                        if (!Settings.canDrawOverlays(this)) stopSelf();
                    });

    static boolean running() {
        return live.get() != null;
    }

    static void suspendButton(boolean hidden) {
        modal = hidden;
        FloatingService s = live.get();
        if (s != null && s.panel == null && s.attached != null) {
            s.attached.setVisibility(hidden ? View.GONE : View.VISIBLE);
        }
    }

    static void closePanel() {
        FloatingService service = live.get();
        if (service != null && service.panel != null) service.collapse();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }

    @Override
    public void onCreate() {
        super.onCreate();
        hub = Hub.of(this);
        Context display = this;
        if (Build.VERSION.SDK_INT >= 30) {
            android.hardware.display.DisplayManager dm =
                    getSystemService(android.hardware.display.DisplayManager.class);
            display =
                    createDisplayContext(dm.getDisplay(Display.DEFAULT_DISPLAY))
                            .createWindowContext(
                                    WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY, null);
        }
        ui = new ContextThemeWrapper(display, R.style.Theme_EmojiHub);
        wm = ui.getSystemService(WindowManager.class);
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int id) {
        if (intent == null || STOP.equals(intent.getAction()) || !Settings.canDrawOverlays(this)) {
            stopSelf();
            return START_NOT_STICKY;
        }
        if (attached != null) return START_NOT_STICKY;
        try {
            NotificationManager nm = getSystemService(NotificationManager.class);
            nm.createNotificationChannel(
                    new NotificationChannel(CHANNEL, "悬浮球", NotificationManager.IMPORTANCE_LOW));
            int pf = PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT;
            PendingIntent open =
                    PendingIntent.getActivity(
                            this,
                            0,
                            new Intent(this, MainActivity.class)
                                    .addFlags(
                                            Intent.FLAG_ACTIVITY_SINGLE_TOP
                                                    | Intent.FLAG_ACTIVITY_CLEAR_TOP),
                            pf);
            PendingIntent close =
                    PendingIntent.getService(
                            this, 1, new Intent(this, FloatingService.class).setAction(STOP), pf);
            Notification n =
                    new Notification.Builder(this, CHANNEL)
                            .setSmallIcon(R.drawable.ic_notification)
                            .setContentTitle("表情快发悬浮球已开启")
                            .setContentText("轻触选表情，拖动可调整位置")
                            .setColor(BERRY)
                            .setOnlyAlertOnce(true)
                            .setOngoing(true)
                            .setContentIntent(open)
                            .addAction(new Notification.Action.Builder(null, "关闭悬浮球", close).build())
                            .build();
            if (Build.VERSION.SDK_INT >= 34)
                startForeground(NOTICE, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
            else startForeground(NOTICE, n);
            getSystemService(AppOpsManager.class)
                    .startWatchingMode(
                            AppOpsManager.OPSTR_SYSTEM_ALERT_WINDOW, getPackageName(), permission);
            live = new WeakReference<>(this);
            showButton();
            hub.refresh();
        } catch (RuntimeException error) {
            hub.toast("悬浮球启动失败，请检查悬浮窗权限");
            stopSelf();
        }
        return START_NOT_STICKY;
    }

    private Point usable() {
        Point size = new Point();
        if (Build.VERSION.SDK_INT >= 30) {
            WindowMetrics metrics = wm.getCurrentWindowMetrics();
            Rect b = metrics.getBounds();
            Insets bar =
                    metrics.getWindowInsets()
                            .getInsetsIgnoringVisibility(
                                    WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
            size.set(b.width() - bar.left - bar.right, b.height() - bar.top - bar.bottom);
        } else wm.getDefaultDisplay().getSize(size);
        return size;
    }

    private void detach() {
        if (attached != null) {
            View old = attached;
            attached = null;
            try {
                wm.removeViewImmediate(old);
            } catch (IllegalArgumentException ignored) {
            }
        }
        panel = null;
    }

    private WindowManager.LayoutParams layout(int w, int h, int flags, String title) {
        WindowManager.LayoutParams lp =
                new WindowManager.LayoutParams(
                        w,
                        h,
                        WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                        flags | WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
                        PixelFormat.TRANSLUCENT);
        lp.setTitle(title);
        lp.gravity = Gravity.TOP | Gravity.LEFT;
        lp.format = PixelFormat.TRANSLUCENT;
        return lp;
    }

    private void install(View view) {
        if (!Settings.canDrawOverlays(this)) {
            stopSelf();
            return;
        }
        try {
            wm.addView(view, params);
            attached = view;
        } catch (RuntimeException denied) {
            hub.toast("无法显示悬浮窗，请在系统设置中允许悬浮窗权限");
            stopSelf();
        }
    }

    private void showButton() {
        detach();
        Point screen = usable();
        int d = dp(ui, 51);
        int maxX = Math.max(0, screen.x - d), maxY = Math.max(0, screen.y - d);
        params = layout(d, d, WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE, "表情快发悬浮球");
        params.x = hub.prefs.getBoolean("right", true) ? maxX : 0;
        params.y = Math.round(maxY * hub.prefs.getFloat("edgeY", .55f));
        FrameLayout button = new FrameLayout(ui);
        ImageView mark = new ImageView(ui);
        mark.setImageResource(R.drawable.hub_icon);
        mark.setBackground(bg(ui, PAPER, 15));
        mark.setElevation(dp(ui, 2));
        frame(button, mark, 45, 45, Gravity.CENTER, 0);
        button.setAlpha(.94f);
        if (modal) button.setVisibility(View.GONE);
        click(button, "打开悬浮表情面板", this::expand);
        button.setOnLongClickListener(v -> {
            hub.toast("悬浮球已关闭");
            stopSelf();
            return true;
        });
        button.setOnTouchListener(
                new View.OnTouchListener() {
                    float x, y;
                    int bx, by;
                    boolean dragged, held;
                    final int slop = ViewConfiguration.get(ui).getScaledTouchSlop();
                    final Runnable longPress =
                            () -> {
                                if (attached == button && !dragged) {
                                    held = true;
                                    button.performLongClick();
                                }
                            };

                    @Override
                    public boolean onTouch(View v, MotionEvent event) {
                        if (attached != button) return false;
                        int a = event.getActionMasked();
                        if (a == MotionEvent.ACTION_DOWN) {
                            x = event.getRawX();
                            y = event.getRawY();
                            bx = params.x;
                            by = params.y;
                            dragged = held = false;
                            v.postDelayed(
                                    longPress, Math.max(720, ViewConfiguration.getLongPressTimeout()));
                            v.setAlpha(1f);
                            return true;
                        }
                        if (a == MotionEvent.ACTION_MOVE) {
                            int dx = Math.round(event.getRawX() - x),
                                    dy = Math.round(event.getRawY() - y);
                            if (Math.abs(dx) > slop || Math.abs(dy) > slop) {
                                dragged = true;
                                v.removeCallbacks(longPress);
                            }
                            if (dragged) {
                                params.x = Math.max(0, Math.min(maxX, bx + dx));
                                params.y = Math.max(0, Math.min(maxY, by + dy));
                                updateButton(v);
                            }
                        } else if (a == MotionEvent.ACTION_UP || a == MotionEvent.ACTION_CANCEL) {
                            v.removeCallbacks(longPress);
                            v.setAlpha(.94f);
                            if (dragged) {
                                boolean right = params.x > maxX / 2;
                                params.x = right ? maxX : 0;
                                hub.prefs
                                        .edit()
                                        .putBoolean("right", right)
                                        .putFloat("edgeY", params.y / (float) Math.max(1, maxY))
                                        .apply();
                                updateButton(v);
                            } else if (a == MotionEvent.ACTION_UP && !held) v.performClick();
                        }
                        return true;
                    }
                });
        install(button);
    }

    private void updateButton(View view) {
        try {
            wm.updateViewLayout(view, params);
        } catch (RuntimeException gone) {
            stopSelf();
        }
    }

    private void expand() {
        detach();
        Point screen = usable();
        int w = Math.min(dp(ui, 504), screen.x - dp(ui, 16));
        int h = Panel.floatingHeight(ui, w, screen.y);
        params = layout(w, h, WindowManager.LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH, "表情快发悬浮面板");
        params.gravity = Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL;
        params.y = dp(ui, 8);
        params.softInputMode =
                WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE
                        | WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_HIDDEN;
        FrameLayout surface =
                new FrameLayout(ui) {
                    @Override
                    public boolean dispatchTouchEvent(MotionEvent event) {
                        if (event.getActionMasked() == MotionEvent.ACTION_OUTSIDE) {
                            if (!(findFocus() instanceof EditText)) collapse();
                            return false;
                        }
                        return super.dispatchTouchEvent(event);
                    }
                };
        surface.setBackground(bg(ui, PAPER, 24));
        surface.setClipToOutline(true);
        android.graphics.drawable.GradientDrawable border = bg(ui, 0, 24);
        border.setStroke(dp(ui, 1), 0x30232030);
        surface.setForeground(border);
        panel = new Panel(ui, this, true, hub.prefs.getLong("tab", Library.ALL));
        frame(surface, panel, FULL, FULL, Gravity.CENTER, 0);
        install(surface);
        if (Build.VERSION.SDK_INT >= 33
                && attached != null
                && surface.findOnBackInvokedDispatcher() != null) {
            panel.hasBackCallback = true;
            surface.findOnBackInvokedDispatcher()
                    .registerOnBackInvokedCallback(
                            0,
                            () -> {
                                if (attached == surface && panel != null && !panel.back()) collapse();
                            });
        }
    }

    @Override
    public void collapse() {
        if (panel == null) return;
        handler.post(() -> {
            if (panel != null && live.get() == this) showButton();
        });
    }

    @Override
    public void command(String name, long id) {
        MainActivity.openFromPanel(this, name, id);
        collapse();
    }

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        if (attached != null) showButton();
    }

    @Override
    public void onDestroy() {
        handler.removeCallbacksAndMessages(null);
        try {
            getSystemService(AppOpsManager.class).stopWatchingMode(permission);
        } catch (RuntimeException ignored) {
        }
        detach();
        if (live.get() == this) live.clear();
        stopForeground(STOP_FOREGROUND_REMOVE);
        hub.refresh();
        super.onDestroy();
    }
}
