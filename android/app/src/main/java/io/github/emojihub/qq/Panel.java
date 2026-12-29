package io.github.emojihub.qq;

import static io.github.emojihub.qq.Library.*;
import static io.github.emojihub.qq.Ui.*;

import android.content.*;
import android.graphics.*;
import android.graphics.drawable.*;
import android.os.Build;
import android.text.*;
import android.view.*;
import android.view.inputmethod.EditorInfo;
import android.widget.*;

import java.util.*;

/** Same sticker picker in the activity and in the application overlay. */
final class Panel extends FrameLayout {
    interface Host {
        void command(String name, long id);

        void collapse();
    }

    final Context c;
    final Hub hub;
    final Host host;
    final boolean floating;
    private long current;
    private boolean gallery, searching;
    boolean hasBackCallback;
    private long previewId;
    private final Runnable changed = this::refresh, filtered = () -> render(false);
    private final LinearLayout base, header, dock;
    private final FrameLayout content;
    private final GridView grid;
    private final EditText search;
    private final ImageView find, clear;
    private final TextView label, count;
    private final ImageView edit;
    private final View queryBar;
    private int cell, columns;
    private TextView floatingButton;
    private ImageView previewImage;
    private View previewView, blank;
    private List<Sticker> result = Collections.emptyList();
    private List<Album> albums = Collections.emptyList();
    private final BaseAdapter adapter =
            new BaseAdapter() {
                public int getCount() {
                    return gallery ? albums.size() : result.size();
                }

                public Object getItem(int i) {
                    return gallery ? albums.get(i) : result.get(i);
                }

                public long getItemId(int i) {
                    return gallery ? albums.get(i).id : result.get(i).id;
                }

                @Override
                public int getViewTypeCount() {
                    return 2;
                }

                @Override
                public int getItemViewType(int i) {
                    return gallery ? 1 : 0;
                }

                @Override
                public View getView(int i, View recycled, ViewGroup parent) {
                    Tile tile = recycled instanceof Tile ? (Tile) recycled : new Tile(gallery);
                    tile.show(i);
                    return tile;
                }
            };

