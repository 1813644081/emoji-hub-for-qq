package io.github.emojihub.qq;

import static io.github.emojihub.qq.Library.*;
import static io.github.emojihub.qq.Ui.*;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.content.res.Configuration;
import android.graphics.Color;
import android.net.Uri;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.widget.*;

import java.util.function.Consumer;

public final class MainActivity extends Activity implements Panel.Host {
    private static final int NOTIFICATIONS = 201;
    private static final String FROM_PANEL = "io.github.emojihub.qq.SHOW_LIBRARY";
    Hub hub;
    Panel panel;
    Sheet sheet;
    Transfer transfer;
    private boolean requestingOverlay, notifying;
    private final Runnable ready = this::whenReady;
    private Intent pending;
    // Panel requests only originate in our own process, never from arbitrary intent extras.
    private static String internal;
    private static long internalId;

    static void openFromPanel(Context c, String command, long id) {
        internal = command;
        internalId = id;
        try {
            c.startActivity(
                    new Intent(c, MainActivity.class)
                            .setAction(FROM_PANEL)
                            .addFlags(
                                    Intent.FLAG_ACTIVITY_NEW_TASK
                                            | Intent.FLAG_ACTIVITY_CLEAR_TOP
                                            | Intent.FLAG_ACTIVITY_SINGLE_TOP));
        } catch (RuntimeException ex) {
            internal = null;
            Hub.of(c).toast("请从桌面打开表情快发");
        }
    }

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        hub = Hub.of(this);
        if (Build.VERSION.SDK_INT >= 30) getWindow().setDecorFitsSystemWindows(false);
        else
            getWindow()
                    .getDecorView()
                    .setSystemUiVisibility(
                            View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                                    | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                                    | View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
                                    | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        getWindow().setStatusBarColor(Color.TRANSPARENT);
        transfer = new Transfer(this, state);
        FloatingService.closePanel();
        panel = new Panel(this, this, false, hub.prefs.getLong("tab", ALL));
        insets(panel);
        setContentView(panel);
        if (Build.VERSION.SDK_INT >= 33)
            getOnBackInvokedDispatcher().registerOnBackInvokedCallback(0, this::back);
        if (state != null) requestingOverlay = state.getBoolean("overlay");
        else receive(getIntent());
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        receive(intent);
    }

    private void receive(Intent intent) {
        if (intent == null) return;
        pending = intent;
        if (hub.ready) whenReady();
        else hub.listeners.add(ready);
    }

    private void whenReady() {
        if (!hub.ready || pending == null || !active()) return;
        hub.listeners.remove(ready);
        Intent i = pending;
        pending = null;
        String name = i.getAction();
        if (FROM_PANEL.equals(name) && internal != null) {
            String command = internal;
            long id = internalId;
            internal = null;
            if (transfer.busy) return;
            if (sheet != null) sheet.close();
            if (command.equals("open")) panel.choose(id);
            else command(command, id);
        } else if (Intent.ACTION_SEND.equals(name)
                || Intent.ACTION_SEND_MULTIPLE.equals(name)
                || Intent.ACTION_VIEW.equals(name)) {
            transfer.accept(i, 0, false);
        }
    }

