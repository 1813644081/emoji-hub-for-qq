package io.github.emojihub.qq;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.*;
import java.util.regex.Pattern;
import java.util.zip.*;

/** Desktop-compatible packs. A ZIP entry's name is metadata only, never a local path. */
final class Packs {
    static final int MAX_FILES = 16000, MAX_GROUPS = 1000;
    static final long MAX_ONE = 100_000_000L, MAX_BYTES = 1L << 30, MAX_ZIP = MAX_BYTES + (32L << 20);
    private static final Pattern BAD =
            Pattern.compile("[\\\\/:*?\"<>|\\p{Cc}\u202a-\u202e\u2066-\u2069\ufffd]");
    private static final Pattern DEVICE =
            Pattern.compile("(?i)^(CON|PRN|AUX|NUL|CONIN\\$|CONOUT\\$|(?:COM|LPT)[0-9¹²³])(?: *\\.|$)");
    private static final Pattern IMAGE =
            Pattern.compile(
                    "(?i).+\\.(png|apng|jpe?g|jfif|jpe|gif|webp|bmp|dib|heic|heif|avif|ico|tiff?)$");

    static class Problem extends IOException {
        Problem(String message) {
            super(message);
        }
    }

    interface Decoder {
        String extension(File file) throws IOException;
    }

    interface Progress {
        void update(String action, int n) throws IOException;

        default void checkCancelled() throws InterruptedIOException {}
    }

    static final class Asset {
        final String name, key;
        final File file;

        Asset(String name, String key, File file) {
            this.name = name;
            this.key = key;
            this.file = file;
        }

        String extension() {
            return key.substring(key.lastIndexOf('.') + 1);
        }
    }

    static final class Batch {
        final String name;
        Asset cover;
        final LinkedHashMap<String, Asset> images = new LinkedHashMap<>();

        Batch(String name) {
            this.name = name;
        }

        Asset preview() {
            return cover != null ? cover : images.values().iterator().next();
        }
    }

    static final class Budget {
        long bytes, compressed;
        int entries, decoded, duplicates, skipped;

        void account(long n) throws Problem {
            bytes += n;
            if (bytes > MAX_BYTES) throw new Problem("解压后的图片总量超过 1 GiB，请拆分后导入");
        }

        void entry() throws Problem {
            if (++entries > MAX_FILES) throw new Problem("文件过多，每次最多处理 16,000 项");
        }
    }

    static String part(String name) throws Problem {
        if (name.isEmpty()
                || name.length() > 255
                || name.trim().isEmpty()
                || name.endsWith(".")
                || name.endsWith(" ")
                || BAD.matcher(name).find()
                || DEVICE.matcher(name).find()) throw new Problem("名称含无效字符、保留名称或不安全路径");
        return name;
    }

    static String trim(String s, int max) {
        if (s.length() <= max) return s;
        return s.substring(0, Character.isHighSurrogate(s.charAt(max - 1)) ? max - 1 : max);
    }

    static String safe(String s, String fallback) {
        s = trim(BAD.matcher(s).replaceAll("_").trim(), 180).replaceFirst("[ .]+$", "");
        return s.isEmpty() || DEVICE.matcher(s).find() ? fallback : s;
    }

    static String base(String name) {
        int dot = name.lastIndexOf('.');
        return dot > name.lastIndexOf('/') ? name.substring(0, dot) : name;
    }

    static String imageName(String name, String ext) {
        String old = name.substring(base(name).length()).toLowerCase(Locale.ROOT);
        if (old.equals("." + ext)
                || (ext.equals("jpg") && (old.equals(".jpeg") || old.equals(".jfif")))
                || (ext.equals("png") && old.equals(".apng"))) return name;
        int p = name.lastIndexOf('/') + 1;
        String stem = base(name).substring(p);
        return name.substring(0, p) + (stem.isEmpty() ? "image" : trim(stem, 247)) + "." + ext;
    }

    static String reserve(Set<String> used, String candidate) {
        String key = candidate.toLowerCase(Locale.ROOT);
        if (used.add(key)) return candidate;
        for (int n = 2; ; n++) {
            String suffix = " (" + n + ")";
            String next = trim(candidate, 255 - suffix.length()).trim() + suffix;
            if (used.add(next.toLowerCase(Locale.ROOT))) return next;
        }
    }

    static String reserveFile(Set<String> used, String original) {
        String stem = base(original), ext = original.substring(stem.length());
        String candidate = original;
        for (int n = 2; !used.add(candidate.toLowerCase(Locale.ROOT)); n++) {
            int slash = stem.lastIndexOf('/') + 1;
            candidate =
                    stem.substring(0, slash) + trim(stem.substring(slash), 235) + " (" + n + ")" + ext;
        }
        return candidate;
    }