    Panel(Context context, Host host, boolean floating, long tab) {
        super(context);
        this.c = context;
        this.host = host;
        this.floating = floating;
        hub = Hub.of(context);
        current = tab;
        setBackgroundColor(PAPER);
        setFocusableInTouchMode(true);
        requestFocus();
        base = col(c);
        frame(this, base, FULL, FULL, Gravity.TOP, 0);
        if (!floating) {
            LinearLayout top = add(base, row(c), FULL, 64);
            pad(top, 17, 0, 8, 0);
            ImageView logo = new ImageView(c);
            logo.setImageResource(R.drawable.hub_icon);
            add(top, logo, 36, 36);
            space(top, 7);
            add(top, single(c, "表情快发", 20, TEXT, true), 0, FULL, 1);
            floatingButton =
                    add(
                            top,
                            button(c, "悬浮球", "bubble", false, () -> host.command("float", 0)),
                            WRAP,
                            36);
            floatingButton.setTextSize(13);
            pad(floatingButton, 9, 0);
            space(top, 3);
            add(
                    top,
                    action(c, "plus", "添加表情", () -> host.command("add", gallery ? 0 : current)),
                    42,
                    44);
            add(
                    top,
                    action(c, "more", "更多选项", () -> host.command("menu", gallery ? 0 : current)),
                    40,
                    44);
        }
        header = add(base, row(c), FULL, floating ? 54 : 48);
        pad(header, floating ? 14 : 18, 0, 8, 0);
        label = add(header, single(c, "全部表情", floating ? 17 : 18, TEXT, true), WRAP, FULL);
        count = add(header, single(c, "", 13, MUTED, false), WRAP, FULL);
        pad(count, 8, 0);
        edit = add(header, action(c, "edit", "编辑系列", () -> host.command("edit", current)), 36, 40);
        add(header, new Space(c), 0, 1, 1);
        find = add(header, action(c, "search", "搜索表情", () -> showSearch(true)), 42, 44);
        if (floating) {
            add(header, action(c, "bubble", "打开表情快发", () -> host.command("open", current)), 42, 44);
            add(header, action(c, "down", "收起面板", host::collapse), 42, 44);
        } else {
            add(
                    header,
                    action(
                            c,
                            "export",
                            "导出或分享 ZIP",
                            () -> host.command("export", gallery ? 0 : current)),
                    42,
                    44);
        }
        LinearLayout query = add(base, row(c), FULL, floating ? 54 : 52);
        queryBar = query;
        pad(query, 12, 5, 8, 5);
        LinearLayout box = add(query, row(c), 0, FULL, 1);
        box.setBackground(bg(c, WASH, 14));
        pad(box, 12, 0, 2, 0);
        add(box, icon(c, "search", 20, MUTED), 22, FULL);
        search = add(box, input(c, "搜表情、系列、关键词", 120), 0, FULL, 1);
        pad(search, 7, 0, 0, 0);
        search.setImeOptions(EditorInfo.IME_ACTION_SEARCH | EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        search.setOnEditorActionListener((v, i, e) -> {
            keyboard(search, false);
            return true;
        });
        clear = add(box, action(c, "close", "清空搜索", () -> search.setText("")), 34, 38);
        TextView cancel = add(query, single(c, "取消", 15, BERRY, true), 54, 42);
        cancel.setGravity(Gravity.CENTER);
        click(cancel, null, () -> showSearch(false));
        query.setVisibility(GONE);
        content = add(base, new FrameLayout(c), FULL, 0, 1);
        grid = new GridView(c);
        grid.setStretchMode(GridView.STRETCH_COLUMN_WIDTH);
        grid.setGravity(Gravity.CENTER);
        grid.setSelector(new ColorDrawable(0x18c13854));
        grid.setVerticalSpacing(dp(c, 6));
        grid.setHorizontalSpacing(dp(c, 6));
        grid.setClipToPadding(false);
        pad(grid, 10, 5, 10, 12);
        grid.setVerticalScrollBarEnabled(false);
        grid.setAdapter(adapter);
        frame(content, grid, FULL, FULL, Gravity.CENTER, 0);
        grid.setOnItemClickListener((p, v, i, id) -> {
            if (gallery) {
                choose(albums.get(i).id);
                return;
            }
            Sticker pic = result.get(i);
            int tap = hub.tap();
            if (tap == 0) preview(pic);
            else perform(pic, tap);
        });
        grid.setOnItemLongClickListener((p, v, i, id) -> {
            if (gallery) host.command("edit", albums.get(i).id);
            else preview(result.get(i));
            return true;
        });
        add(base, divider(c), FULL, 1);
        dock = add(base, row(c), FULL, floating ? 63 : 70);
        pad(dock, 7, 6, 6, 6);
        search.addTextChangedListener(
                new TextWatcher() {
                    public void beforeTextChanged(CharSequence s, int a, int b, int n) {}

                    public void onTextChanged(CharSequence s, int start, int before, int after) {}

                    public void afterTextChanged(Editable s) {
                        clear.setVisibility(s.length() == 0 ? INVISIBLE : VISIBLE);
                        removeCallbacks(filtered);
                        postDelayed(filtered, 85);
                    }
                });
        grid.addOnLayoutChangeListener((v, l, t, r, b, ol, ot, or, ob) -> {
            if (r - l != or - ol && r > l) post(this::columns);
        });
        header.addOnLayoutChangeListener((v, l, t, r, b, ol, ot, or, ob) -> {
            if (r > l && r - l != or - ol)
                label.setMaxWidth(Math.max(dp(c, 55), r - l - dp(c, floating ? 223 : 191)));
        });
    }

    @Override
    protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        hub.listeners.add(changed);
        refresh();
    }

    @Override
    protected void onDetachedFromWindow() {
        hub.listeners.remove(changed);
        removeCallbacks(filtered);
        if (previewImage != null) Pictures.unbind(previewImage);
        super.onDetachedFromWindow();
    }

