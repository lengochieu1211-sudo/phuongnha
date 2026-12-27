package com.antam.seniorcare.ui;

import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

/**
 * Cohesive Clinical Material 3 Design System for "An Tâm Cao Tuổi":
 * - Calm medical teal + clean slate surfaces + high-contrast senior-readable typography
 * - Native RippleDrawable tactile feedback on all buttons & chips
 * - Reusable cards, card headers with status pills, left-accent callouts, rounded progress bars,
 *   hairline dividers, key-value rows, and 2-column paired form inputs.
 */
public class UiHelper {

    // Core Brand & Surface Tokens
    public static final int COLOR_PRIMARY      = Color.parseColor("#0F766E");
    public static final int COLOR_PRIMARY_DARK = Color.parseColor("#0D5E57");
    public static final int COLOR_PRIMARY_SOFT = Color.parseColor("#CCFBF1");
    public static final int COLOR_MINT_BG      = Color.parseColor("#F0FDFA");
    public static final int COLOR_BG           = Color.parseColor("#F4F7F9");
    public static final int COLOR_CARD         = Color.parseColor("#FFFFFF");
    public static final int COLOR_SURFACE_SUB  = Color.parseColor("#F8FAFC");

    // Typography & Border Tokens
    public static final int COLOR_TEXT         = Color.parseColor("#0F172A");
    public static final int COLOR_MUTED        = Color.parseColor("#475569");
    public static final int COLOR_SUBTLE       = Color.parseColor("#64748B");
    public static final int COLOR_BORDER       = Color.parseColor("#E2E8F0");
    public static final int COLOR_DIVIDER      = Color.parseColor("#EDF2F7");

    // Semantic Status Tokens
    public static final int COLOR_DANGER       = Color.parseColor("#DC2626");
    public static final int COLOR_DANGER_SOFT  = Color.parseColor("#FEF2F2");
    public static final int COLOR_DANGER_LINE  = Color.parseColor("#FECACA");
    public static final int COLOR_WARN         = Color.parseColor("#B45309");
    public static final int COLOR_WARN_SOFT    = Color.parseColor("#FFFBEB");
    public static final int COLOR_WARN_LINE    = Color.parseColor("#FDE68A");
    public static final int COLOR_SUCCESS      = Color.parseColor("#15803D");
    public static final int COLOR_SUCCESS_SOFT = Color.parseColor("#F0FDF4");
    public static final int COLOR_SUCCESS_LINE = Color.parseColor("#BBF7D0");
    public static final int COLOR_BLUE         = Color.parseColor("#0369A1");
    public static final int COLOR_BLUE_SOFT    = Color.parseColor("#F0F9FF");
    public static final int COLOR_BLUE_LINE    = Color.parseColor("#BAE6FD");
    public static final int COLOR_INDIGO       = Color.parseColor("#4F46E5");

    public static int dp(Context ctx, int dp) {
        return Math.round(TypedValue.applyDimension(
                TypedValue.COMPLEX_UNIT_DIP, dp, ctx.getResources().getDisplayMetrics()));
    }