    private static String[] parts(String path) throws Problem {
        path = path.replace('\\', '/');
        if (path.length() > 2048 || path.startsWith("/")) throw new Problem("压缩包内的路径无效");
        while (path.startsWith("./")) path = path.substring(2);
        if (path.endsWith("/")) path = path.substring(0, path.length() - 1);
        String[] components = path.split("/", -1);
        if (components.length > 36) throw new Problem("压缩包的文件夹层级过多");
        for (String s : components) part(s);
        return components;
    }

    static String hash(byte[] bytes) {
        char[] digits = "0123456789abcdef".toCharArray();
        StringBuilder b = new StringBuilder(bytes.length * 2);
        for (byte v : bytes) b.append(digits[(v & 255) >>> 4]).append(digits[v & 15]);
        return b.toString();
    }

    private static MessageDigest digest() {
        try {
            return MessageDigest.getInstance("SHA-256");
        } catch (Exception e) {
            throw new IllegalStateException(e);
        }
    }

    static long copy(
            InputStream input,
            OutputStream output,
            long limit,
            Budget budget,
            MessageDigest digest,
            CRC32 crc)
            throws IOException {
        return copy(input, output, limit, budget, digest, crc, null);
    }

    private static long copy(
            InputStream input,
            OutputStream output,
            long limit,
            Budget budget,
            MessageDigest digest,
            CRC32 crc,
            Progress progress)
            throws IOException {
        byte[] buffer = new byte[32 * 1024];
        long size = 0;
        for (int count; (count = input.read(buffer)) != -1; ) {
            if (Thread.currentThread().isInterrupted()) throw new InterruptedIOException();
            if (progress != null) progress.checkCancelled();
            if ((size += count) > limit) throw new Problem("单个文件过大，请拆分后重试");
            if (budget != null) budget.account(count);
            if (digest != null) digest.update(buffer, 0, count);
            if (crc != null) crc.update(buffer, 0, count);
            output.write(buffer, 0, count);
        }
        return size;
    }

    /** Each incoming batch gets a unique private staging directory. */
    static final class Staging implements Closeable {
        final File dir;
        final Decoder decoder;
        final Progress progress;
        final Budget budget = new Budget();
        final List<Batch> albums = new ArrayList<>();
        final Batch loose = new Batch("群友表情包");
        private boolean closed;

        Staging(File root, Decoder decoder, Progress progress) throws IOException {
            this.dir = new File(root, "incoming-" + UUID.randomUUID());
            if (!dir.mkdirs()) throw new Problem("无法创建导入目录，请检查剩余空间");
            this.decoder = decoder;
            this.progress = progress;
        }

        Asset read(InputStream in, String name, ZipEntry entry) throws IOException {
            if (entry != null && entry.getSize() > MAX_ONE) throw new Problem("单张图片超过 100 MB");
            progress.update("正在检查图片", ++budget.decoded);
            MessageDigest sha = digest();
            CRC32 crc = new CRC32();
            File tmp = File.createTempFile("img", ".part", dir);
            long size;
            try (FileOutputStream out = new FileOutputStream(tmp)) {
                size = copy(in, out, MAX_ONE, budget, sha, crc, progress);
            }
            if (entry != null && (crc.getValue() != entry.getCrc() || size != entry.getSize()))
                throw new Problem("图片校验失败，请重新获取压缩包");
            String ext = decoder.extension(tmp);
            if (ext == null) {
                tmp.delete();
                budget.skipped++;
                return null;
            }
            return new Asset(imageName(name, ext), hash(sha.digest()) + "." + ext, tmp);
        }

        void append(Batch b, Asset a) {
            if (a == null) return;
            if (b.images.containsKey(a.key)) {
                a.file.delete();
                budget.duplicates++;
            } else b.images.put(a.key, a);
        }

        void accept(InputStream input, String displayName) throws IOException {
            if (closed) throw new Problem("本次导入已结束");
            BufferedInputStream in = new BufferedInputStream(input);
            in.mark(4);
            boolean zip = in.read() == 80 && in.read() == 75;
            in.reset();
            if (!zip) {
                budget.entry();
                append(loose, read(in, safe(displayName, "image"), null));
                return;
            }
            progress.update("正在读取压缩包", 0);
            File tmp = File.createTempFile("src", ".zip", dir);
            try {
                try (FileOutputStream out = new FileOutputStream(tmp)) {
                    budget.compressed +=
                            copy(in, out, MAX_ZIP - budget.compressed, null, null, null, progress);
                }
                try (ZipFile archive = new ZipFile(tmp)) {
                    unpack(archive, safe(base(displayName), "导入的表情"));
                } catch (ZipException | IllegalArgumentException e) {
                    throw new Problem("无法打开 ZIP，请检查文件是否完整、未加密且使用 UTF-8 文件名");
                }
            } finally {
                tmp.delete();
            }
        }

        private static String prefix(String[] path, int length) {
            return String.join("/", Arrays.copyOf(path, length)).toLowerCase(Locale.ROOT);
        }

