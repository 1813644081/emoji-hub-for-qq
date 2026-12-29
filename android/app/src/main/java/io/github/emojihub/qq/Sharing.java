package io.github.emojihub.qq;

import static io.github.emojihub.qq.Library.Sticker;

import android.content.*;
import android.net.Uri;
import android.os.*;
import android.provider.MediaStore;

import java.io.*;

final class Sharing {
    private Sharing() {}

    static void start(Context ctx, Uri source, String mime, boolean qq) {
        Intent send =
                new Intent(Intent.ACTION_SEND)
                        .setType(mime)
                        .putExtra(Intent.EXTRA_STREAM, source)
                        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        send.setClipData(ClipData.newUri(ctx.getContentResolver(), "表情快发", source));
        if (qq) {
            try {
                ctx.startActivity(
                        new Intent(send)
                                .setPackage("com.tencent.mobileqq")
                                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                return;
            } catch (ActivityNotFoundException | SecurityException ignored) {
                Hub.of(ctx).toast("没有可用的 QQ 分享入口，请在系统分享中选择");
            }
        }
        Intent chooser = Intent.createChooser(send, "分享原文件");
        chooser.putExtra(
                Intent.EXTRA_EXCLUDE_COMPONENTS,
                new ComponentName[] {new ComponentName(ctx, MainActivity.class)});
        chooser.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_GRANT_READ_URI_PERMISSION);
        ctx.startActivity(chooser);
    }

    static void perform(Context ctx, Sticker s, int mode, Runnable success) {
        Hub hub = Hub.of(ctx);
        File original = hub.store.file(s.key);
        if (!original.isFile()) {
            hub.toast("原图已移除");
            return;
        }
        try {
            if (mode == 4) {
                hub.task(
                        () -> {
                            saveGallery(hub, s, original);
                            hub.store.touch(s.id);
                            return true;
                        },
                        true,
                        r -> {
                            hub.toast("已保存到相册 · 表情快发");
                            success.run();
                        },
                        hub::toast);
                return;
            }
            Uri uri = SharedFiles.image(s);
            if (mode == 1) {
                ClipData clip = ClipData.newUri(ctx.getContentResolver(), "表情图片", uri);
                ctx.getSystemService(ClipboardManager.class).setPrimaryClip(clip);
                if (Build.VERSION.SDK_INT < 33) hub.toast("已复制原图，请在支持图片的输入框粘贴");
            } else start(ctx, uri, Pictures.mime(s.key), mode == 2);
            hub.change(db -> db.touch(s.id), "");
            success.run();
        } catch (RuntimeException ex) {
            hub.toast("无法打开分享，请试试保存原图");
        }
    }

    private static void saveGallery(Context ctx, Sticker s, File file) throws IOException {
        if (Build.VERSION.SDK_INT < 29) throw new Packs.Problem("请使用系统文件选择器保存");
        ContentResolver cr = ctx.getContentResolver();
        ContentValues v = new ContentValues();
        v.put(MediaStore.Images.Media.DISPLAY_NAME, new File(s.path).getName());
        v.put(MediaStore.Images.Media.MIME_TYPE, Pictures.mime(s.key));
        v.put(MediaStore.Images.Media.RELATIVE_PATH, Environment.DIRECTORY_PICTURES + "/表情快发");
        v.put(MediaStore.Images.Media.IS_PENDING, 1);
        Uri uri =
                cr.insert(MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY), v);
        if (uri == null) throw new Packs.Problem("无法创建相册文件");
        boolean saved = false;
        try {
            write(ctx, file, uri);
            v.clear();
            v.put(MediaStore.Images.Media.IS_PENDING, 0);
            if (cr.update(uri, v, null, null) < 1) throw new IOException();
            saved = true;
        } finally {
            if (!saved) cr.delete(uri, null, null);
        }
    }

    static void write(Context ctx, File source, Uri uri) throws IOException {
        if (!"content".equals(uri.getScheme()) || SharedFiles.AUTHORITY.equals(uri.getAuthority()))
            throw new IOException();
        try (InputStream in = new FileInputStream(source);
                OutputStream out = ctx.getContentResolver().openOutputStream(uri, "wt")) {
            if (out == null) throw new IOException();
            Packs.copy(in, out, Packs.MAX_ZIP, null, null, null);
        }
    }
}
