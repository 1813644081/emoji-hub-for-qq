package io.github.emojihub.qq;

import android.app.*;
import android.content.*;
import android.content.res.ColorStateList;
import android.graphics.*;
import android.graphics.drawable.*;
import android.os.Build;
import android.text.*;
import android.view.*;
import android.view.inputmethod.InputMethodManager;
import android.widget.*;

import java.util.*;

final class Ui {
    static final int BERRY = 0xffbd3654, ROSE = 0xfffcecf0, TEXT = 0xff20202a, SOFT = 0xff656576;
    static final int MUTED = 0xff797988, LINE = 0xffe9e9ee, WASH = 0xfff5f5f8, PAPER = Color.WHITE;
    static final int FULL = ViewGroup.LayoutParams.MATCH_PARENT,
            WRAP = ViewGroup.LayoutParams.WRAP_CONTENT;

    static int dp(Context c, int d) {
        return Math.round(d * c.getResources().getDisplayMetrics().density);
    }

    static int units(Context c, int px) {
        return Math.round(px / c.getResources().getDisplayMetrics().density);
    }

    static boolean landscape(Context c) {
        return c.getResources().getConfiguration().orientation == 2;
    }

    static int width(Context c) {
        return c.getResources().getDisplayMetrics().widthPixels;
    }

    static int height(Context c) {
        return c.getResources().getDisplayMetrics().heightPixels;
    }

    static int px(Context c, int d) {
        return d < 0 ? d : dp(c, d);
    }

    static TextView text(Context c, String value, int sp, int color, boolean bold) {
        TextView t = new TextView(c);
        t.setText(value);
        t.setTextSize(sp);
        t.setTextColor(color);
        t.setGravity(Gravity.CENTER_VERTICAL);
        if (bold) t.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        t.setIncludeFontPadding(false);
        return t;
    }

    static TextView single(Context c, String value, int sp, int color, boolean bold) {
        TextView t = text(c, value, sp, color, bold);
        t.setMaxLines(1);
        t.setEllipsize(TextUtils.TruncateAt.END);
        return t;
    }

    static LinearLayout row(Context c) {
        LinearLayout l = new LinearLayout(c);
        l.setOrientation(LinearLayout.HORIZONTAL);
        l.setGravity(Gravity.CENTER_VERTICAL);
        return l;
    }

    static LinearLayout col(Context c) {
        LinearLayout l = new LinearLayout(c);
        l.setOrientation(LinearLayout.VERTICAL);
        return l;
    }

    static <T extends View> T add(LinearLayout l, T child, int w, int h) {
        return add(l, child, w, h, 0);
    }

    static <T extends View> T add(LinearLayout l, T child, int w, int h, float weight) {
        child.setLayoutParams(
                new LinearLayout.LayoutParams(px(l.getContext(), w), px(l.getContext(), h), weight));
        l.addView(child);
        return child;
    }

    static void frame(FrameLayout parent, View child, int width, int height, int gravity, int edge) {
        Context c = parent.getContext();
        FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(px(c, width), px(c, height), gravity);
        int p = dp(c, edge);
        lp.setMargins(p, p, p, p);
        parent.addView(child, lp);
    }

    static void space(LinearLayout l, int d) {
        add(
                l,
                new Space(l.getContext()),
                l.getOrientation() == LinearLayout.VERTICAL ? 1 : d,
                l.getOrientation() == LinearLayout.VERTICAL ? d : 1);
    }

    static void pad(View view, int h, int v) {
        pad(view, h, v, h, v);
    }

    static void pad(View view, int l, int t, int r, int b) {
        Context c = view.getContext();
        view.setPadding(dp(c, l), dp(c, t), dp(c, r), dp(c, b));
    }

    static GradientDrawable bg(Context c, int color, int radius) {
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(color);
        shape.setCornerRadius(dp(c, radius));
        return shape;
    }

    static Drawable ripple(Context c, int color, int radius) {
        return new RippleDrawable(
                ColorStateList.valueOf(color == BERRY ? 0x24ffffff : 0x16a13150),
                bg(c, color, radius),
                bg(c, PAPER, radius));
    }

    static void click(View v, String desc, Runnable cb) {
        if (desc != null) v.setContentDescription(desc);
        v.setClickable(true);
        v.setFocusable(true);
        v.setOnClickListener(ignored -> cb.run());
    }