    private static int columnCount(Context c, int w, boolean gallery, boolean floating) {
        int unit = gallery ? 105 : (floating ? (landscape(c) ? 72 : 78) : 87);
        return Math.max(gallery ? 2 : 3, Math.min(10, (units(c, w) + 16) / unit));
    }

    private static int tileSize(Context c, int w, int n) {
        return Math.max(dp(c, 40), (w - 2 * dp(c, 10) - dp(c, 6) * (n - 1)) / n);
    }

    // Fit whole sticker rows when the available window permits it.
    static int floatingHeight(Context c, int w, int screenHeight) {
        int limit = Math.min(dp(c, 506), screenHeight - dp(c, 20));
        int target = Math.min(limit, Math.max(dp(c, 342), Math.round(screenHeight * .59f)));
        int step = tileSize(c, w, columnCount(c, w, false, true)) + dp(c, 6);
        int fixed = dp(c, 54) + dp(c, 1) + dp(c, 63) + dp(c, 5) + dp(c, 12) - dp(c, 6);
        int rows = Math.min(Math.round((target - fixed) / (float) step), (limit - fixed) / step);
        int aligned = fixed + rows * step;
        return rows >= 2 && aligned >= dp(c, 314) ? aligned : target;
    }

    private void columns() {
        int w = grid.getWidth();
        if (w < 1) return;
        int next = columnCount(c, w, gallery, floating);
        int size = tileSize(c, w, next);
        if (next != columns || size != cell) {
            columns = next;
            cell = size;
            grid.setNumColumns(columns);
            adapter.notifyDataSetChanged();
        }
    }

    long current() {
        return current;
    }

    void choose(long id) {
        closePreview();
        current = id;
        gallery = false;
        if (hub.ready) hub.prefs.edit().putLong("tab", id).apply();
        showSearch(false);
        makeDock();
    }

    private void showGallery() {
        if (gallery) {
            choose(current);
            return;
        }
        gallery = true;
        showSearch(false);
        makeDock();
    }

    private void showSearch(boolean show) {
        searching = show;
        if (!show) {
            keyboard(search, false);
            search.setText("");
            requestFocus();
        }
        removeCallbacks(filtered);
        header.setVisibility(show ? GONE : VISIBLE);
        queryBar.setVisibility(show ? VISIBLE : GONE);
        search.setHint(gallery ? "搜索系列名或关键词" : "搜全部表情、系列或关键词");
        if (show) {
            clear.setVisibility(INVISIBLE);
            keyboard(search, true);
        }
        render(false);
    }

    boolean back() {
        if (previewId != 0) {
            closePreview();
            return true;
        }
        if (searching) {
            showSearch(false);
            return true;
        }
        if (gallery) {
            choose(current);
            return true;
        }
        return false;
    }

    @Override
    public boolean dispatchKeyEvent(KeyEvent event) {
        if (event.getKeyCode() == KeyEvent.KEYCODE_BACK && floating && !hasBackCallback) {
            if (event.getAction() == KeyEvent.ACTION_UP && !back()) host.collapse();
            return true;
        }
        return super.dispatchKeyEvent(event);
    }

    void refresh() {
        if (!isAttachedToWindow()) return;
        if (hub.ready && current > 0 && !hub.library.byId.containsKey(current)) current = ALL;
        if (floatingButton != null) {
            boolean on = FloatingService.running();
            floatingButton.setText(on ? "悬浮中" : "悬浮球");
            floatingButton.setContentDescription(on ? "关闭悬浮球" : "开启悬浮球");
        }
        render(true);
        makeDock();
        if (previewId != 0) {
            Sticker p = hub.library.stickers.get(previewId);
            if (p == null) closePreview();
            else preview(p);
        }
    }

