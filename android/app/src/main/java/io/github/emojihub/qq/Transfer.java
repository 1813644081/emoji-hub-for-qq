package io.github.emojihub.qq;

import static io.github.emojihub.qq.Library.*;
import static io.github.emojihub.qq.Ui.*;

import android.app.*;
import android.content.*;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.os.SystemClock;
import android.provider.OpenableColumns;
import android.text.*;
import android.view.*;
import android.widget.*;

import java.io.*;
import java.util.*;
import java.util.concurrent.Callable;
import java.util.function.Consumer;

/** System pickers and incoming shares. Reading a ZIP never modifies the library. */
final class Transfer implements Packs.Progress {
    static final int IMAGES = 11, ARCHIVES = 12, COVER = 13, SAVE_PACK = 14, SAVE_PHOTO = 15;
    final MainActivity c;
    final Hub hub;
    boolean busy;
    long destId, saveId;
    private String saveKey;
    private Dialog dialog;
    private volatile boolean cancelled;
    private long previousUpdate;
    private TextView status;

    Transfer(MainActivity activity, Bundle state) {
        c = activity;
        hub = c.hub;
        if (state != null) {
            destId = state.getLong("dest");
            saveId = state.getLong("saveId");
            saveKey = state.getString("saveKey");
        }
    }

    void saveState(Bundle state) {
        state.putLong("dest", destId);
        state.putLong("saveId", saveId);
        state.putString("saveKey", saveKey);
    }

    void destroy() {
        cancelled = true;
        if (dialog != null) dialog.dismiss();
    }

    void pickImages(long album) {
        pick(IMAGES, album);
    }

    void pickCover(long album) {
        pick(COVER, album);
    }

    void pickZips() {
        pick(ARCHIVES, 0);
    }