    static ImageView icon(Context c, String name, int size, int color) {
        ImageView icon = new ImageView(c);
        icon.setImageDrawable(new Glyph(c, name, size, color));
        icon.setScaleType(ImageView.ScaleType.CENTER);
        return icon;
    }

    static ImageView action(Context c, String name, String desc, Runnable cb) {
        ImageView b = icon(c, name, 23, TEXT);
        b.setBackground(ripple(c, 0, 16));
        click(b, desc, cb);
        b.setTooltipText(desc);
        return b;
    }

    static TextView button(Context c, String value, String glyph, boolean primary, Runnable cb) {
        int color = primary ? PAPER : BERRY;
        TextView t = single(c, value, 15, color, true);
        t.setGravity(Gravity.CENTER);
        pad(t, 12, 0);
        if (glyph != null) {
            t.setCompoundDrawablesRelativeWithIntrinsicBounds(
                    new Glyph(c, glyph, 18, color), null, null, null);
            t.setCompoundDrawablePadding(dp(c, 6));
        }
        t.setBackground(ripple(c, primary ? BERRY : ROSE, 14));
        click(t, null, cb);
        return t;
    }

    static EditText input(Context c, String hint, int limit) {
        EditText e = new EditText(c);
        e.setHint(hint);
        e.setTextSize(16);
        e.setTextColor(TEXT);
        e.setHintTextColor(MUTED);
        e.setSingleLine(true);
        e.setBackground(bg(c, WASH, 14));
        e.setGravity(Gravity.CENTER_VERTICAL);
        e.setFilters(new InputFilter[] {new InputFilter.LengthFilter(limit)});
        pad(e, 14, 0);
        return e;
    }

    static void keyboard(EditText e, boolean show) {
        InputMethodManager im = e.getContext().getSystemService(InputMethodManager.class);
        if (show) {
            e.requestFocus();
            e.postDelayed(
                    () -> {
                        if (e.isAttachedToWindow())
                            im.showSoftInput(e, InputMethodManager.SHOW_IMPLICIT);
                    },
                    120);
        } else {
            im.hideSoftInputFromWindow(e.getWindowToken(), 0);
            e.clearFocus();
        }
    }

    static View divider(Context c) {
        View v = new View(c);
        v.setBackgroundColor(LINE);
        return v;
    }

    static void insets(View v) {
        v.setOnApplyWindowInsetsListener((view, i) -> {
            int l, t, r, b;
            if (Build.VERSION.SDK_INT >= 30) {
                Insets p =
                        i.getInsets(
                                WindowInsets.Type.systemBars()
                                        | WindowInsets.Type.displayCutout()
                                        | WindowInsets.Type.ime());
                l = p.left;
                t = p.top;
                r = p.right;
                b = p.bottom;
            } else {
                l = i.getSystemWindowInsetLeft();
                t = i.getSystemWindowInsetTop();
                r = i.getSystemWindowInsetRight();
                b = i.getSystemWindowInsetBottom();
            }
            view.setPadding(l, t, r, b);
            return i;
        });
    }

    static final class Glyph extends Drawable {
        final String name;
        final int size;
        final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);

        Glyph(Context c, String name, int size, int color) {
            this.name = name;
            this.size = dp(c, size);
            p.setColor(color);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeCap(Paint.Cap.ROUND);
            p.setStrokeJoin(Paint.Join.ROUND);
            p.setStrokeWidth(1.85f);
        }

        @Override
        public int getIntrinsicWidth() {
            return size;
        }

        @Override
        public int getIntrinsicHeight() {
            return size;
        }