    private void render(boolean keep) {
        Library lib = hub.library;
        String query = searching ? search.getText().toString().trim() : "";
        if (gallery) {
            albums = new ArrayList<>();
            String[] words = Library.tokens(query);
            for (Album a : lib.groups) {
                boolean in = true;
                for (String w : words)
                    if (!a.search.contains(w)) {
                        in = false;
                        break;
                    }
                if (in) albums.add(a);
            }
        } else result = lib.find(current, query);
        label.setText(gallery ? "全部系列" : lib.label(current));
        count.setText("" + adapter.getCount());
        edit.setVisibility(!gallery && current > 0 ? VISIBLE : GONE);
        find.setContentDescription(gallery ? "搜索系列" : "搜索表情");
        columns();
        adapter.notifyDataSetChanged();
        if (!keep) grid.setSelection(0);
        if (blank != null) {
            content.removeView(blank);
            blank = null;
        }
        if (adapter.isEmpty()) {
            blank = empty(query);
            frame(content, blank, FULL, FULL, Gravity.CENTER, 0);
        }
    }

    private View empty(String query) {
        LinearLayout box = col(c);
        box.setGravity(Gravity.CENTER);
        pad(box, 18, 14);
        ScrollView scroll = new ScrollView(c);
        scroll.setFillViewport(true);
        scroll.setVerticalScrollBarEnabled(false);
        scroll.addView(box, new ScrollView.LayoutParams(FULL, WRAP));
        if (!hub.ready) {
            add(box, new ProgressBar(c), 32, 32);
            return scroll;
        }
        boolean first = hub.library.all.isEmpty() && !gallery && current == ALL && query.isEmpty();
        if (first && !floating && !landscape(c)) {
            add(box, new EmptyArt(c), 188, 124);
            space(box, 12);
        } else if (!landscape(c)) {
            add(
                    box,
                    icon(
                            c,
                            query.isEmpty()
                                    ? (current == STARS ? "heart" : current == RECENT ? "clock" : "pack")
                                    : "search",
                            40,
                            BERRY),
                    50,
                    54);
        }
        String title, body;
        if (!hub.error.isEmpty()) {
            title = "暂时无法读取";
            body = hub.error;
        } else if (!query.isEmpty()) {
            title = "没找到匹配的" + (gallery ? "系列" : "表情");
            body = "换个关键词，或试试更短的词。";
        } else if (gallery) {
            title = "还没有系列";
            body = "新建一套，或导入电脑版导出的 ZIP。";
        } else if (current == STARS) {
            title = "还没有收藏";
            body = "长按一张表情，点爱心就能在这里找到它。";
        } else if (current == RECENT) {
            title = "还没有使用记录";
            body = "复制、分享或保存过的表情会出现在这里。";
        } else if (first) {
            title = "添加你的第一套表情";
            body = "导入电脑上的表情包，或从相册挑几张图。\n静态图和 GIF 可以放在同一个系列。";
        } else {
            title = "这个系列还没有表情";
            body = "从相册添加，或将其他应用里的图片分享到这里。";
        }
        TextView t = add(box, text(c, title, first ? 20 : 17, TEXT, true), FULL, WRAP);
        t.setGravity(Gravity.CENTER);
        space(box, 9);
        TextView b = add(box, text(c, body, 14, SOFT, false), FULL, WRAP);
        b.setGravity(Gravity.CENTER);
        b.setLineSpacing(dp(c, 3), 1);
        if (query.isEmpty() && (gallery || current == ALL || current > 0)) {
            space(box, 20);
            LinearLayout buttons = add(box, row(c), WRAP, 46);
            if (floating)
                add(
                        buttons,
                        button(c, "打开表情库", "bubble", true, () -> host.command("open", current)),
                        WRAP,
                        FULL);
            else if (gallery)
                add(buttons, button(c, "新建系列", "plus", true, () -> host.command("new", 0)), WRAP, FULL);
            else {
                if (first) {
                    add(
                            buttons,
                            button(c, "导入 ZIP", "pack", true, () -> host.command("zip", 0)),
                            WRAP,
                            FULL);
                    space(buttons, 10);
                }
                add(
                        buttons,
                        button(c, "选图片", "image", !first, () -> host.command("photos", current)),
                        WRAP,
                        FULL);
            }
        }
        return scroll;
    }

    private final class Tile extends LinearLayout {
        final ImageView picture;
        final TextView badge, name;
        final ImageView star;
        final FrameLayout square;