    public static GradientDrawable roundedRect(int fillColor, int radiusPx, int strokeColor, int strokePx) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(fillColor);
        d.setCornerRadius(radiusPx);
        if (strokePx > 0) {
            d.setStroke(strokePx, strokeColor);
        }
        return d;
    }

    public static GradientDrawable gradientHeader(int startColor, int endColor) {
        GradientDrawable d = new GradientDrawable(
                GradientDrawable.Orientation.TL_BR, new int[]{startColor, endColor});
        return d;
    }

    public static Drawable rippleRect(int fillColor, int rippleColor, int radiusPx, int strokeColor, int strokePx) {
        GradientDrawable content = roundedRect(fillColor, radiusPx, strokeColor, strokePx);
        GradientDrawable mask = roundedRect(Color.WHITE, radiusPx, 0, 0);
        return new RippleDrawable(ColorStateList.valueOf(rippleColor), content, mask);
    }

    public static LinearLayout createCard(Context ctx) {
        return createCard(ctx, COLOR_CARD, COLOR_BORDER);
    }

    public static LinearLayout createCard(Context ctx, int bgColor, int borderColor) {
        LinearLayout card = new LinearLayout(ctx);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setBackground(roundedRect(bgColor, dp(ctx, 18), borderColor, dp(ctx, 1)));
        int p = dp(ctx, 16);
        card.setPadding(p, p, p, p);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(ctx, 12);
        card.setLayoutParams(lp);
        card.setElevation(dp(ctx, 2));
        return card;
    }

    public static TextView createSectionTitle(Context ctx, String text) {
        TextView tv = new TextView(ctx);
        tv.setText(text);
        tv.setTextSize(17);
        tv.setTypeface(null, Typeface.BOLD);
        tv.setTextColor(COLOR_TEXT);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(ctx, 8);
        tv.setLayoutParams(lp);
        return tv;
    }

    public static LinearLayout createCardHeader(Context ctx, String title, String badgeText, int badgeBg, int badgeColor) {
        LinearLayout row = createHorizontalRow(ctx);
        LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        rlp.bottomMargin = dp(ctx, 8);
        row.setLayoutParams(rlp);

        TextView tv = new TextView(ctx);
        tv.setText(title);
        tv.setTextSize(17);
        tv.setTypeface(null, Typeface.BOLD);
        tv.setTextColor(COLOR_TEXT);
        tv.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        row.addView(tv);

        if (badgeText != null && !badgeText.isEmpty()) {
            row.addView(createBadge(ctx, badgeText, badgeBg, badgeColor));
        }
        return row;
    }

    public static TextView createFieldLabel(Context ctx, String text) {
        TextView tv = new TextView(ctx);
        tv.setText(text);
        tv.setTextSize(13);
        tv.setTypeface(null, Typeface.BOLD);
        tv.setTextColor(COLOR_MUTED);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(ctx, 4);
        lp.bottomMargin = dp(ctx, 2);
        tv.setLayoutParams(lp);
        return tv;
    }

    public static TextView createBodyText(Context ctx, String text, int sizeSp, int color) {
        TextView tv = new TextView(ctx);
        tv.setText(text);
        tv.setTextSize(sizeSp);
        tv.setTextColor(color);
        tv.setLineSpacing(4f, 1.18f);
        return tv;
    }

    public static TextView createBadge(Context ctx, String text, int bgColor, int textColor) {
        TextView tv = new TextView(ctx);
        tv.setText(text);
        tv.setTextSize(12);
        tv.setTypeface(null, Typeface.BOLD);
        tv.setTextColor(textColor);
        tv.setBackground(roundedRect(bgColor, dp(ctx, 20), 0, 0));
        tv.setPadding(dp(ctx, 10), dp(ctx, 4), dp(ctx, 10), dp(ctx, 4));
        return tv;
    }

    public static Button createPrimaryButton(Context ctx, String text, String hexBg) {
        int bg = Color.parseColor(hexBg);
        Button btn = new Button(ctx);
        btn.setText(text);
        btn.setAllCaps(false);
        btn.setTextSize(15);
        btn.setTypeface(null, Typeface.BOLD);
        btn.setTextColor(Color.WHITE);
        btn.setBackground(rippleRect(bg, Color.parseColor("#44FFFFFF"), dp(ctx, 14), 0, 0));
        btn.setPadding(dp(ctx, 16), dp(ctx, 12), dp(ctx, 16), dp(ctx, 12));
        btn.setMinimumHeight(dp(ctx, 48));
        btn.setStateListAnimator(null);
        btn.setElevation(dp(ctx, 1));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(ctx, 6);
        lp.bottomMargin = dp(ctx, 4);
        btn.setLayoutParams(lp);
        return btn;
    }

    public static Button createOutlineButton(Context ctx, String text, int strokeColor) {
        Button btn = new Button(ctx);
        btn.setText(text);
        btn.setAllCaps(false);
        btn.setTextSize(15);
        btn.setTypeface(null, Typeface.BOLD);
        btn.setTextColor(strokeColor);
        int ripple = (strokeColor & 0x00FFFFFF) | 0x22000000;
        btn.setBackground(rippleRect(Color.WHITE, ripple, dp(ctx, 14), strokeColor, dp(ctx, 1)));
        btn.setPadding(dp(ctx, 14), dp(ctx, 10), dp(ctx, 14), dp(ctx, 10));
        btn.setMinimumHeight(dp(ctx, 48));
        btn.setStateListAnimator(null);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(ctx, 6);
        lp.bottomMargin = dp(ctx, 4);
        btn.setLayoutParams(lp);
        return btn;
    }

    public static Button createChipButton(Context ctx, String text, int bgColor, int textColor) {
        Button btn = new Button(ctx);
        btn.setText(text);
        btn.setAllCaps(false);
        btn.setTextSize(13);
        btn.setTypeface(null, Typeface.BOLD);
        btn.setTextColor(textColor);
        int ripple = (textColor & 0x00FFFFFF) | 0x26000000;
        btn.setBackground(rippleRect(bgColor, ripple, dp(ctx, 20), 0, 0));
        btn.setPadding(dp(ctx, 14), dp(ctx, 6), dp(ctx, 14), dp(ctx, 6));
        btn.setMinHeight(dp(ctx, 48));
        btn.setMinimumHeight(dp(ctx, 48));
        btn.setMinWidth(0);
        btn.setMinimumWidth(0);
        btn.setStateListAnimator(null);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.rightMargin = dp(ctx, 8);
        btn.setLayoutParams(lp);
        return btn;
    }

    public static EditText createInput(Context ctx, String hint, String initialVal) {
        EditText et = new EditText(ctx);
        et.setHint(hint);
        if (initialVal != null) et.setText(initialVal);
        et.setTextSize(16);
        et.setMinimumHeight(dp(ctx, 48));
        et.setTextColor(COLOR_TEXT);
        et.setHintTextColor(Color.parseColor("#64748B"));
        et.setBackground(roundedRect(COLOR_SURFACE_SUB, dp(ctx, 12), COLOR_BORDER, dp(ctx, 1)));
        et.setPadding(dp(ctx, 12), dp(ctx, 11), dp(ctx, 12), dp(ctx, 11));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(ctx, 2);
        lp.bottomMargin = dp(ctx, 8);
        et.setLayoutParams(lp);
        return et;
    }

    public static LinearLayout createCalloutBox(Context ctx, String title, String body, int bgColor, int accentColor) {
        LinearLayout outer = new LinearLayout(ctx);
        outer.setOrientation(LinearLayout.HORIZONTAL);
        outer.setBackground(roundedRect(bgColor, dp(ctx, 12), (accentColor & 0x00FFFFFF) | 0x44000000, dp(ctx, 1)));
        LinearLayout.LayoutParams olp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        olp.topMargin = dp(ctx, 8);
        olp.bottomMargin = dp(ctx, 8);
        outer.setLayoutParams(olp);

        View bar = new View(ctx);
        bar.setBackground(roundedRect(accentColor, dp(ctx, 4), 0, 0));
        LinearLayout.LayoutParams blp = new LinearLayout.LayoutParams(dp(ctx, 4), ViewGroup.LayoutParams.MATCH_PARENT);
        blp.leftMargin = dp(ctx, 8);
        blp.topMargin = dp(ctx, 10);
        blp.bottomMargin = dp(ctx, 10);
        bar.setLayoutParams(blp);
        outer.addView(bar);

        LinearLayout inner = new LinearLayout(ctx);
        inner.setOrientation(LinearLayout.VERTICAL);
        inner.setPadding(dp(ctx, 12), dp(ctx, 10), dp(ctx, 12), dp(ctx, 10));
        inner.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        if (title != null && !title.isEmpty()) {
            TextView t = createBodyText(ctx, title, 14, accentColor);
            t.setTypeface(null, Typeface.BOLD);
            inner.addView(t);
        }
        if (body != null && !body.isEmpty()) {
            TextView b = createBodyText(ctx, body, 13, COLOR_TEXT);
            b.setPadding(0, dp(ctx, 3), 0, 0);
            inner.addView(b);
        }
        outer.addView(inner);
        return outer;
    }

    public static View createRoundedProgressBar(Context ctx, int percent, int fillColor) {
        int clamped = Math.max(0, Math.min(100, percent));
        FrameLayout track = new FrameLayout(ctx);
        int h = dp(ctx, 10);
        track.setBackground(roundedRect(COLOR_BORDER, h / 2, 0, 0));
        LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, h);
        tlp.topMargin = dp(ctx, 6);
        tlp.bottomMargin = dp(ctx, 4);
        track.setLayoutParams(tlp);

        LinearLayout barRow = new LinearLayout(ctx);
        barRow.setOrientation(LinearLayout.HORIZONTAL);
        barRow.setLayoutParams(new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        View filled = new View(ctx);
        filled.setBackground(roundedRect(fillColor, h / 2, 0, 0));
        filled.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, Math.max(clamped, clamped > 0 ? 4 : 0)));
        barRow.addView(filled);

        View empty = new View(ctx);
        empty.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, Math.max(0, 100 - clamped)));
        barRow.addView(empty);

        track.addView(barRow);
        return track;
    }

    public static LinearLayout createKeyValueRow(Context ctx, String label, String value, int valueColor) {
        LinearLayout row = createHorizontalRow(ctx);
        row.setPadding(0, dp(ctx, 6), 0, dp(ctx, 6));
        TextView l = createBodyText(ctx, label, 14, COLOR_MUTED);
        l.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        row.addView(l);

        TextView v = createBodyText(ctx, value, 15, valueColor);
        v.setTypeface(null, Typeface.BOLD);
        v.setGravity(Gravity.END);
        row.addView(v);
        return row;
    }

    public static LinearLayout createTwoColRow(Context ctx, View left, View right) {
        LinearLayout row = createHorizontalRow(ctx);
        if (ctx.getResources().getConfiguration().screenWidthDp <= 360
                || ctx.getResources().getConfiguration().fontScale >= 1.3f) {
            row.setOrientation(LinearLayout.VERTICAL);
            row.addView(left, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
            row.addView(right, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
            return row;
        }
        row.setGravity(Gravity.TOP);
        LinearLayout.LayoutParams lpL = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        lpL.rightMargin = dp(ctx, 6);
        left.setLayoutParams(lpL);

        LinearLayout.LayoutParams lpR = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        lpR.leftMargin = dp(ctx, 6);
        right.setLayoutParams(lpR);

        row.addView(left);
        row.addView(right);
        return row;
    }

    public static LinearLayout createLabeledFieldColumn(Context ctx, String label, View field) {
        LinearLayout col = new LinearLayout(ctx);
        col.setOrientation(LinearLayout.VERTICAL);
        col.addView(createFieldLabel(ctx, label));
        col.addView(field);
        return col;
    }

    public static View createDivider(Context ctx) {
        View v = new View(ctx);
        v.setBackgroundColor(COLOR_DIVIDER);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(ctx, 1));
        lp.topMargin = dp(ctx, 4);
        lp.bottomMargin = dp(ctx, 4);
        v.setLayoutParams(lp);
        return v;
    }

    public static View createSpacer(Context ctx, int heightDp) {
        View v = new View(ctx);
        v.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(ctx, heightDp)));
        return v;
    }

    public static LinearLayout createHorizontalRow(Context ctx) {
        LinearLayout row = new LinearLayout(ctx);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        return row;
    }
}