        @Override
        public void draw(Canvas c) {
            Rect r = getBounds();
            c.save();
            c.translate(r.left, r.top);
            c.scale(r.width() / 24f, r.height() / 24f);
            Path a = new Path();
            switch (name) {
                case "plus":
                    line(c, 5, 12, 19, 12);
                    line(c, 12, 5, 12, 19);
                    break;
                case "more":
                    for (int i = 0; i < 3; i++) dot(c, 5 + i * 7, 12, 1.65f);
                    break;
                case "close":
                    line(c, 6, 6, 18, 18);
                    line(c, 18, 6, 6, 18);
                    break;
                case "down":
                    path(c, 6, 9, 12, 15, 18, 9);
                    break;
                case "back":
                    path(c, 14, 5, 7, 12, 14, 19);
                    break;
                case "right":
                    path(c, 9, 5, 16, 12, 9, 19);
                    break;
                case "check":
                    path(c, 4, 12, 10, 18, 20, 6);
                    break;
                case "search":
                    c.drawCircle(10.25f, 10.25f, 7.2f, p);
                    line(c, 15.5f, 15.5f, 21, 21);
                    break;
                case "grid":
                    for (int x : new int[] {3, 13})
                        for (int y : new int[] {3, 13})
                            c.drawRoundRect(x, y, x + 7.7f, y + 7.7f, 2, 2, p);
                    break;
                case "smile":
                    c.drawCircle(12, 12, 9.25f, p);
                    line(c, 9, 9, 9, 10);
                    line(c, 15, 9, 15, 10);
                    arc(c, 7.8f, 11, 16.2f, 17, 22, 136);
                    break;
                case "heart":
                case "filled":
                    a.moveTo(12, 21);
                    a.cubicTo(10, 19, 2.5f, 14, 2.5f, 8.6f);
                    a.cubicTo(2.5f, 2.5f, 9, 1.8f, 12, 6);
                    a.cubicTo(15, 1.8f, 21.5f, 2.5f, 21.5f, 8.6f);
                    a.cubicTo(21.5f, 14, 14, 19, 12, 21);
                    a.close();
                    if (name.equals("filled")) p.setStyle(Paint.Style.FILL);
                    c.drawPath(a, p);
                    p.setStyle(Paint.Style.STROKE);
                    break;
                case "clock":
                    c.drawCircle(12, 12, 9, p);
                    path(c, 12, 6.5f, 12, 12, 16, 14.5f);
                    break;
                case "bubble":
                    c.drawRoundRect(3, 3, 21, 21, 6, 6, p);
                    c.drawCircle(15, 9, 2.8f, p);
                    line(c, 7, 16, 13, 16);
                    break;
                case "pack":
                    path(c, 3, 8, 12, 3, 21, 8, 21, 17, 12, 22, 3, 17, 3, 8, 12, 13, 21, 8);
                    line(c, 12, 13, 12, 21);
                    line(c, 7.5f, 5.5f, 16.5f, 10.5f);
                    break;
                case "image":
                    c.drawRoundRect(3, 3, 21, 21, 4, 4, p);
                    c.drawCircle(9, 9, 2, p);
                    path(c, 4, 18, 9, 13, 12, 16, 16, 11, 21, 16);
                    break;
                case "export":
                    path(c, 4, 11, 4, 20, 20, 20, 20, 11);
                    line(c, 12, 14, 12, 3);
                    path(c, 7, 8, 12, 3, 17, 8);
                    break;
                case "save":
                    path(c, 4, 15, 4, 20, 20, 20, 20, 15);
                    line(c, 12, 3, 12, 15);
                    path(c, 7, 10, 12, 15, 17, 10);
                    break;
                case "copy":
                    c.drawRoundRect(8, 8, 21, 21, 3, 3, p);
                    path(c, 5, 16, 3, 16, 3, 3, 16, 3, 16, 5);
                    break;
                case "chat":
                    a.moveTo(8, 18);
                    a.lineTo(3, 21);
                    a.lineTo(4.5f, 15);
                    a.quadTo(-2, 3, 12, 3);
                    a.quadTo(22, 3, 22, 11);
                    a.quadTo(22, 20, 8, 18);
                    c.drawPath(a, p);
                    dot(c, 9, 10.6f, 1.1f);
                    dot(c, 15, 10.6f, 1.1f);
                    break;
                case "share":
                    line(c, 8, 10.5f, 16, 6);
                    line(c, 8, 13.5f, 16, 18);
                    c.drawCircle(5, 12, 3, p);
                    c.drawCircle(18, 5, 3, p);
                    c.drawCircle(18, 19, 3, p);
                    break;
                case "edit":
                    path(c, 4, 20, 5, 15, 16.5f, 3.5f, 20.5f, 7.5f, 9, 19, 4, 20);
                    line(c, 14, 6, 18, 10);
                    break;
                case "pin":
                    path(c, 9, 4, 15, 4, 15, 11, 19, 15, 5, 15, 9, 11, 9, 4);
                    line(c, 7, 4, 17, 4);
                    line(c, 12, 15, 12, 22);
                    break;
                case "bin":
                    line(c, 3, 6, 21, 6);
                    line(c, 9, 3, 15, 3);
                    path(c, 6, 6, 7, 21, 17, 21, 18, 6);
                    line(c, 10, 10, 10, 17);
                    line(c, 14, 10, 14, 17);
                    break;
                case "tag":
                    path(c, 3, 4, 3, 12, 12, 21, 21, 12, 12, 3, 3, 3);
                    dot(c, 8, 8, 1.5f);
                    break;
                case "adjust":
                    line(c, 3, 7, 10, 7);
                    line(c, 16, 7, 21, 7);
                    c.drawCircle(13, 7, 2.8f, p);
                    line(c, 3, 17, 6, 17);
                    line(c, 12, 17, 21, 17);
                    c.drawCircle(9, 17, 2.8f, p);
                    break;
                case "info":
                    c.drawCircle(12, 12, 9, p);
                    dot(c, 12, 8, 1);
                    line(c, 12, 11, 12, 16);
                    break;
            }
            c.restore();
        }