        Tile(boolean album) {
            super(c);
            setOrientation(VERTICAL);
            setGravity(Gravity.CENTER);
            square = add(this, new FrameLayout(c), FULL, WRAP);
            square.setBackground(bg(c, album ? WASH : 0xfffafafc, 15));
            square.setClipToOutline(true);
            picture = new ImageView(c);
            picture.setScaleType(ImageView.ScaleType.FIT_CENTER);
            frame(square, picture, FULL, FULL, Gravity.CENTER, album ? 7 : 4);
            badge = single(c, "GIF", 10, PAPER, true);
            badge.setBackground(bg(c, 0xb53a3545, 6));
            pad(badge, 5, 2);
            frame(square, badge, WRAP, WRAP, Gravity.BOTTOM | Gravity.START, 4);
            star = icon(c, "filled", 14, BERRY);
            star.setBackground(bg(c, 0xeeffffff, 10));
            frame(square, star, 20, 20, Gravity.TOP | Gravity.END, 4);
            name = single(c, "", 13, TEXT, true);
            name.setGravity(Gravity.CENTER);
            if (album) add(this, name, FULL, 30);
        }

        void show(int i) {
            int size = cell > 0 ? cell : dp(c, 80);
            LinearLayout.LayoutParams lp = (LinearLayout.LayoutParams) square.getLayoutParams();
            lp.height = size;
            square.setLayoutParams(lp);
            String key;
            if (gallery) {
                Album a = albums.get(i);
                key = a.icon();
                name.setText(a.name);
                badge.setVisibility(VISIBLE);
                badge.setText(a.photos.size() + " 张");
                star.setVisibility(a.pinned ? VISIBLE : GONE);
                star.setImageDrawable(new Glyph(c, "pin", 14, BERRY));
                setContentDescription(a.name + "，" + a.photos.size() + " 张" + (a.pinned ? "，已置顶" : ""));
            } else {
                Sticker s = result.get(i);
                key = s.key;
                badge.setText("GIF");
                badge.setVisibility(s.gif() ? VISIBLE : GONE);
                star.setVisibility(s.favorite > 0 ? VISIBLE : GONE);
                setContentDescription(
                        s.title
                                + "，"
                                + s.album.name
                                + (s.gif() ? "，动图" : "")
                                + (s.favorite > 0 ? "，已收藏" : ""));
            }
            Pictures.bind(picture, key, size, false);
            if (key == null) picture.setImageDrawable(new Glyph(c, "pack", 36, BERRY));
        }
    }

    private void tab(LinearLayout parent, long id, String glyph, String title, Runnable action) {
        boolean selected = gallery ? id == 0 : current == id;
        LinearLayout slot = add(parent, col(c), floating ? 42 : 48, FULL);
        slot.setGravity(Gravity.CENTER);
        slot.setBackground(ripple(c, selected ? ROSE : 0, 15));
        add(slot, icon(c, glyph, 22, selected ? BERRY : SOFT), 24, 25);
        TextView l = add(slot, single(c, title, 11, selected ? BERRY : SOFT, selected), FULL, 17);
        l.setGravity(Gravity.CENTER);
        click(slot, title, action);
        slot.setSelected(selected);
    }

    private void makeDock() {
        dock.removeAllViews();
        tab(dock, ALL, "smile", "全部", () -> choose(ALL));
        tab(dock, STARS, "heart", "收藏", () -> choose(STARS));
        tab(dock, RECENT, "clock", "最近", () -> choose(RECENT));
        space(dock, 4);
        add(dock, divider(c), 1, 27);
        space(dock, 5);
        if (hub.library.groups.isEmpty()) {
            TextView create = add(dock, single(c, "添加系列", 12, BERRY, true), 0, 40, 1);
            create.setGravity(Gravity.CENTER);
            create.setBackground(ripple(c, 0, 12));
            click(create, null, () -> host.command("new", 0));
        } else add(dock, new CoverRail(), 0, FULL, 1);
        space(dock, 4);
        tab(dock, 0, "grid", "系列", this::showGallery);
    }

