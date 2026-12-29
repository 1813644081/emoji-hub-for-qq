package io.github.emojihub.qq;

import android.graphics.*;
import android.graphics.drawable.*;
import android.os.Build;
import android.util.LruCache;
import android.view.View;
import android.widget.ImageView;

import java.io.*;
import java.lang.ref.WeakReference;
import java.util.*;
import java.util.concurrent.*;

/** Originals stay on disk. The grid never decodes a full resolution animation. */
final class Pictures {
    private static final ExecutorService POOL = Executors.newFixedThreadPool(3);
    private static final LruCache<String, Bitmap> CACHE =
            new LruCache<String, Bitmap>(
                    (int) Math.min(24 * 1024 * 1024, Runtime.getRuntime().maxMemory() / 8)) {
                @Override
                protected int sizeOf(String key, Bitmap value) {
                    return value.getAllocationByteCount();
                }
            };

    static void trim() {
        CACHE.evictAll();
    }

    static String extension(File file) {
        BitmapFactory.Options o = new BitmapFactory.Options();
        o.inJustDecodeBounds = true;
        BitmapFactory.decodeFile(file.getAbsolutePath(), o);
        if (o.outWidth < 1
                || o.outHeight < 1
                || (long) o.outWidth * o.outHeight > 80_000_000L
                || o.outMimeType == null) return null;
        String ext;
        switch (o.outMimeType.toLowerCase(Locale.ROOT)) {
            case "image/gif":
                ext = "gif";
                break;
            case "image/png":
                ext = "png";
                break;
            case "image/jpeg":
                ext = "jpg";
                break;
            case "image/webp":
                ext = "webp";
                break;
            case "image/bmp":
            case "image/x-ms-bmp":
                ext = "bmp";
                break;
            case "image/heif":
            case "image/heic":
                ext = "heic";
                break;
            case "image/avif":
                ext = "avif";
                break;
            default:
                return null;
        }
        try {
            Bitmap b = ImageDecoder.decodeBitmap(ImageDecoder.createSource(file), size(96));
            b.recycle();
            return ext;
        } catch (IOException | RuntimeException bad) {
            return null;
        }
    }

    static String mime(String key) {
        String ext = key.substring(key.lastIndexOf('.') + 1).toLowerCase(Locale.ROOT);
        if (ext.equals("zip")) return "application/zip";
        return ext.equals("jpg") ? "image/jpeg" : "image/" + ext;
    }

    private static ImageDecoder.OnHeaderDecodedListener size(int side) {
        return (decoder, info, source) -> {
            int w = info.getSize().getWidth(), h = info.getSize().getHeight();
            if (Math.max(w, h) > side) {
                float scale = side / (float) Math.max(w, h);
                decoder.setTargetSize(
                        Math.max(1, Math.round(w * scale)), Math.max(1, Math.round(h * scale)));
            }
            decoder.setAllocator(ImageDecoder.ALLOCATOR_SOFTWARE);
        };
    }

    static void unbind(ImageView image) {
        if (image.getTag() instanceof Request) ((Request) image.getTag()).cancelled = true;
        Drawable d = image.getDrawable();
        if (d instanceof Animatable) ((Animatable) d).stop();
        image.setTag(null);
        image.setImageDrawable(null);
    }

    private static final class Request {
        volatile boolean cancelled;
    }

    // On API 28 a hardware layer may render an AnimatedImageDrawable as an empty
    // frame. Also request redraws while visible because its software layer can stall.
    private static void play(ImageView view, Animatable animation, Request request) {
        if (Build.VERSION.SDK_INT == 28) view.setLayerType(View.LAYER_TYPE_SOFTWARE, null);
        animation.start();
        if (Build.VERSION.SDK_INT == 28)
            view.postOnAnimation(
                    new Runnable() {
                        public void run() {
                            if (request.cancelled
                                    || request != view.getTag()
                                    || !view.isAttachedToWindow()
                                    || view.getWindowVisibility() != View.VISIBLE
                                    || !view.isShown()
                                    || !animation.isRunning()) return;
                            view.invalidate();
                            view.postOnAnimationDelayed(this, 24);
                        }
                    });
    }

    static void bind(ImageView image, String key, int pixels, boolean animated) {
        unbind(image);
        if (key != null && !key.isEmpty())
            bind(image, Hub.of(image.getContext()).store.file(key), key, pixels, animated);
    }

    static void bind(ImageView image, File file, String key, int pixels, boolean animated) {
        int target = Math.min(900, Math.max(96, (pixels + 63) / 64 * 64));
        String id = key + "@" + target + (animated ? "a" : "");
        Request request = new Request();
        image.setTag(request);
        if (!animated) {
            Bitmap cached = CACHE.get(id);
            if (cached != null) {
                image.setImageBitmap(cached);
                return;
            }
        }
        WeakReference<ImageView> weak = new WeakReference<>(image);
        Hub hub = Hub.of(image.getContext());
        POOL.execute(() -> {
            if (request.cancelled || weak.get() == null) return;
            try {
                if (animated) {
                    Drawable drawable =
                            ImageDecoder.decodeDrawable(ImageDecoder.createSource(file), size(target));
                    hub.main.post(() -> {
                        ImageView view = weak.get();
                        if (view == null || request != view.getTag()) return;
                        view.setImageDrawable(drawable);
                        if (drawable instanceof Animatable) play(view, (Animatable) drawable, request);
                    });
                } else {
                    Bitmap old = CACHE.get(id);
                    final Bitmap bitmap =
                            old != null
                                    ? old
                                    : ImageDecoder.decodeBitmap(
                                            ImageDecoder.createSource(file), size(target));
                    CACHE.put(id, bitmap);
                    hub.main.post(() -> {
                        ImageView view = weak.get();
                        if (view != null && request == view.getTag()) view.setImageBitmap(bitmap);
                    });
                }
            } catch (IOException | RuntimeException ignored) {
                /* A series may have been removed. */
            }
        });
    }

    private Pictures() {}
}
