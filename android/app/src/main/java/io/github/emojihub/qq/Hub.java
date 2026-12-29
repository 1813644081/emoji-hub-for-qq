package io.github.emojihub.qq;

import android.app.Application;
import android.content.Context;
import android.content.SharedPreferences;
import android.os.Handler;
import android.os.Looper;
import android.widget.Toast;

import java.io.*;
import java.util.*;
import java.util.concurrent.*;
import java.util.function.Consumer;

public final class Hub extends Application {
    static final String[] ACTIONS = {"预览并选择操作", "复制图片", "发到 QQ", "系统分享", "保存到相册"};
    final ExecutorService io = Executors.newSingleThreadExecutor();
    final Handler main = new Handler(Looper.getMainLooper());
    final Set<Runnable> listeners = new LinkedHashSet<>();
    Store store;
    Library library = new Library();
    SharedPreferences prefs;
    boolean ready;
    String error = "";

    static Hub of(Context c) {
        return (Hub) c.getApplicationContext();
    }

    @Override
    public void onCreate() {
        super.onCreate();
        prefs = getSharedPreferences("preferences", MODE_PRIVATE);
        store = new Store(this);
        io.execute(() -> {
            try {
                store.init();
                Library lib = store.read();
                main.post(() -> replace(lib));
            } catch (Exception e) {
                main.post(() -> {
                    error = "无法打开表情库，请检查可用空间后重试";
                    ready = true;
                    refresh();
                });
            }
        });
    }

    void replace(Library lib) {
        ready = true;
        error = "";
        library = lib;
        refresh();
    }

    void refresh() {
        for (Runnable listener : new ArrayList<>(listeners)) listener.run();
    }

    int tap() {
        return Math.min(ACTIONS.length - 1, Math.max(0, prefs.getInt("tap", 0)));
    }

    void setTap(int action) {
        prefs.edit().putInt("tap", action).apply();
        refresh();
    }

    void toast(String msg) {
        Toast.makeText(this, msg, Toast.LENGTH_SHORT).show();
    }

    static String reason(Exception e) {
        if (e instanceof Packs.Problem) return e.getMessage();
        if (e instanceof SecurityException) return "无法读取所选内容，请通过系统文件选择器重新选择";
        if (e instanceof FileNotFoundException) return "找不到原文件，请重新选择";
        if (e instanceof InterruptedIOException) return "操作已取消";
        return "操作未完成，请检查文件格式、访问权限和剩余空间";
    }

    interface Change {
        void run(Store s) throws Exception;
    }

    void change(Change action, String ok) {
        task(
                () -> {
                    action.run(store);
                    return true;
                },
                true,
                r -> {
                    if (!ok.isEmpty()) toast(ok);
                },
                this::toast);
    }

    <T> void task(Callable<T> job, boolean reload, Consumer<T> done, Consumer<String> failed) {
        io.execute(() -> {
            try {
                T result = job.call();
                Library lib = reload ? store.read() : null;
                main.post(() -> {
                    if (lib != null) replace(lib);
                    done.accept(result);
                });
            } catch (Exception e) {
                String reason = reason(e);
                main.post(() -> failed.accept(reason));
            }
        });
    }

    @Override
    public void onTrimMemory(int level) {
        super.onTrimMemory(level);
        Pictures.trim();
    }
}