    /** Only the visible strip and one buffer item on each side own views and thumbnails. */
    private final class CoverRail extends HorizontalScrollView {
        final List<Album> items = hub.library.groups;
        final FrameLayout track = new FrameLayout(c);
        final Map<Integer, FrameLayout> visible = new HashMap<>();
        final int step = dp(c, 51);
        int selected = -1;
        int first = -1, end = -1;

        CoverRail() {
            super(c);
            setHorizontalScrollBarEnabled(false);
            // HorizontalScrollView gives its one child an unbounded horizontal spec.
            // The width must include items with no view, including on the first frame.
            track.setMinimumWidth(items.size() * step);
            addView(track, new HorizontalScrollView.LayoutParams(items.size() * step, FULL));
            for (int i = 0; i < items.size(); i++)
                if (items.get(i).id == current) {
                    selected = i;
                    break;
                }
        }

        @Override
        protected void onSizeChanged(int w, int h, int oldW, int oldH) {
            super.onSizeChanged(w, h, oldW, oldH);
            post(() -> {
                if (!isAttachedToWindow()) return;
                int start = selected < 0 ? 0 : Math.max(0, selected * step + (step - w) / 2);
                scrollTo(start, 0);
                fill();
            });
        }

        @Override
        protected void onScrollChanged(int x, int y, int oldX, int oldY) {
            super.onScrollChanged(x, y, oldX, oldY);
            fill();
        }

        private void fill() {
            if (getWidth() == 0 || items == null) return;
            int from = Math.max(0, getScrollX() / step - 1);
            int until = Math.min(items.size(), from + getWidth() / step + 4);
            if (first == from && end == until) return;
            first = from;
            end = until;
            Iterator<Map.Entry<Integer, FrameLayout>> it = visible.entrySet().iterator();
            while (it.hasNext()) {
                Map.Entry<Integer, FrameLayout> row = it.next();
                if (row.getKey() < from || row.getKey() >= until) {
                    Pictures.unbind((ImageView) row.getValue().getChildAt(0));
                    track.removeView(row.getValue());
                    it.remove();
                }
            }
            for (int i = from; i < until; i++)
                if (!visible.containsKey(i)) {
                    Album a = items.get(i);
                    boolean active = !gallery && selected == i;
                    FrameLayout cover = new FrameLayout(c);
                    GradientDrawable shape = bg(c, active ? ROSE : 0, 14);
                    if (active) shape.setStroke(dp(c, 1), 0xffebb5c3);
                    cover.setBackground(shape);
                    ImageView img = new ImageView(c);
                    img.setScaleType(ImageView.ScaleType.FIT_CENTER);
                    frame(cover, img, FULL, FULL, Gravity.CENTER, 5);
                    cover.setClipToOutline(true);
                    if (a.icon() != null) Pictures.bind(img, a.icon(), dp(c, 42), false);
                    else img.setImageDrawable(new Glyph(c, "pack", 22, BERRY));
                    click(cover, "系列 " + a.name, () -> choose(a.id));
                    cover.setSelected(active);
                    cover.setOnLongClickListener(v -> {
                        host.command("edit", a.id);
                        return true;
                    });
                    FrameLayout.LayoutParams lp =
                            new FrameLayout.LayoutParams(
                                    dp(c, 48), dp(c, 48), Gravity.LEFT | Gravity.CENTER_VERTICAL);
                    lp.leftMargin = i * step;
                    track.addView(cover, lp);
                    visible.put(i, cover);
                }
        }
    }

    private void perform(Sticker s, int mode) {
        if (mode == 4 && Build.VERSION.SDK_INT < 29) {
            host.command("save", s.id);
            return;
        }
        Sharing.perform(
                c,
                s,
                mode,
                () -> {
                    closePreview();
                    if (floating) host.collapse();
                });
    }

    void closePreview() {
        previewId = 0;
        if (previewImage != null) Pictures.unbind(previewImage);
        previewImage = null;
        if (previewView != null) removeView(previewView);
        previewView = null;
        base.setVisibility(VISIBLE);
    }

