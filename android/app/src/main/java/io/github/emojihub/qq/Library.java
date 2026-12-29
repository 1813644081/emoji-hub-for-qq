package io.github.emojihub.qq;

import android.content.Context;

import org.json.JSONObject;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.text.Normalizer;
import java.util.*;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** A read-only snapshot, replaced on the main thread after a successful edit. */
final class Library {
    static final long ALL = -1, STARS = -2, RECENT = -3;
    final List<Album> groups = new ArrayList<>();
    final Map<Long, Album> byId = new LinkedHashMap<>();
    final Map<Long, Sticker> stickers = new HashMap<>();
    final List<Sticker> all = new ArrayList<>(), stars = new ArrayList<>(), recent = new ArrayList<>();

    static final class Album {
        final long id;
        final String name, tags, cover, search;
        final boolean pinned;
        final List<Sticker> photos = new ArrayList<>();

        Album(long id, String name, String tags, String cover, boolean pinned, Vocabulary v) {
            this.id = id;
            this.name = name;
            this.tags = tags;
            this.cover = cover;
            this.pinned = pinned;
            search = fold(name + " " + tags + " " + v.forName(name));
        }

        String icon() {
            return !cover.isEmpty() ? cover : photos.isEmpty() ? null : photos.get(0).key;
        }
    }

    static final class Sticker {
        final long id, favorite, used;
        final String key, path, title, tags, tagTerms, search;
        final Album album;

        Sticker(
                long id,
                Album album,
                String key,
                String path,
                String tags,
                long favorite,
                long used,
                Vocabulary v) {
            this.id = id;
            this.album = album;
            this.key = key;
            this.path = path;
            this.tags = tags;
            this.favorite = favorite;
            this.used = used;
            tagTerms = fold(tags);
            String raw = Packs.base(path.substring(path.lastIndexOf('/') + 1));
            Matcher m = Vocabulary.TITLE.matcher(raw);
            String extra = "";
            if (m.matches()) {
                title = m.group(1);
                extra = v.forName(m.group(2)) + " " + v.titles.optString(title);
            } else title = raw;
            search =
                    fold(
                            path
                                    + " "
                                    + extra
                                    + " "
                                    + tags
                                    + " "
                                    + (gif() ? "gif 动图 animated" : "静图")
                                    + " "
                                    + key.substring(key.lastIndexOf('.') + 1));
        }

        boolean gif() {
            return key.endsWith(".gif");
        }

        boolean matches(String[] query) {
            for (String t : query) if (!search.contains(t) && !album.search.contains(t)) return false;
            return true;
        }

        int rank(String[] query) {
            int score = 0;
            for (String t : query) if (tagTerms.contains(t)) score++;
            return score;
        }
    }

    static String fold(String s) {
        return Normalizer.normalize(s, Normalizer.Form.NFKC).toLowerCase(Locale.ROOT);
    }

    static String[] tokens(String s) {
        return fold(s).trim().split("[\\s、,，;；]+");
    }

    static String cleanTags(String s) {
        Set<String> tags = new LinkedHashSet<>();
        for (String tag : s.trim().split("[\\s、,，;；]+")) if (!tag.isEmpty()) tags.add(tag);
        return String.join(" ", tags);
    }

    static final class Vocabulary {
        static final Pattern TITLE = Pattern.compile("^\\d{1,3}\\s+(.+?)_(.+)$");
        final Map<String, String> people = new HashMap<>();
        JSONObject titles = new JSONObject();

        Vocabulary(Context context) {
            try (InputStream input = context.getAssets().open("catalog.json");
                    ByteArrayOutputStream out = new ByteArrayOutputStream()) {
                Packs.copy(input, out, 3_000_000, null, null, null);
                JSONObject data = new JSONObject(new String(out.toByteArray(), StandardCharsets.UTF_8));
                JSONObject map = data.getJSONObject("People");
                for (Iterator<String> keys = map.keys(); keys.hasNext(); ) {
                    JSONObject person = map.getJSONObject(keys.next());
                    people.put(
                            person.getString("Name"),
                            person.optString("Terms") + " " + person.optString("Work"));
                }
                titles = data.getJSONObject("Titles");
            } catch (Exception ignored) {
                /* Names and personal keywords work even without the optional dictionary. */
            }
        }

        String forName(String name) {
            String k = name.replaceFirst("^[0-9]+[ ._-]+", "").replaceFirst("(?: \\(\\d+\\))+$", "");
            return people.containsKey(k) ? people.get(k) : "";
        }
    }

    void finish() {
        for (Album album : groups) {
            album.photos.sort((a, b) -> natural(a.path, b.path));
            all.addAll(album.photos);
            for (Sticker pic : album.photos) {
                if (pic.favorite > 0) stars.add(pic);
                if (pic.used > 0) recent.add(pic);
            }
        }
        stars.sort((a, b) -> Long.compare(b.favorite, a.favorite));
        recent.sort((a, b) -> Long.compare(b.used, a.used));
    }

    static int natural(String a, String b) {
        int i = 0, j = 0;
        while (i < a.length() && j < b.length()) {
            char c = Character.toLowerCase(a.charAt(i)), d = Character.toLowerCase(b.charAt(j));
            if (c >= '0' && c <= '9' && d >= '0' && d <= '9') {
                int aa = i, bb = j;
                while (i < a.length() && a.charAt(i) >= '0' && a.charAt(i) <= '9') i++;
                while (j < b.length() && b.charAt(j) >= '0' && b.charAt(j) <= '9') j++;
                while (aa < i && a.charAt(aa) == '0') aa++;
                while (bb < j && b.charAt(bb) == '0') bb++;
                int len = (i - aa) - (j - bb);
                if (len != 0) return len;
                for (; aa < i; aa++, bb++)
                    if (a.charAt(aa) != b.charAt(bb)) return a.charAt(aa) - b.charAt(bb);
            } else {
                if (c != d) return c - d;
                i++;
                j++;
            }
        }
        return Integer.compare(a.length() - i, b.length() - j);
    }

    List<Sticker> find(long tab, String query) {
        if (query.trim().isEmpty()) {
            if (tab == STARS) return stars;
            if (tab == RECENT) return recent;
            Album a = byId.get(tab);
            return a == null ? all : a.photos;
        }
        String[] words = tokens(query);
        List<Sticker> found = new ArrayList<>();
        for (Sticker s : all) if (s.matches(words)) found.add(s);
        found.sort((a, b) -> Integer.compare(b.rank(words), a.rank(words)));
        return found;
    }

    String label(long tab) {
        if (tab == STARS) return "我的收藏";
        if (tab == RECENT) return "最近使用";
        Album a = byId.get(tab);
        return a == null ? "全部表情" : a.name;
    }
}
