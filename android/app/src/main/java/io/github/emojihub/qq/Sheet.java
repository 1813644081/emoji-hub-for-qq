package io.github.emojihub.qq;

import static io.github.emojihub.qq.Ui.*;

import android.app.Dialog;
import android.content.*;
import android.graphics.*;
import android.graphics.drawable.ColorDrawable;
import android.view.*;
import android.widget.*;

import java.io.File;
import java.util.function.Consumer;

final class Sheet {
    final MainActivity c;
    final Dialog dialog;
    final LinearLayout body, footer, root;
    final TextView title;
    final ScrollView scroll;
    TextView primary;
    Runnable dismissed;
    Consumer<Runnable> onOption;

    Sheet(MainActivity activity, String name) {
        c = activity;
        dialog = new Dialog(c, android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        Window window = dialog.getWindow();
        window.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        window.setGravity(Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL);
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
        window.setDimAmount(.28f);
        root = col(c);
        root.setBackground(bg(c, PAPER, 23));
        root.setClipToOutline(true);
        pad(root, 0, 6, 0, 16);
        LinearLayout top = add(root, row(c), FULL, 53);
        pad(top, 20, 0, 9, 0);
        title = add(top, single(c, name, 19, TEXT, true), 0, FULL, 1);
        add(top, action(c, "close", "关闭", this::close), 44, 44);
        scroll =
                new ScrollView(c) {
                    @Override
                    protected void onMeasure(int w, int h) {
                        int cap = Math.max(dp(c, 110), height(c) - dp(c, 206));
                        super.onMeasure(
                                w,
                                MeasureSpec.makeMeasureSpec(
                                        Math.min(cap, MeasureSpec.getSize(h)), MeasureSpec.AT_MOST));
                    }
                };
        scroll.setClipToPadding(false);
        scroll.setVerticalScrollBarEnabled(true);
        body = col(c);
        pad(body, 15, 0, 15, 5);
        scroll.addView(body, new ScrollView.LayoutParams(FULL, WRAP));
        add(root, scroll, FULL, WRAP, 1);
        footer = add(root, row(c), FULL, 60);
        pad(footer, 18, 10, 18, 0);
        footer.setVisibility(View.GONE);
        dialog.setContentView(root);
        dialog.setCanceledOnTouchOutside(true);
        dialog.setOnDismissListener(d -> {
            if (c.sheet == this) c.sheet = null;
            if (c.sheet == null) FloatingService.suspendButton(false);
            if (dismissed != null) dismissed.run();
        });
    }

    void show() {
        if (!c.active()) return;
        if (c.sheet != null && c.sheet != this) c.sheet.close();
        c.sheet = this;
        FloatingService.suspendButton(true);
        dialog.show();
        resize();
    }

    void resize() {
        dialog.getWindow().setLayout(Math.min(width(c) - dp(c, 12), dp(c, 560)), WRAP);
    }

    void close() {
        dialog.dismiss();
    }

    void choose(Runnable action) {
        Runnable next =
                () -> {
                    close();
                    action.run();
                };
        if (onOption == null) next.run();
        else onOption.accept(next);
    }

    TextView note(String value) {
        TextView label = add(body, text(c, value, 14, SOFT, false), FULL, WRAP);
        label.setLineSpacing(dp(c, 3), 1f);
        pad(label, 5, 5, 5, 11);
        return label;
    }

    void separator() {
        space(body, 5);
        add(body, divider(c), FULL, 1);
        space(body, 5);
    }

    EditText field(String name, String hint, String current, int limit) {
        TextView label = add(body, single(c, name, 14, TEXT, true), FULL, 34);
        pad(label, 3, 0);
        EditText e = add(body, input(c, hint, limit), FULL, 48);
        e.setText(current);
        e.setSelection(e.length());
        space(body, 8);
        return e;
    }

    LinearLayout option(String symbol, String label, String hint, Runnable action) {
        LinearLayout line = add(body, row(c), FULL, WRAP);
        line.setMinimumHeight(dp(c, hint == null ? 51 : 63));
        pad(line, 5, 8);
        line.setBackground(ripple(c, 0, 14));
        int color = "bin".equals(symbol) ? BERRY : TEXT;
        ImageView left = add(line, icon(c, symbol, 22, BERRY), 36, 36);
        left.setBackground(bg(c, ROSE, 12));
        space(line, 13);
        LinearLayout words = add(line, col(c), 0, WRAP, 1);
        add(words, text(c, label, 16, color, false), FULL, WRAP);
        if (hint != null) {
            space(words, 3);
            add(words, text(c, hint, 13, SOFT, false), FULL, WRAP);
        }
        add(line, icon(c, "right", 16, MUTED), 24, 22);
        click(line, label, () -> choose(action));
        return line;
    }

    LinearLayout coverRow(String label, String hint, File file, String key) {
        LinearLayout row = add(body, row(c), FULL, 61);
        pad(row, 5, 0);
        row.setBackground(ripple(c, 0, 13));
        ImageView cover =
                new ImageView(c) {
                    boolean loaded;

                    @Override
                    protected void onDraw(Canvas canvas) {
                        super.onDraw(canvas);
                        if (!loaded && file != null) {
                            loaded = true;
                            post(() -> {
                                if (isAttachedToWindow())
                                    Pictures.bind(this, file, key, dp(c, 55), false);
                            });
                        }
                    }
                };
        cover.setBackground(bg(c, WASH, 11));
        cover.setScaleType(ImageView.ScaleType.FIT_CENTER);
        pad(cover, 3, 3);
        if (file == null) cover.setImageDrawable(new Glyph(c, "pack", 24, BERRY));
        add(row, cover, 46, 46);
        space(row, 12);
        LinearLayout words = add(row, col(c), 0, WRAP, 1);
        add(words, single(c, label, 16, TEXT, true), FULL, 24);
        add(words, single(c, hint, 13, SOFT, false), FULL, 20);
        return row;
    }

    void buttons(String other, Runnable alt, String label, Runnable action) {
        footer.setVisibility(View.VISIBLE);
        if (other != null) {
            add(footer, button(c, other, null, false, alt), 0, FULL, 1);
            space(footer, 10);
        }
        primary = add(footer, button(c, label, null, true, action), 0, FULL, other == null ? 1 : 1.35f);
    }

    void ok(String label, Runnable action) {
        buttons(null, null, label, action);
    }
}