        void arc(Canvas c, float l, float t, float r, float b, int a, int len) {
            c.drawArc(l, t, r, b, a, len, false, p);
        }

        void dot(Canvas c, float x, float y, float radius) {
            p.setStyle(Paint.Style.FILL);
            c.drawCircle(x, y, radius, p);
            p.setStyle(Paint.Style.STROKE);
        }

        void line(Canvas c, float x, float y, float w, float h) {
            c.drawLine(x, y, w, h, p);
        }

        void path(Canvas c, float... xy) {
            Path path = new Path();
            path.moveTo(xy[0], xy[1]);
            for (int i = 2; i < xy.length; i += 2) path.lineTo(xy[i], xy[i + 1]);
            c.drawPath(path, p);
        }

        @Override
        public void setAlpha(int a) {
            p.setAlpha(a);
        }

        @Override
        public void setColorFilter(ColorFilter f) {
            p.setColorFilter(f);
        }

        @Override
        public int getOpacity() {
            return PixelFormat.TRANSLUCENT;
        }
    }

    /** Friendly, local empty state with a folded pack and a sticker lifting off it. */
    static final class EmptyArt extends View {
        final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        final Drawable mark;

        EmptyArt(Context c) {
            super(c);
            mark = c.getDrawable(R.drawable.hub_icon);
        }

        @Override
        protected void onDraw(Canvas canvas) {
            float factor = Math.min(getWidth() / 188f, getHeight() / 124f);
            canvas.save();
            canvas.translate(getWidth() / 2f, getHeight() / 2f);
            canvas.scale(factor, factor);
            p.setColor(0xfffdf1f4);
            canvas.drawOval(-79, -48, 80, 55, p);
            canvas.save();
            canvas.rotate(-14);
            p.setColor(0xfff5bfc9);
            canvas.drawRoundRect(-47, -42, 21, 34, 12, 12, p);
            p.setColor(0xffffd9e1);
            canvas.drawRoundRect(-47, -30, 36, 34, 9, 9, p);
            canvas.restore();
            canvas.save();
            canvas.rotate(12, 15, -3);
            p.setColor(0x0f803448);
            canvas.drawRoundRect(-21, -37, 54, 40, 17, 17, p);
            p.setColor(PAPER);
            canvas.drawRoundRect(-23, -41, 52, 34, 17, 17, p);
            mark.setBounds(-15, -33, 44, 26);
            mark.draw(canvas);
            canvas.restore();
            p.setColor(0xffefb043);
            p.setStrokeWidth(4);
            p.setStrokeCap(Paint.Cap.ROUND);
            canvas.drawLine(-68, -33, -68, -17, p);
            canvas.drawLine(-76, -25, -60, -25, p);
            p.setColor(0xffdd7691);
            canvas.drawCircle(68, 24, 4, p);
            p.setColor(0xfff9bf63);
            canvas.drawCircle(51, -47, 3, p);
            canvas.restore();
        }
    }

    private Ui() {}
}
