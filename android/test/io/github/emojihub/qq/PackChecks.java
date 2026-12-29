package io.github.emojihub.qq;

import java.io.*;
import java.nio.file.Files;
import java.util.*;
import java.util.zip.*;

/** Host-side regression tests. The Android image decoder is tested separately on device. */
public class PackChecks {
    static int count;

    static void check(boolean ok, String note) {
        if (!ok) throw new AssertionError(note);
        count++;
    }

    static byte[] png = {1, 2, 3, 4, 5}, gif = {2, 1, 0};

    static byte[] archive(String... entries) throws IOException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        try (ZipOutputStream zip = new ZipOutputStream(out)) {
            for (String name : entries) {
                zip.putNextEntry(new ZipEntry(name));
                if (!name.endsWith("/"))
                    zip.write(name.toLowerCase(Locale.ROOT).endsWith("gif") ? gif : png);
                zip.closeEntry();
            }
        }
        return out.toByteArray();
    }

    static Packs.Staging session(File root) throws Exception {
        return new Packs.Staging(
                root,
                f -> {
                    byte[] data = Files.readAllBytes(f.toPath());
                    return Arrays.equals(data, gif) ? "gif" : Arrays.equals(data, png) ? "png" : null;
                },
                (action, n) -> {});
    }

    static void expectBad(File root, byte[] data, String why) throws Exception {
        boolean failed = false;
        try (Packs.Staging st = session(root)) {
            st.accept(new ByteArrayInputStream(data), "失败.zip");
            st.check();
        } catch (IOException expected) {
            failed = true;
        }
        check(failed, why);
    }

    public static void main(String[] args) throws Exception {
        File root = Files.createTempDirectory("hub-packs-").toFile();
        try {
            byte[] input =
                    archive(
                            "data/博丽灵梦/preview.gif",
                            "data/博丽灵梦/emotion/子目录/晚安.png",
                            "data/博丽灵梦/emotion/另一个名字.png",
                            "data/琪露诺/emotion/好耶.gif",
                            "data/多余.png");
            try (Packs.Staging a = session(root)) {
                a.accept(new ByteArrayInputStream(input), "收到.zip");
                a.check();
                check(a.albums.size() == 2, "two series");
                check(a.loose.images.isEmpty(), "no stray images");
                check(a.albums.get(0).name.equals("博丽灵梦"), "name");
                check(a.albums.get(0).cover.key.endsWith(".gif"), "cover");
                check(a.budget.duplicates == 1, "content dedup");
                check(a.albums.get(0).images.size() == 1, "unique");
                ByteArrayOutputStream output = new ByteArrayOutputStream();
                Packs.write(a.albums, output, (label, n) -> {});
                try (Packs.Staging b = session(root)) {
                    b.accept(new ByteArrayInputStream(output.toByteArray()), "output.zip");
                    b.check();
                    check(b.albums.size() == 2, "roundtrip");
                    check(
                            b.albums.get(0).images.values().iterator().next().name.equals("子目录/晚安.png"),
                            "relative file path");
                    check(
                            Arrays.equals(
                                    Files.readAllBytes(b.albums.get(1).preview().file.toPath()), gif),
                            "original animation");
                    check(
                            b.albums.get(0).images.keySet().equals(a.albums.get(0).images.keySet()),
                            "hash");
                }
            }
            try (Packs.Staging st = session(root)) {
                st.accept(new ByteArrayInputStream(archive("a.gif", "b.png", "notes.txt")), "家里的图.zip");
                st.check();
                check(st.albums.get(0).name.equals("家里的图"), "flat zip");
                check(st.albums.get(0).images.size() == 2, "flat count");
            }
            try (Packs.Staging st = session(root)) {
                st.accept(new ByteArrayInputStream(archive("PrEvIeW.png", "eMoTiOn/照片.gif")), "旧版.zip");
                st.check();
                check(st.albums.get(0).name.equals("旧版"), "case-insensitive folder");
                check(st.albums.get(0).cover.extension().equals("png"), "case-insensitive cover");
            }
            try (Packs.Staging st = session(root)) {
                byte[] folders =
                        archive("data/甲/preview.png", "data/甲/图.gif", "data/乙/子目录/图.png", "丙/图.gif");
                st.accept(new ByteArrayInputStream(folders), "散图.zip");
                st.check();
                check(st.albums.size() == 3, "individual image folders");
                check(
                        st.albums.get(0).name.equals("甲") && st.albums.get(0).cover != null,
                        "cover in plain folder");
                check(st.albums.get(1).preview().name.equals("子目录/图.png"), "subfolders of plain series");
                check(st.albums.get(2).name.equals("丙"), "top level folder");
            }
            try (Packs.Staging st = session(root)) {
                byte[] names =
                        archive(
                                "emotion/preview.png",
                                "emotion/emotion/hi.gif",
                                "data/emotion/yo.png",
                                "test/emotion/preview.png",
                                "test/emotion/other/ok.gif");
                st.accept(new ByteArrayInputStream(names), "难识别.zip");
                st.check();
                check(st.albums.size() == 3, "special series names");
                check(
                        st.albums.get(0).name.equals("emotion") && st.albums.get(0).cover != null,
                        "emotion as name");
                check(
                        st.albums.get(0).images.size() == 1
                                && st.albums
                                        .get(0)
                                        .images
                                        .values()
                                        .iterator()
                                        .next()
                                        .name
                                        .equals("hi.gif"),
                        "cover not a sticker");
                check(st.albums.get(1).name.equals("data"), "data as name");
                check(
                        st.albums.get(2).cover == null && st.albums.get(2).images.size() == 2,
                        "preview inside emotion");
            }
            Packs.Progress cancel =
                    new Packs.Progress() {
                        public void checkCancelled() throws InterruptedIOException {
                            throw new InterruptedIOException();
                        }

                        public void update(String action, int n) {}
                    };
            boolean cancelled = false;
            try (Packs.Staging st = new Packs.Staging(root, f -> "png", cancel)) {
                st.accept(new ByteArrayInputStream(input), "cancel.zip");
            } catch (InterruptedIOException expected) {
                cancelled = true;
            }
            check(
                    cancelled && root.listFiles().length == 0,
                    "cancel while copying and remove temporary files");
            try (Packs.Staging st = session(root)) {
                st.accept(new ByteArrayInputStream(gif), "bad.jpg");
                st.accept(new ByteArrayInputStream(gif), "repeat.gif");
                st.check();
                check(st.loose.images.size() == 1, "duplicate loose");
                check(st.loose.preview().name.equals("bad.gif"), "real format");
            }
            for (String bad :
                    new String[] {
                        "../x.png",
                        "C:/x.png",
                        "/x.png",
                        "a\\..\\b.png",
                        "a//b.gif",
                        "a./b.gif",
                        "a /b.gif",
                        "NUL.jpg",
                        "com1.jpg",
                        "a\u202eb.gif",
                        "a?/b.gif"
                    }) expectBad(root, archive(bad), bad);
            expectBad(root, archive("pic.png", "PIC.PNG"), "duplicates");
            expectBad(
                    root,
                    archive(
                            "test/emotion/"
                                    + String.join("", Collections.nCopies(33, "a/"))
                                    + "pic.png"),
                    "child depth bound");
            expectBad(root, archive("bad.png", "./bad.png"), "duplicate normalized path");
            byte[] corrupted = archive("test/emotion/坏图.png");
            for (int i = 0; i < corrupted.length - 20; i++)
                if (corrupted[i] == 80
                        && corrupted[i + 1] == 75
                        && corrupted[i + 2] == 1
                        && corrupted[i + 3] == 2) {
                    corrupted[i + 16] ^= 1;
                    break;
                }
            expectBad(root, corrupted, "corrupted image CRC");
            try (Packs.Staging st = session(root)) {
                st.accept(new ByteArrayInputStream(input), "two.zip");
                st.accept(new ByteArrayInputStream(png), "picture.png");
                boolean mixed = false;
                try {
                    st.check();
                } catch (Packs.Problem expected) {
                    mixed = true;
                }
                check(mixed, "separate single pictures from archives");
            }
            expectBad(root, Arrays.copyOf(input, 19), "truncated");
            expectBad(root, archive("text.txt"), "empty");
            expectBad(root, new byte[] {9, 8}, "invalid image");
            boolean limited = false;
            try {
                Packs.copy(
                        new ByteArrayInputStream(png), new ByteArrayOutputStream(), 3, null, null, null);
            } catch (Packs.Problem e) {
                limited = true;
            }
            check(limited, "stream bound");
            Set<String> used = new HashSet<>();
            check(
                    Packs.reserve(used, "系列").equals("系列") && Packs.reserve(used, "系列").equals("系列 (2)"),
                    "safe new name");
            check(root.listFiles().length == 0, "no leftovers");
            System.out.println(count + " archive checks passed.");
        } finally {
            root.delete();
        }
    }
}
