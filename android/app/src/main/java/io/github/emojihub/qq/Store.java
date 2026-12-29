package io.github.emojihub.qq;

import static io.github.emojihub.qq.Library.*;

import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.database.sqlite.*;

import java.io.*;
import java.util.*;

/** Serialized by Hub.io. Original bytes are immutable and shared across series. */
final class Store extends SQLiteOpenHelper {
    private final Context ctx;
    final File root;
    private Vocabulary words;

    Store(Context c) {
        super(c, "hub.db", null, 1);
        ctx = c;
        root = new File(c.getFilesDir(), "originals");
    }

    @Override
    public void onConfigure(SQLiteDatabase db) {
        db.setForeignKeyConstraintsEnabled(true);
    }

    @Override
    public void onCreate(SQLiteDatabase db) {
        db.execSQL(
                "CREATE TABLE albums(id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT NOT NULL UNIQUE COLLATE NOCASE,"
                        + "tags TEXT NOT NULL DEFAULT '',cover TEXT NOT NULL DEFAULT '',pinned INTEGER NOT NULL DEFAULT 0)");
        db.execSQL(
                "CREATE TABLE pictures(id INTEGER PRIMARY KEY AUTOINCREMENT,album INTEGER NOT NULL REFERENCES albums(id) ON DELETE CASCADE,"
                        + "asset TEXT NOT NULL,path TEXT NOT NULL,tags TEXT NOT NULL DEFAULT '',favorite INTEGER NOT NULL DEFAULT 0,used INTEGER NOT NULL DEFAULT 0,"
                        + "UNIQUE(album,asset))");
    }

    @Override
    public void onUpgrade(SQLiteDatabase db, int oldVersion, int newVersion) {
        throw new SQLiteException("Missing migration");
    }

    static String[] args(long id) {
        return new String[] {String.valueOf(id)};
    }

    File file(String key) {
        return new File(root, key);
    }

    static void ensure(File dir) throws IOException {
        if (!dir.isDirectory() && !dir.mkdirs()) throw new Packs.Problem("无法保存文件，请检查手机剩余空间");
    }

    void init() throws IOException {
        ensure(root);
        words = new Vocabulary(ctx);
        getWritableDatabase();
        purge();
        File[] files = ctx.getCacheDir().listFiles();
        if (files != null)
            for (File f : files)
                if (f.getName().startsWith("incoming-") && f.isDirectory()) Packs.clear(f);
        SharedFiles.expire(ctx);
    }

    Library read() {
        SQLiteDatabase db = getReadableDatabase();
        Library lib = new Library();
        try (Cursor c =
                db.rawQuery(
                        "SELECT id,name,tags,cover,pinned FROM albums ORDER BY pinned DESC,id ASC",
                        null)) {
            while (c.moveToNext()) {
                Album album =
                        new Album(
                                c.getLong(0),
                                c.getString(1),
                                c.getString(2),
                                c.getString(3),
                                c.getInt(4) != 0,
                                words);
                lib.groups.add(album);
                lib.byId.put(album.id, album);
            }
        }
        try (Cursor c =
                db.rawQuery("SELECT id,album,asset,path,tags,favorite,used FROM pictures", null)) {
            while (c.moveToNext()) {
                Album album = lib.byId.get(c.getLong(1));
                if (album == null) continue;
                Sticker pic =
                        new Sticker(
                                c.getLong(0),
                                album,
                                c.getString(2),
                                c.getString(3),
                                c.getString(4),
                                c.getLong(5),
                                c.getLong(6),
                                words);
                album.photos.add(pic);
                lib.stickers.put(pic.id, pic);
            }
        }
        lib.finish();
        return lib;
    }

    private void purge() {
        Set<String> keep = new HashSet<>();
        try (Cursor c =
                getReadableDatabase()
                        .rawQuery("SELECT asset FROM pictures UNION SELECT cover FROM albums", null)) {
            while (c.moveToNext()) keep.add(c.getString(0));
        }
        File[] originals = root.listFiles();
        if (originals != null) for (File f : originals) if (!keep.contains(f.getName())) f.delete();
    }

    private Set<String> names(long except) {
        Set<String> used = new HashSet<>();
        try (Cursor c =
                getReadableDatabase().rawQuery("SELECT name FROM albums WHERE id<>?", args(except))) {
            while (c.moveToNext()) used.add(c.getString(0).toLowerCase(Locale.ROOT));
        }
        return used;
    }

    long edit(long id, String name, String tags, boolean pinned) throws IOException {
        name = Packs.part(name.trim());
        if (names(id).contains(name.toLowerCase(Locale.ROOT))) throw new Packs.Problem("已有同名系列，请换个名字");
        ContentValues v = new ContentValues();
        v.put("name", name);
        v.put("tags", Library.cleanTags(tags));
        v.put("pinned", pinned ? 1 : 0);
        if (id <= 0) return getWritableDatabase().insertOrThrow("albums", null, v);
        update("albums", id, v);
        return id;
    }