    @Override
    protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putBoolean("overlay", requestingOverlay);
        transfer.saveState(state);
    }

    @Override
    public void onConfigurationChanged(Configuration config) {
        super.onConfigurationChanged(config);
        if (sheet != null)
            panel.post(() -> {
                if (sheet != null) sheet.resize();
            });
    }

    @Override
    protected void onResume() {
        super.onResume();
        FloatingService.suspendButton(sheet != null);
        if (requestingOverlay) {
            requestingOverlay = false;
            if (Settings.canDrawOverlays(this)) startBubble();
            else hub.toast("尚未允许悬浮窗，表情库仍可正常使用");
        }
        panel.refresh();
    }

    @Override
    protected void onStop() {
        FloatingService.suspendButton(false);
        super.onStop();
    }

    @Override
    protected void onDestroy() {
        hub.listeners.remove(ready);
        if (sheet != null) sheet.close();
        transfer.destroy();
        super.onDestroy();
    }

    boolean active() {
        return !isDestroyed() && !isFinishing();
    }

    private void back() {
        if (!panel.back()) moveTaskToBack(true);
    }

    @Override
    public void onBackPressed() {
        back();
    }

    @Override
    public void collapse() {
        moveTaskToBack(true);
    }

    @Override
    protected void onActivityResult(int req, int result, Intent data) {
        super.onActivityResult(req, result, data);
        if (result == RESULT_OK && data != null) transfer.result(req, data);
        else transfer.cancelPicker(req);
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(code, permissions, grants);
        if (code == NOTIFICATIONS && notifying) {
            notifying = false;
            if (active()) startBubble();
        }
    }

    private void toggleFloat() {
        if (FloatingService.running()) {
            stopService(new Intent(this, FloatingService.class));
            return;
        }
        if (Settings.canDrawOverlays(this) && hub.prefs.getBoolean("bubbleHelp", false)) {
            startBubble();
            return;
        }
        Sheet s = new Sheet(this, "在聊天时呼出表情");
        s.note("开启后，屏幕边缘会显示一枚可拖动的悬浮球。点它选表情，长按悬浮球或回到这里即可关闭。");
        s.note("请在系统的「显示在其他应用上层」列表找到「表情快发」，允许后返回。悬浮球只在你开启时运行，通知栏也可以关闭它。");
        s.note("不会读取聊天内容，也不需要无障碍权限。系统或某些应用可能会隐藏悬浮窗。");
        s.ok(
                Settings.canDrawOverlays(this) ? "开启悬浮球" : "去允许悬浮窗",
                () -> {
                    s.close();
                    if (Settings.canDrawOverlays(this)) {
                        startBubble();
                        return;
                    }
                    requestingOverlay = true;
                    try {
                        startActivity(
                                new Intent(
                                        Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                                        Uri.parse("package:" + getPackageName())));
                    } catch (RuntimeException denied) {
                        requestingOverlay = false;
                        hub.toast("请到手机设置中为表情快发开启悬浮窗权限");
                    }
                });
        s.show();
    }

    private void startBubble() {
        if (FloatingService.running() || !Settings.canDrawOverlays(this)) return;
        if (Build.VERSION.SDK_INT >= 33
                && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)
                        != PackageManager.PERMISSION_GRANTED
                && !hub.prefs.getBoolean("askedNotify", false)) {
            hub.prefs.edit().putBoolean("askedNotify", true).apply();
            notifying = true;
            requestPermissions(new String[] {Manifest.permission.POST_NOTIFICATIONS}, NOTIFICATIONS);
            return;
        }
        try {
            startForegroundService(new Intent(this, FloatingService.class));
            if (!hub.prefs.getBoolean("bubbleHelp", false)) hub.toast("点悬浮球选图，拖动移位，长按关闭");
            hub.prefs.edit().putBoolean("bubbleHelp", true).apply();
        } catch (RuntimeException unavailable) {
            hub.toast("请在前台重新开启悬浮球");
        }
    }

    @Override
    public void command(String cmd, long id) {
        if (!active() || transfer.busy) return;
        Album a = hub.library.byId.get(id);
        Sticker pic = hub.library.stickers.get(id);
        switch (cmd) {
            case "float":
                toggleFloat();
                return;
            case "add":
                addSheet(id);
                return;
            case "menu":
                menu(id);
                return;
            case "photos":
                transfer.pickImages(id);
                return;
            case "zip":
                transfer.pickZips();
                return;
            case "export":
                transfer.export(id);
                return;
            case "new":
                editor(null);
                return;
            case "edit":
                if (a != null) editor(a);
                return;
            case "picture":
                if (pic != null) picture(pic);
                return;
            case "tags":
                if (pic != null) keywords(pic);
                return;
            case "tap":
                tapOptions();
                return;
            case "save":
                if (pic != null) transfer.saveImage(pic);
                return;
        }
    }

    private void addSheet(long id) {
        Sheet s = new Sheet(this, "添加到表情库");
        s.option("image", "从相册选图片", "一次选多张，保留 GIF 动画", () -> transfer.pickImages(id));
        s.option("pack", "导入 ZIP 表情包", "支持电脑版导出的系列和普通图片包", transfer::pickZips);
        s.option("plus", "新建系列", "为常用的表情单独建一套", () -> editor(null));
        s.separator();
        s.note("也可以在其他应用里选中原图或 ZIP，点「分享」后选择「表情快发」。");
        s.show();
    }

    private void menu(long id) {
        Sheet s = new Sheet(this, "表情快发");
        s.option(
                "bubble",
                FloatingService.running() ? "关闭悬浮球" : "开启悬浮球",
                "轻触选表情，拖动可调整位置",
                this::toggleFloat);
        s.option("adjust", "点图操作", Hub.ACTIONS[hub.tap()], this::tapOptions);
        s.separator();
        s.option("pack", "导入 ZIP 表情包", null, transfer::pickZips);
        s.option("export", "导出或分享 ZIP", null, () -> transfer.export(0));
        if (id > 0 && hub.library.byId.containsKey(id))
            s.option("edit", "编辑当前系列", null, () -> editor(hub.library.byId.get(id)));
        s.separator();
        s.option(
                "info",
                "使用帮助",
                hub.library.groups.size() + " 个系列 · " + hub.library.all.size() + " 张表情",
                this::guide);
        s.show();
    }

    private void guide() {
        Sheet s = new Sheet(this, "使用帮助");
        s.note("在 QQ 里使用\n打开悬浮球，回到 QQ 聊天，点悬浮球选图。选择「发到 QQ」后由 QQ 让你选择联系人并确认。");
        s.note("复制和保存\n仅部分输入框支持粘贴图片。无法粘贴时请用「存相册」，再到聊天窗口选原图。动图能否播放取决于接收应用。");
        s.note("整理和搜索\n长按表情可预览。点关键词或右上角菜单进行编辑，长按底栏封面能修改系列。用空格组合多个搜索词，例如「灵梦 动图」。");
        s.note("电脑和手机互传\n电脑上导出 ZIP 并传到手机，点＋导入。导出会保留原图和封面，不包含关键词、收藏标记或使用记录。");
        s.note("本机存储\n原图仅保存在应用内部，卸载或清除数据会移除表情库，请先导出。程序不会自动读取 QQ 私有目录或同步云端收藏。");
        String v = "";
        try {
            v = getPackageManager().getPackageInfo(getPackageName(), 0).versionName;
        } catch (PackageManager.NameNotFoundException ignored) {
        }
        s.note("表情快发 · Android " + v);
        s.show();
    }

    private void tapOptions() {
        Sheet s = new Sheet(this, "点图操作");
        s.note("主面板和悬浮窗共用此设置。长按表情始终可以预览和选择其他操作。");
        String[] tips = {
            "每次先查看原图和 GIF 动画", "需要目标输入框支持粘贴图片", "进入 QQ 分享，选择联系人后确认", "由你选择接收应用", "保存后在聊天窗口选择图片"
        };
        for (int i = 0; i < Hub.ACTIONS.length; i++) {
            int action = i;
            String title = i == 4 && Build.VERSION.SDK_INT < 29 ? "另存为" : Hub.ACTIONS[i];
            s.option(
                    i == hub.tap()
                            ? "check"
                            : new String[] {"image", "copy", "chat", "share", "save"}[i],
                    title,
                    tips[i],
                    () -> {
                        hub.setTap(action);
                        hub.toast("点图操作已设为「" + title + "」");
                    });
        }
        s.show();
    }

    private void editor(Album album) {
        boolean create = album == null;
        Sheet s = new Sheet(this, create ? "新建系列" : "编辑系列");
        if (!create) {
            LinearLayout cover =
                    s.coverRow(
                            "更换封面",
                            album.photos.size() + " 张表情 · 从相册选择",
                            album.icon() == null ? null : hub.store.file(album.icon()),
                            album.icon());
            add(cover, icon(this, "right", 17, SOFT), 28, 30);
            click(cover, "更换系列封面", () -> s.choose(() -> transfer.pickCover(album.id)));
        }
        EditText name = s.field("系列名称", "例如  晚安表情", create ? "" : album.name, 120);
        EditText tags = s.field("系列关键词", "用空格、逗号或顿号分隔", create ? "" : album.tags, 240);
        CheckBox pin = add(s.body, new CheckBox(this), FULL, 47);
        pin.setText("置顶这个系列");
        pin.setTextColor(TEXT);
        pin.setChecked(!create && album.pinned);
        if (!create) {
            s.separator();
            s.option("image", "添加图片", null, () -> transfer.pickImages(album.id));
            if (!album.cover.isEmpty())
                s.option(
                        "smile",
                        "用第一张图做封面",
                        null,
                        () -> hub.change(db -> db.cover(album.id, ""), "已恢复默认封面"));
            if (!album.photos.isEmpty())
                s.option("export", "导出此系列为 ZIP", null, () -> transfer.export(album.id));
            s.option(
                    "bin",
                    "删除系列",
                    null,
                    () -> {
                        Album latest = hub.library.byId.get(album.id);
                        if (latest != null) confirmRemove(latest, null);
                    });
        }
        Consumer<Runnable> save =
                after -> {
                    if (!s.primary.isEnabled()) return;
                    String label = name.getText().toString().trim(),
                            keywords = tags.getText().toString();
                    if (label.isEmpty()) {
                        name.setError("请填写系列名称");
                        return;
                    }
                    boolean pinned = pin.isChecked();
                    s.primary.setEnabled(false);
                    hub.task(
                            () -> hub.store.edit(create ? 0 : album.id, label, keywords, pinned),
                            true,
                            id -> {
                                if (!active() || !s.dialog.isShowing()) return;
                                panel.choose(id);
                                if (after != null) after.run();
                                else {
                                    s.close();
                                    hub.toast(create ? "系列已创建" : "修改已保存");
                                }
                            },
                            error -> {
                                s.primary.setEnabled(true);
                                name.setError(error);
                            });
                };
        s.ok(create ? "创建系列" : "保存修改", () -> save.accept(null));
        if (!create)
            s.onOption =
                    next -> {
                        if (!s.primary.isEnabled()) return;
                        if (name.getText().toString().equals(album.name)
                                && tags.getText().toString().equals(album.tags)
                                && pin.isChecked() == album.pinned) {
                            next.run();
                            return;
                        }
                        new AlertDialog.Builder(this)
                                .setTitle("保存系列修改？")
                                .setMessage("系列信息有改动，继续前要保存吗？")
                                .setPositiveButton("保存并继续", (d, w) -> save.accept(next))
                                .setNegativeButton("放弃修改", (d, w) -> next.run())
                                .setNeutralButton("取消", null)
                                .show();
                    };
        s.show();
        if (create) keyboard(name, true);
    }

    private void picture(Sticker pic) {
        Sheet s = new Sheet(this, pic.title);
        s.option("tag", "设置关键词", pic.tags.isEmpty() ? "自定义搜索词" : pic.tags, () -> keywords(pic));
        s.option(
                "image",
                "设为系列封面",
                pic.album.name,
                () -> hub.change(db -> db.cover(pic.album.id, pic.key), "已更换封面"));
        s.option("copy", "复制到其他系列", null, () -> transfer.copyPicture(pic));
        s.option("grid", "查看所在系列", pic.album.name, () -> panel.choose(pic.album.id));
        s.separator();
        s.option("bin", "从系列中删除", null, () -> confirmRemove(pic.album, pic));
        s.show();
    }

    private void keywords(Sticker pic) {
        Sheet s = new Sheet(this, "设置关键词");
        s.coverRow(pic.title, pic.album.name, hub.store.file(pic.key), pic.key);
        EditText tags = s.field("这张表情的关键词", "摸鱼 午休 困了", pic.tags, 300);
        s.note("用空格、逗号或顿号分隔，留空保存可清除关键词。");
        s.ok(
                "保存",
                () -> {
                    String text = tags.getText().toString();
                    s.close();
                    hub.change(db -> db.tags(pic.id, text), "关键词已保存");
                });
        s.show();
        keyboard(tags, true);
    }

    private void confirmRemove(Album a, Sticker p) {
        new AlertDialog.Builder(this)
                .setTitle(p == null ? "删除「" + a.name + "」？" : "删除这张表情？")
                .setMessage(
                        (p == null
                                        ? "此系列的 " + a.photos.size() + " 张表情将从本地表情库移除。"
                                        : "将从「" + a.name + "」移除本图。")
                                + "操作无法撤销，其他系列和手机相册不受影响。")
                .setNegativeButton("取消", null)
                .setPositiveButton(
                        "删除",
                        (d, w) -> {
                            if (p == null) hub.change(db -> db.remove(a), "系列已删除");
                            else hub.change(db -> db.remove(p), "表情已删除");
                        })
                .show();
    }
}
