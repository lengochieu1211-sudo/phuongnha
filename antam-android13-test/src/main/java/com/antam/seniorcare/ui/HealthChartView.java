package com.antam.seniorcare.ui;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.DashPathEffect;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Shader;
import android.view.View;

import java.util.ArrayList;
import java.util.List;

/**
 * Polished medical trend chart with smooth vertical gradient area fill,
 * subtle safe-range shading, crisp white-ringed data points, and zero label clipping.
 */
public class HealthChartView extends View {
    private final List<Integer> values = new ArrayList<>();
    private final List<String> labels = new ArrayList<>();
    private int lineColor = Color.parseColor("#DC2626");
    private int minY = 40;
    private int maxY = 140;
    private int safeLow = 60;
    private int safeHigh = 100;
    private String unit = "bpm";

    private final Paint gridPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint safePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint linePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint fillPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint dotFillPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint dotRingPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint textPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint valTextPaint = new Paint(Paint.ANTI_ALIAS_FLAG);

    public HealthChartView(Context context) {
        super(context);
        gridPaint.setColor(Color.parseColor("#E2E8F0"));
        gridPaint.setStrokeWidth(2f);
        gridPaint.setPathEffect(new DashPathEffect(new float[]{8f, 6f}, 0));

        safePaint.setColor(Color.parseColor("#1415803D"));
        safePaint.setStyle(Paint.Style.FILL);

        linePaint.setStyle(Paint.Style.STROKE);
        linePaint.setStrokeWidth(6.5f);
        linePaint.setStrokeCap(Paint.Cap.ROUND);
        linePaint.setStrokeJoin(Paint.Join.ROUND);

        fillPaint.setStyle(Paint.Style.FILL);

        dotFillPaint.setStyle(Paint.Style.FILL);
        dotRingPaint.setColor(Color.WHITE);
        dotRingPaint.setStyle(Paint.Style.FILL);

        textPaint.setColor(Color.parseColor("#64748B"));
        textPaint.setTextSize(UiHelper.dp(context, 11));

        valTextPaint.setColor(Color.parseColor("#0F172A"));
        valTextPaint.setTextSize(UiHelper.dp(context, 11));
        valTextPaint.setFakeBoldText(true);
    }

    public void setChartData(List<Integer> vals, List<String> timeLabels,
                             int color, int minY, int maxY, int safeLow, int safeHigh, String unit) {
        this.values.clear();
        this.labels.clear();
        if (vals != null) this.values.addAll(vals);
        if (timeLabels != null) this.labels.addAll(timeLabels);
        this.lineColor = color;
        this.minY = minY;
        this.maxY = maxY;
        this.safeLow = safeLow;
        this.safeHigh = safeHigh;
        this.unit = unit;
        invalidate();
    }

    @Override
    protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        int w = getWidth();
        int h = getHeight();
        if (w <= 0 || h <= 0) return;

        float left = UiHelper.dp(getContext(), 38);
        float right = w - UiHelper.dp(getContext(), 20);
        float top = UiHelper.dp(getContext(), 22);
        float bottom = h - UiHelper.dp(getContext(), 26);
        float chartW = Math.max(10f, right - left);
        float chartH = Math.max(10f, bottom - top);

        // Safe zone band
        float ySafeTop = mapY(safeHigh, top, chartH);
        float ySafeBot = mapY(safeLow, top, chartH);
        canvas.drawRect(left, ySafeTop, right, ySafeBot, safePaint);

        // Horizontal grid lines & Y axis labels
        int steps = 3;
        for (int i = 0; i <= steps; i++) {
            int val = minY + (maxY - minY) * i / steps;
            float y = mapY(val, top, chartH);
            canvas.drawLine(left, y, right, y, gridPaint);
            canvas.drawText(String.valueOf(val), UiHelper.dp(getContext(), 4), y + 8f, textPaint);
        }
        if (unit != null && !unit.isEmpty()) {
            canvas.drawText(unit, UiHelper.dp(getContext(), 4), top - UiHelper.dp(getContext(), 6), textPaint);
        }

        if (values.isEmpty()) {
            canvas.drawText("Chưa có dữ liệu biểu đồ", left + 20, top + chartH / 2f, textPaint);
            return;
        }

        linePaint.setColor(lineColor);
        dotFillPaint.setColor(lineColor);
        int topAlpha = (lineColor & 0x00FFFFFF) | 0x38000000;
        int botAlpha = (lineColor & 0x00FFFFFF) | 0x03000000;
        fillPaint.setShader(new LinearGradient(0, top, 0, bottom, topAlpha, botAlpha, Shader.TileMode.CLAMP));

        int n = values.size();
        Path linePath = new Path();
        Path fillPath = new Path();

        for (int i = 0; i < n; i++) {
            float x = (n == 1) ? (left + chartW / 2f) : (left + (chartW * i) / (n - 1));
            float y = mapY(values.get(i), top, chartH);
            if (i == 0) {
                linePath.moveTo(x, y);
                fillPath.moveTo(x, bottom);
                fillPath.lineTo(x, y);
            } else {
                linePath.lineTo(x, y);
                fillPath.lineTo(x, y);
            }
        }
        float lastX = (n == 1) ? (left + chartW / 2f) : right;
        fillPath.lineTo(lastX, bottom);
        fillPath.close();

        canvas.drawPath(fillPath, fillPaint);
        canvas.drawPath(linePath, linePaint);

        // Draw crisp white-ringed points & clamped value/time labels
        for (int i = 0; i < n; i++) {
            float x = (n == 1) ? (left + chartW / 2f) : (left + (chartW * i) / (n - 1));
            float y = mapY(values.get(i), top, chartH);
            canvas.drawCircle(x, y, 10.5f, dotRingPaint);
            canvas.drawCircle(x, y, 7.0f, dotFillPaint);
            if (i == 0 || i == n - 1 || n <= 6) {
                String vStr = String.valueOf(values.get(i));
                float tw = valTextPaint.measureText(vStr);
                float tx = Math.max(left, Math.min(w - tw - 6f, x - tw / 2f));
                float ty = Math.max(UiHelper.dp(getContext(), 13), y - 16f);
                canvas.drawText(vStr, tx, ty, valTextPaint);
            }
            if (i < labels.size() && (i == 0 || i == n - 1 || i == n / 2)) {
                String tStr = labels.get(i);
                float tw = textPaint.measureText(tStr);
                float tx = Math.max(left, Math.min(w - tw - 6f, x - tw / 2f));
                canvas.drawText(tStr, tx, h - UiHelper.dp(getContext(), 6), textPaint);
            }
        }
    }

    private float mapY(int val, float top, float chartH) {
        float clamped = Math.max(minY, Math.min(maxY, val));
        float ratio = (clamped - minY) / (float) Math.max(1, maxY - minY);
        return top + chartH * (1f - ratio);
    }
}