    private void update(String table, long id, ContentValues values) throws IOException {
        if (getWritableDatabase().update(table, values, "id=?", args(id)) != 1)
            throw new Packs.Problem("内容已变化，请重新选择");
    }

    void cover(long album, String key) throws IOException {
        if (!key.isEmpty() && !file(key).isFile()) throw new Packs.Problem("找不到这张原图");
        ContentValues v = new ContentValues();
        v.put("cover", key);
        update("albums", album, v);
        purge();
    }

    void tags(long id, String tags) throws IOException {
        ContentValues v = new ContentValues();
        v.put("tags", Library.cleanTags(tags));
        update("pictures", id, v);
    }

    void star(long id) {
        getWritableDatabase()
                .execSQL(
                        "UPDATE pictures SET favorite=CASE WHEN favorite=0 THEN ? ELSE 0 END WHERE id=?",
                        new Object[] {System.currentTimeMillis(), id});
    }

    void touch(long id) {
        getWritableDatabase()
                .execSQL(
                        "UPDATE pictures SET used=? WHERE id=?",
                        new Object[] {System.currentTimeMillis(), id});
    }

    void remove(Sticker pic) {
        SQLiteDatabase db = getWritableDatabase();
        db.beginTransaction();
        try {
            db.delete("pictures", "id=?", args(pic.id));
            db.execSQL(
                    "UPDATE albums SET cover='' WHERE id=? AND cover=?",
                    new Object[] {pic.album.id, pic.key});
            db.setTransactionSuccessful();
        } finally {
            db.endTransaction();
        }
        purge();
    }

    void remove(Album a) {
        getWritableDatabase().delete("albums", "id=?", args(a.id));
        purge();
    }

    private void publish(Packs.Asset a, List<File> created) throws IOException {
        File dest = file(a.key);
        if (dest.isFile()) return;
        if (!a.file.renameTo(dest)) throw new Packs.Problem("原图未能写入，已取消本次导入");
        created.add(dest);
    }

    private static Set<String> fileNames(SQLiteDatabase db, long album) {
        Set<String> names = new HashSet<>();
        try (Cursor c = db.rawQuery("SELECT path FROM pictures WHERE album=?", args(album))) {
            while (c.moveToNext()) names.add(c.getString(0).toLowerCase(Locale.ROOT));
        }
        return names;
    }

    static class Result {
        long album;
        int added, duplicates, groups;
    }

    Result save(
            List<Packs.Batch> choices,
            long existing,
            String newName,
            boolean zipped,
            Packs.Progress progress)
            throws IOException {
        SQLiteDatabase db = getWritableDatabase();
        ensure(root);
        List<File> created = new ArrayList<>();
        Result result = new Result();
        boolean success = false;
        db.beginTransaction();
        try {
            Set<String> used = names(0);
            int done = 0;
            for (Packs.Batch batch : choices) {
                long id = existing;
                if (id <= 0) {
                    String group = zipped ? Packs.reserve(used, batch.name) : Packs.part(newName.trim());
                    if (!zipped && used.contains(group.toLowerCase(Locale.ROOT)))
                        throw new Packs.Problem("已有同名系列，请选择已有系列");
                    ContentValues values = new ContentValues();
                    values.put("name", group);
                    if (batch.cover != null) {
                        publish(batch.cover, created);
                        values.put("cover", batch.cover.key);
                    }
                    id = db.insertOrThrow("albums", null, values);
                }
                if (result.album == 0) result.album = id;
                result.groups++;
                Set<String> names = fileNames(db, id);
                for (Packs.Asset asset : batch.images.values()) {
                    progress.update("正在保存表情", ++done);
                    publish(asset, created);
                    ContentValues v = new ContentValues();
                    v.put("album", id);
                    v.put("path", Packs.reserveFile(names, asset.name));
                    v.put("asset", asset.key);
                    if (db.insertWithOnConflict("pictures", null, v, SQLiteDatabase.CONFLICT_IGNORE)
                            == -1) result.duplicates++;
                    else result.added++;
                }
            }
            progress.update("正在完成导入", done);
            db.setTransactionSuccessful();
            success = true;
        } finally {
            db.endTransaction();
            if (!success) for (File f : created) f.delete();
        }
        return result;
    }

    void customCover(long album, Packs.Asset asset) throws IOException {
        publish(asset, new ArrayList<>());
        cover(album, asset.key);
    }

    Packs.Batch toBatch(Album album) {
        Packs.Batch batch = new Packs.Batch(album.name);
        if (!album.cover.isEmpty())
            batch.cover = new Packs.Asset("preview", album.cover, file(album.cover));
        for (Sticker s : album.photos)
            batch.images.put(s.key, new Packs.Asset(s.path, s.key, file(s.key)));
        return batch;
    }
}