    private void preview(Sticker s) {
        keyboard(search, false);
        closePreview();
        previewId = s.id;
        base.setVisibility(GONE);
        LinearLayout page = col(c);
        previewView = page;
        page.setBackgroundColor(PAPER);
        frame(this, page, FULL, FULL, Gravity.CENTER, 0);
        LinearLayout top = add(page, row(c), FULL, 52);
        pad(top, 4, 0);
        add(top, action(c, "back", "返回表情列表", this::closePreview), 44, 44);
        LinearLayout names = add(top, col(c), 0, WRAP, 1);
        add(names, single(c, s.title, 16, TEXT, true), FULL, 23);
        add(names, single(c, s.album.name + (s.gif() ? "  ·  GIF" : ""), 12, SOFT, false), FULL, 18);
        ImageView star =
                add(
                        top,
                        action(
                                c,
                                s.favorite > 0 ? "filled" : "heart",
                                s.favorite > 0 ? "取消收藏" : "加入收藏",
                                () -> hub.change(db -> db.star(s.id), "")),
                        44,
                        44);
        if (s.favorite > 0) star.setColorFilter(BERRY);
        if (floating) add(top, action(c, "down", "收起面板", host::collapse), 44, 44);
        else add(top, action(c, "more", "表情选项", () -> host.command("picture", s.id)), 44, 44);
        FrameLayout photo = add(page, new FrameLayout(c), FULL, 0, 1);
        photo.setBackgroundColor(0xfffafafd);
        previewImage = new ImageView(c);
        previewImage.setScaleType(ImageView.ScaleType.FIT_CENTER);
        frame(photo, previewImage, FULL, FULL, Gravity.CENTER, 12);
        previewImage.setContentDescription("预览 " + s.title);
        Pictures.bind(previewImage, s.key, Math.min(width(c), 900), true);
        if (!floating && !landscape(c)) {
            TextView keywords =
                    add(
                            page,
                            single(
                                    c,
                                    s.tags.isEmpty() ? "添加关键词，方便下次搜索" : s.tags,
                                    14,
                                    s.tags.isEmpty() ? SOFT : BERRY,
                                    false),
                            FULL,
                            48);
            pad(keywords, 18, 0);
            keywords.setCompoundDrawablesRelativeWithIntrinsicBounds(
                    new Glyph(c, "tag", 18, BERRY), null, new Glyph(c, "right", 16, SOFT), null);
            keywords.setCompoundDrawablePadding(dp(c, 9));
            click(keywords, "编辑关键词", () -> host.command("tags", s.id));
            add(page, divider(c), FULL, 1);
        }
        LinearLayout choices = add(page, row(c), FULL, 80);
        pad(choices, 10, 9);
        shareKey(choices, s, "chat", "发到 QQ", 2);
        shareKey(choices, s, "copy", "复制图片", 1);
        shareKey(choices, s, "save", Build.VERSION.SDK_INT >= 29 ? "存相册" : "另存为", 4);
        shareKey(choices, s, "share", "分享", 3);
        if (!floating && !landscape(c)) {
            TextView hint =
                    add(
                            page,
                            single(c, "点图操作 · " + Hub.ACTIONS[hub.tap()] + "  ›", 13, SOFT, false),
                            FULL,
                            40);
            hint.setGravity(Gravity.CENTER);
            click(hint, null, () -> host.command("tap", 0));
        }
    }

    private void shareKey(LinearLayout parent, Sticker s, String glyph, String title, int mode) {
        LinearLayout item = add(parent, col(c), 0, FULL, 1);
        item.setGravity(Gravity.CENTER);
        item.setBackground(ripple(c, mode == 2 ? BERRY : 0, 15));
        add(item, icon(c, glyph, 22, mode == 2 ? PAPER : TEXT), 26, 27);
        TextView l = add(item, single(c, title, 13, mode == 2 ? PAPER : TEXT, true), FULL, 21);
        l.setGravity(Gravity.CENTER);
        click(item, title, () -> perform(s, mode));
    }
}