        private void unpack(ZipFile zip, String fallback) throws IOException {
            Map<String, Batch> groups = new LinkedHashMap<>();
            Map<ZipEntry, String[]> paths = new LinkedHashMap<>();
            Set<String> seen = new HashSet<>();
            Enumeration<? extends ZipEntry> it = zip.entries();
            boolean structured = false, namedEmotion = false;
            while (it.hasMoreElements()) {
                progress.checkCancelled();
                budget.entry();
                ZipEntry e = it.nextElement();
                String raw = e.getName().replace('\\', '/');
                if (raw.equals("./")) continue;
                String[] p = parts(raw);
                if (!seen.add(prefix(p, p.length))) throw new Problem("压缩包里有重名路径，请整理后再导入");
                if (p[0].equals("__MACOSX") || p[p.length - 1].startsWith("._")) continue;
                boolean directory = raw.endsWith("/");
                int depth = p.length - (directory ? 0 : 1);
                for (int i = 0; i < depth; i++) {
                    if (!p[i].equalsIgnoreCase("emotion")) continue;
                    structured = true;
                    if (i == 1 && p[0].equalsIgnoreCase("emotion")) namedEmotion = true;
                }
                if (!directory) paths.put(e, p);
            }
            for (Map.Entry<ZipEntry, String[]> input : paths.entrySet()) {
                progress.checkCancelled();
                ZipEntry e = input.getKey();
                String[] p = input.getValue();
                int last = p.length - 1;
                String name = p[last];
                boolean preview = base(name).equalsIgnoreCase("preview");
                if (!preview && name.contains(".") && !IMAGE.matcher(name).matches()) continue;
                boolean cover;
                int root, start;
                if (structured) {
                    int at = 0;
                    while (at < last && !p[at].equalsIgnoreCase("emotion")) at++;
                    // Desktop exports may contain a series literally called "emotion".
                    if (at == 0
                            && namedEmotion
                            && last > 0
                            && ((last == 1 && preview)
                                    || (last >= 2 && p[1].equalsIgnoreCase("emotion")))) at = 1;
                    cover = at == last && preview;
                    if (at == last && !cover) continue;
                    root = at;
                    start = cover ? last : at + 1;
                } else {
                    // Plain archives follow the Windows importer's folder grouping.
                    root = start = Math.min(last, last >= 2 && p[0].equalsIgnoreCase("data") ? 2 : 1);
                    cover = start == last && preview && paths.size() > 1;
                }
                if (last - start > 32) throw new Problem("表情的子文件夹不能超过 32 层");
                String id = prefix(p, root);
                Batch b = groups.get(id);
                if (b == null) {
                    if (groups.size() + albums.size() >= MAX_GROUPS)
                        throw new Problem("每次最多导入 1,000 个系列");
                    b = new Batch(root == 0 ? fallback : p[root - 1]);
                    groups.put(id, b);
                }
                if (cover && b.cover != null) continue;
                name = String.join("/", Arrays.copyOfRange(p, start, p.length));
                try (InputStream stream = zip.getInputStream(e)) {
                    Asset a = read(stream, name, e);
                    if (cover) b.cover = a;
                    else append(b, a);
                }
            }
            for (Batch b : groups.values()) if (!b.images.isEmpty()) albums.add(b);
        }

        void check() throws Problem {
            if (!albums.isEmpty() && !loose.images.isEmpty()) throw new Problem("图片和 ZIP 请分两次添加");
            if (albums.isEmpty() && loose.images.isEmpty()) throw new Problem("没有找到能读取的图片或表情包");
        }

        public void close() {
            if (closed) return;
            closed = true;
            clear(dir);
        }
    }

    static void clear(File dir) {
        File[] entries = dir.listFiles();
        if (entries != null) for (File f : entries) f.delete();
        dir.delete();
    }

    static void write(List<Batch> albums, OutputStream target, Progress progress) throws IOException {
        if (albums.isEmpty() || albums.size() > MAX_GROUPS) throw new Problem("请选 1 至 1,000 个系列");
        Budget budget = new Budget();
        Set<String> used = new HashSet<>();
        try (ZipOutputStream zip =
                new ZipOutputStream(new BufferedOutputStream(target), StandardCharsets.UTF_8)) {
            zip.setLevel(1);
            for (Batch album : albums) {
                if (album.images.isEmpty()) throw new Problem("空系列无法导出");
                String name = reserve(used, part(album.name));
                Asset cover = album.preview();
                put(zip, name + "/preview." + cover.extension(), cover, budget, progress);
                Set<String> files = new HashSet<>();
                for (Asset a : album.images.values()) {
                    progress.update("正在打包原图", ++budget.decoded);
                    put(zip, name + "/emotion/" + reserveFile(files, a.name), a, budget, progress);
                }
            }
        }
    }

    private static void put(ZipOutputStream zip, String path, Asset a, Budget budget, Progress progress)
            throws IOException {
        parts(path);
        budget.entry();
        zip.putNextEntry(new ZipEntry(path));
        try (FileInputStream in = new FileInputStream(a.file)) {
            copy(in, zip, MAX_ONE, budget, null, null, progress);
        }
        zip.closeEntry();
    }

    private Packs() {}
}
