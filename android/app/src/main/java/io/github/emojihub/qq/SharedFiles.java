package io.github.emojihub.qq;

import android.content.*;
import android.database.*;
import android.net.Uri;
import android.os.ParcelFileDescriptor;
import android.provider.OpenableColumns;

import java.io.*;
import java.util.List;

/** Read-only, non-exported. A recipient gets a grant for exactly one content URI. */
public final class SharedFiles extends ContentProvider {
    static final String AUTHORITY = "io.github.emojihub.qq.files";

    static File folder(Context c) {
        return new File(c.getCacheDir(), "outgoing");
    }

    static void expire(Context c) {
        File[] files = folder(c).listFiles();
        long cutoff = System.currentTimeMillis() - 24 * 60 * 60 * 1000L;
        if (files != null) for (File f : files) if (f.lastModified() < cutoff) f.delete();
    }

    private static Uri make(String type, String key, String name) {
        return new Uri.Builder()
                .scheme("content")
                .authority(AUTHORITY)
                .appendPath(type)
                .appendPath(key)
                .appendPath(new File(name).getName())
                .build();
    }

    static Uri image(Library.Sticker s) {
        return make("picture", s.key, s.path);
    }

    static Uri archive(File file, String name) {
        return make("pack", file.getName(), name);
    }

    private File resolve(Uri uri) {
        List<String> p = uri.getPathSegments();
        if (!AUTHORITY.equals(uri.getAuthority())
                || p.size() != 3
                || p.get(2).contains("/")
                || p.get(2).contains("\\")) throw new IllegalArgumentException("Invalid URI");
        String key = p.get(1);
        if (p.get(0).equals("picture") && key.matches("[0-9a-f]{64}\\.(gif|png|jpg|webp|bmp|heic|avif)"))
            return new File(new File(getContext().getFilesDir(), "originals"), key);
        if (p.get(0).equals("pack") && key.matches("[0-9a-f-]{36}\\.zip"))
            return new File(folder(getContext()), key);
        throw new IllegalArgumentException("Unknown file");
    }

    @Override
    public boolean onCreate() {
        return true;
    }

    @Override
    public String getType(Uri uri) {
        return Pictures.mime(resolve(uri).getName());
    }

    @Override
    public ParcelFileDescriptor openFile(Uri uri, String mode) throws FileNotFoundException {
        if (!mode.equals("r")) throw new FileNotFoundException("Read only");
        return ParcelFileDescriptor.open(resolve(uri), ParcelFileDescriptor.MODE_READ_ONLY);
    }

    @Override
    public Cursor query(Uri uri, String[] columns, String where, String[] args, String order) {
        File file = resolve(uri);
        if (columns == null) columns = new String[] {OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE};
        MatrixCursor cursor = new MatrixCursor(columns, 1);
        if (file.isFile()) {
            MatrixCursor.RowBuilder row = cursor.newRow();
            for (String c : columns) {
                if (OpenableColumns.DISPLAY_NAME.equals(c)) row.add(uri.getLastPathSegment());
                else if (OpenableColumns.SIZE.equals(c)) row.add(file.length());
                else if ("mime_type".equals(c)) row.add(Pictures.mime(file.getName()));
                else row.add(null);
            }
        }
        return cursor;
    }

    @Override
    public Uri insert(Uri uri, ContentValues v) {
        throw new UnsupportedOperationException();
    }

    @Override
    public int update(Uri uri, ContentValues v, String where, String[] args) {
        throw new UnsupportedOperationException();
    }

    @Override
    public int delete(Uri uri, String where, String[] args) {
        throw new UnsupportedOperationException();
    }
}