    private void pick(int request, long album) {
        destId = album;
        Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE);
        if (request == ARCHIVES) i.setType("*/*");
        else i.setType("image/*");
        i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, request != COVER);
        try {
            c.startActivityForResult(i, request);
        } catch (ActivityNotFoundException e) {
            try {
                c.startActivityForResult(i.setAction(Intent.ACTION_GET_CONTENT), request);
            } catch (ActivityNotFoundException unsupported) {
                hub.toast("请在文件管理器中选择文件，分享给表情快发");
            }
        }
    }

    private void saveAs(String mime, String name, int request) {
        Intent i =
                new Intent(Intent.ACTION_CREATE_DOCUMENT)
                        .addCategory(Intent.CATEGORY_OPENABLE)
                        .setType(mime)
                        .putExtra(Intent.EXTRA_TITLE, name);
        try {
            c.startActivityForResult(i, request);
        } catch (ActivityNotFoundException ex) {
            hub.toast("找不到可用的文件保存工具，请使用系统分享");
        }
    }

    void result(int request, Intent data) {
        if (request == SAVE_PHOTO || request == SAVE_PACK) {
            if (data.getData() == null || saveKey == null) return;
            File file =
                    request == SAVE_PACK
                            ? new File(SharedFiles.folder(c), saveKey)
                            : hub.store.file(saveKey);
            long id = saveId;
            saveKey = null;
            job(
                    "正在保存文件",
                    false,
                    () -> {
                        Sharing.write(c, file, data.getData());
                        if (request == SAVE_PHOTO) hub.store.touch(id);
                        return true;
                    },
                    request == SAVE_PHOTO,
                    ok -> hub.toast("原文件已保存"));
        } else if (request == IMAGES || request == ARCHIVES || request == COVER)
            accept(data, destId, request == COVER);
    }

    void saveImage(Sticker pic) {
        saveKey = pic.key;
        saveId = pic.id;
        saveAs(Pictures.mime(pic.key), new File(pic.path).getName(), SAVE_PHOTO);
    }

    void cancelPicker(int request) {
        if (request == SAVE_PACK || request == SAVE_PHOTO) saveKey = null;
    }

    private String displayName(Uri uri) {
        try (Cursor cursor =
                c.getContentResolver()
                        .query(uri, new String[] {OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (cursor != null && cursor.moveToFirst()) {
                int idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                if (idx >= 0 && !cursor.isNull(idx)) return Packs.trim(cursor.getString(idx), 255);
            }
        } catch (RuntimeException ignored) {
        }
        return "导入的表情";
    }

    private static void addUri(Set<Uri> unique, Object data) {
        if (!(data instanceof Uri)) return;
        Uri uri = (Uri) data;
        if ("content".equals(uri.getScheme()) && !SharedFiles.AUTHORITY.equals(uri.getAuthority()))
            unique.add(uri);
    }

    void accept(Intent data, long preferred, boolean cover) {
        if (busy || !c.active()) {
            hub.toast("请等待本次操作结束");
            return;
        }
        Set<Uri> uris = new LinkedHashSet<>();
        try {
            addUri(uris, data.getData());
            ClipData clips = data.getClipData();
            if (clips != null)
                for (int i = 0; i < clips.getItemCount() && uris.size() <= 100; i++)
                    addUri(uris, clips.getItemAt(i).getUri());
            if (Intent.ACTION_SEND_MULTIPLE.equals(data.getAction())) {
                ArrayList<?> list = data.getParcelableArrayListExtra(Intent.EXTRA_STREAM);
                if (list != null)
                    for (Object item : list) {
                        addUri(uris, item);
                        if (uris.size() > 100) break;
                    }
            } else addUri(uris, data.getParcelableExtra(Intent.EXTRA_STREAM));
        } catch (RuntimeException bad) {
            hub.toast("无法读取分享内容");
            return;
        }
        if (uris.isEmpty()) {
            hub.toast("未收到图片或 ZIP 原文件");
            return;
        }
        if (uris.size() > 100 || (cover && uris.size() != 1)) {
            hub.toast(cover ? "请选择一张图片" : "每次最多选择 100 个文件");
            return;
        }
        FloatingService.closePanel();
        job(
                "正在读取文件",
                true,
                () -> {
                    Packs.Staging stage = new Packs.Staging(c.getCacheDir(), Pictures::extension, this);
                    try {
                        for (Uri uri : uris) {
                            update("正在读取文件", 0);
                            String name = displayName(uri);
                            try (InputStream input = c.getContentResolver().openInputStream(uri)) {
                                if (input == null) throw new IOException();
                                stage.accept(input, name);
                            }
                        }
                        stage.check();
                        update("正在生成预览", 0);
                        if (cover && stage.loose.images.size() != 1)
                            throw new Packs.Problem("请选择一张可用图片作为封面");
                        return stage;
                    } catch (Exception e) {
                        stage.close();
                        throw e;
                    }
                },
                false,
                stage -> {
                    if (cover) {
                        job(
                                "正在设置封面",
                                false,
                                () -> {
                                    try {
                                        hub.store.customCover(preferred, stage.loose.preview());
                                        return true;
                                    } finally {
                                        stage.close();
                                    }
                                },
                                true,
                                ok -> hub.toast("已更换系列封面"));
                    } else if (stage.albums.isEmpty()) chooseTarget(stage.loose, preferred, stage);
                    else chooseBatches(stage);
                });
    }

    void copyPicture(Sticker s) {
        Packs.Batch b = new Packs.Batch("群友表情包");
        b.images.put(s.key, new Packs.Asset(s.path, s.key, hub.store.file(s.key)));
        chooseTarget(b, 0, null);
    }

    private void cleanup(Packs.Staging stage) {
        if (stage != null) hub.io.execute(stage::close);
    }

    private void chooseTarget(Packs.Batch batch, long preferred, Packs.Staging stage) {
        Sheet s = new Sheet(c, "保存到哪个系列？");
        Packs.Asset icon = batch.preview();
        s.coverRow(batch.images.size() + " 张表情", "仅在所选系列内检查重复", icon.file, icon.key);
        List<Album> entries = hub.library.groups;
        List<CheckBox> checks = new ArrayList<>();
        int initial = 0;
        for (int i = 0; i < entries.size(); i++) {
            if (entries.get(i).id == preferred) {
                initial = i + 1;
                break;
            }
            if (entries.get(i).name.equals("群友表情包")) initial = i + 1;
        }
        int[] selected = {initial};
        LinearLayout create = add(s.body, row(c), FULL, 52);
        pad(create, 6, 0);
        add(create, single(c, "新建系列", 16, BERRY, true), 0, FULL, 1);
        checks.add(check(create, initial == 0));
        EditText name = add(s.body, input(c, "输入系列名称", 120), FULL, 47);
        if (initial == 0) name.setText("群友表情包");
        name.setVisibility(initial == 0 ? View.VISIBLE : View.GONE);
        space(s.body, 8);
        Consumer<Integer> select =
                which -> {
                    selected[0] = which;
                    for (int i = 0; i < checks.size(); i++) checks.get(i).setChecked(i == which);
                    name.setVisibility(which == 0 ? View.VISIBLE : View.GONE);
                    if (which != 0) keyboard(name, false);
                };
        click(create, "新建系列", () -> select.accept(0));
        filter(s, entries.size(), null);
        for (int i = 0; i < entries.size(); i++) {
            Album a = entries.get(i);
            int index = i + 1;
            LinearLayout row =
                    s.coverRow(
                            a.name,
                            a.photos.size() + " 张" + (a.pinned ? " · 已置顶" : ""),
                            a.icon() == null ? null : hub.store.file(a.icon()),
                            a.icon());
            row.setTag(a.search);
            checks.add(check(row, index == initial));
            click(row, a.name, () -> select.accept(index));
        }
        boolean[] saving = {false};
        s.dismissed =
                () -> {
                    if (!saving[0]) cleanup(stage);
                };
        s.ok(
                "保存表情",
                () -> {
                    String label = name.getText().toString().trim();
                    if (selected[0] == 0) {
                        try {
                            Packs.part(label);
                        } catch (Packs.Problem bad) {
                            name.setError("请填写有效的系列名称");
                            return;
                        }
                        for (Album a : entries)
                            if (a.name.equalsIgnoreCase(label)) {
                                name.setError("已有同名系列，请直接选择");
                                return;
                            }
                    }
                    long dest = selected[0] == 0 ? 0 : entries.get(selected[0] - 1).id;
                    saving[0] = true;
                    s.close();
                    save(Collections.singletonList(batch), dest, label, false, stage);
                });
        s.show();
    }

    private void filter(Sheet s, int size, Runnable modified) {
        if (size < 6) return;
        EditText input = add(s.body, input(c, "筛选系列", 100), FULL, 46);
        space(s.body, 5);
        input.addTextChangedListener(
                new TextWatcher() {
                    @Override
                    public void afterTextChanged(Editable e) {
                        String[] words = Library.tokens(e.toString());
                        for (int i = 0; i < s.body.getChildCount(); i++) {
                            View v = s.body.getChildAt(i);
                            if (!(v.getTag() instanceof String)) continue;
                            boolean show = true;
                            for (String word : words)
                                if (!((String) v.getTag()).contains(word)) show = false;
                            v.setVisibility(show ? View.VISIBLE : View.GONE);
                        }
                        if (modified != null) modified.run();
                    }

                    public void beforeTextChanged(CharSequence s, int start, int count, int after) {}

                    public void onTextChanged(CharSequence s, int start, int before, int count) {}
                });
    }

    private CheckBox check(LinearLayout l, boolean on) {
        CheckBox box = add(l, new CheckBox(c), 38, 44);
        box.setClickable(false);
        box.setFocusable(false);
        box.setChecked(on);
        return box;
    }

    private void chooseBatches(Packs.Staging stage) {
        Sheet s = new Sheet(c, "导入 ZIP 表情包");
        s.note("已找到 " + stage.albums.size() + " 个系列。同名系列会自动加编号，原系列不受影响。");
        List<Packs.Batch> all = stage.albums;
        Set<Packs.Batch> selected = new LinkedHashSet<>(all);
        multi(s, all, selected);
        boolean[] saving = {false};
        s.dismissed =
                () -> {
                    if (!saving[0]) cleanup(stage);
                };
        s.ok(
                "导入所选",
                () -> {
                    if (selected.isEmpty()) {
                        hub.toast("请先选择系列");
                        return;
                    }
                    List<Packs.Batch> ordered = new ArrayList<>(all);
                    ordered.retainAll(selected);
                    saving[0] = true;
                    s.close();
                    save(ordered, 0, "", true, stage);
                });
        s.show();
    }

    private void multi(Sheet sheet, List<Packs.Batch> options, Set<Packs.Batch> selected) {
        LinearLayout top = add(sheet.body, row(c), FULL, 48);
        pad(top, 5, 0);
        TextView summary = add(top, single(c, "", 14, SOFT, false), 0, FULL, 1);
        TextView all = add(top, single(c, "全选", 14, BERRY, true), WRAP, 44);
        pad(all, 12, 0);
        List<LinearLayout> rows = new ArrayList<>();
        List<CheckBox> boxes = new ArrayList<>();
        Runnable update =
                () -> {
                    int n = 0;
                    for (Packs.Batch b : selected) n += b.images.size();
                    summary.setText("已选 " + selected.size() + " 套 · " + n + " 张");
                    boolean full = true;
                    for (int i = 0; i < rows.size(); i++)
                        if (rows.get(i).getVisibility() == View.VISIBLE && !boxes.get(i).isChecked())
                            full = false;
                    all.setText(full ? "取消全选" : "全选");
                };
        filter(sheet, options.size(), update);
        for (Packs.Batch album : options) {
            Packs.Asset cover = album.preview();
            LinearLayout row =
                    sheet.coverRow(album.name, album.images.size() + " 张", cover.file, cover.key);
            row.setTag(Library.fold(album.name));
            CheckBox box = check(row, selected.contains(album));
            rows.add(row);
            boxes.add(box);
            click(
                    row,
                    album.name,
                    () -> {
                        if (!selected.add(album)) selected.remove(album);
                        box.setChecked(selected.contains(album));
                        update.run();
                    });
        }
        click(
                all,
                null,
                () -> {
                    update.run();
                    boolean include = all.getText().toString().equals("全选");
                    for (int i = 0; i < options.size(); i++) {
                        if (rows.get(i).getVisibility() != View.VISIBLE) continue;
                        if (include) selected.add(options.get(i));
                        else selected.remove(options.get(i));
                        boxes.get(i).setChecked(include);
                    }
                    update.run();
                });
        update.run();
    }

    private void save(
            List<Packs.Batch> choices, long dest, String name, boolean zip, Packs.Staging stage) {
        job(
                "正在保存表情",
                true,
                () -> {
                    try {
                        return hub.store.save(choices, dest, name, zip, this);
                    } finally {
                        if (stage != null) stage.close();
                    }
                },
                true,
                r -> {
                    c.panel.choose(r.album);
                    int dups = r.duplicates + (stage == null ? 0 : stage.budget.duplicates);
                    int bad = stage == null ? 0 : stage.budget.skipped;
                    hub.toast(
                            (zip ? "已导入 " + r.groups + " 个系列，" : "已保存 ")
                                    + r.added
                                    + " 张"
                                    + (dups > 0 ? " · 跳过重复 " + dups + " 张" : "")
                                    + (bad > 0 ? " · 无法读取 " + bad + " 张" : ""));
                });
    }

    void export(long preferred) {
        List<Packs.Batch> choices = new ArrayList<>();
        Set<Packs.Batch> selected = new LinkedHashSet<>();
        for (Album album : hub.library.groups)
            if (!album.photos.isEmpty()) {
                Packs.Batch b = hub.store.toBatch(album);
                choices.add(b);
                if (album.id == preferred) selected.add(b);
            }
        if (choices.isEmpty()) {
            hub.toast("请先添加一些表情");
            return;
        }
        Sheet s = new Sheet(c, "导出 ZIP 表情包");
        s.note("保留原图、文件名和封面，不含关键词、收藏和使用记录。分享前请检查图片与文件名。");
        multi(s, choices, selected);
        Consumer<Boolean> go =
                share -> {
                    if (selected.isEmpty()) {
                        hub.toast("请先选择要导出的系列");
                        return;
                    }
                    s.close();
                    List<Packs.Batch> list = new ArrayList<>(choices);
                    list.retainAll(selected);
                    String name =
                            (list.size() == 1
                                            ? Packs.safe(list.get(0).name, "表情快发")
                                            : "表情快发-" + list.size() + "个系列")
                                    + ".zip";
                    job(
                            "正在准备文件",
                            true,
                            () -> {
                                File dir = SharedFiles.folder(c);
                                Store.ensure(dir);
                                SharedFiles.expire(c);
                                File file = new File(dir, UUID.randomUUID() + ".zip");
                                boolean ok = false;
                                try (OutputStream stream = new FileOutputStream(file)) {
                                    Packs.write(list, stream, this);
                                    checkCancelled();
                                    ok = true;
                                    return file;
                                } finally {
                                    if (!ok) file.delete();
                                }
                            },
                            false,
                            file -> {
                                if (share) {
                                    try {
                                        Sharing.start(
                                                c,
                                                SharedFiles.archive(file, name),
                                                "application/zip",
                                                false);
                                    } catch (RuntimeException e) {
                                        hub.toast("无法打开分享，请选择保存 ZIP");
                                    }
                                } else {
                                    saveKey = file.getName();
                                    saveAs("application/zip", name, SAVE_PACK);
                                }
                            });
                };
        s.buttons("保存 ZIP", () -> go.accept(false), "分享 ZIP", () -> go.accept(true));
        s.show();
    }

    @Override
    public void checkCancelled() throws InterruptedIOException {
        if (cancelled) throw new InterruptedIOException();
    }

    @Override
    public void update(String label, int n) throws IOException {
        checkCancelled();
        long now = SystemClock.elapsedRealtime();
        if (now - previousUpdate < 120) return;
        previousUpdate = now;
        hub.main.post(() -> {
            if (status != null) status.setText(label + (n > 0 ? " · " + n : ""));
        });
    }

    private <T> void job(
            String label, boolean canCancel, Callable<T> work, boolean reload, Consumer<T> result) {
        if (!c.active() || busy) return;
        cancelled = false;
        busy = true;
        previousUpdate = 0;
        LinearLayout box = row(c);
        pad(box, 22, 20);
        add(box, new ProgressBar(c), 30, 30);
        space(box, 16);
        status = add(box, text(c, label, 15, TEXT, false), 0, WRAP, 1);
        AlertDialog.Builder builder = new AlertDialog.Builder(c).setView(box).setCancelable(false);
        if (canCancel) builder.setNegativeButton("取消", null);
        AlertDialog d = builder.create();
        dialog = d;
        d.show();
        if (canCancel)
            d.getButton(AlertDialog.BUTTON_NEGATIVE)
                    .setOnClickListener(v -> {
                        cancelled = true;
                        v.setEnabled(false);
                        status.setText("正在取消…");
                    });
        hub.task(
                work,
                reload,
                value -> {
                    finishJob();
                    if (c.active()) result.accept(value);
                    else if (value instanceof Packs.Staging) cleanup((Packs.Staging) value);
                },
                reason -> {
                    finishJob();
                    if (c.active()) hub.toast(reason);
                });
    }

    private void finishJob() {
        busy = false;
        if (dialog != null && dialog.isShowing()) dialog.dismiss();
        dialog = null;
        status = null;
    }
}
