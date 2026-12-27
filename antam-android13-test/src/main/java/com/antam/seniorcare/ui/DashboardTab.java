package com.antam.seniorcare.ui;

import android.app.AlertDialog;
import android.graphics.Color;
import android.graphics.Typeface;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.engine.HealthAnalyzer;
import com.antam.seniorcare.model.HealthAnalysisResult;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.UserProfile;

import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Date;
import java.util.List;
import java.util.Locale;

public class DashboardTab {

    public static View build(MainActivity activity) {
        ScrollView scroll = new ScrollView(activity);
        scroll.setBackgroundColor(UiHelper.COLOR_BG);

        LinearLayout root = new LinearLayout(activity);
        root.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 14);
        root.setPadding(p, p, p, UiHelper.dp(activity, 24));

        DatabaseHelper db = DatabaseHelper.getInstance(activity);
        PrefsManager prefs = new PrefsManager(activity);
        UserProfile profile = prefs.loadProfile();
        HealthReading latest = db.getLatestReading();
        HealthAnalysisResult analysis = HealthAnalyzer.analyze(latest, profile);

        // 1. Hero Wellness Summary Card
        int bannerBg, bannerBorder, accentColor, pillBg;
        boolean hasVitals = analysis.hasAcuteMeasurements;
        boolean stale = latest == null || System.currentTimeMillis() - latest.timestamp > 15 * 60_000L;
        String statusLabel;
        if (analysis.overallLevel == HealthAnalysisResult.Level.CRITICAL) {
            bannerBg = UiHelper.COLOR_DANGER_SOFT;
            bannerBorder = UiHelper.COLOR_DANGER_LINE;
            accentColor = UiHelper.COLOR_DANGER;
            pillBg = Color.parseColor("#FEE2E2");
            statusLabel = "Cần xử lý ngay";
        } else if (analysis.overallLevel == HealthAnalysisResult.Level.WARNING) {
            bannerBg = UiHelper.COLOR_WARN_SOFT;
            bannerBorder = UiHelper.COLOR_WARN_LINE;
            accentColor = UiHelper.COLOR_WARN;
            pillBg = Color.parseColor("#FEF3C7");
            statusLabel = "Cần theo dõi";
        } else {
            bannerBg = UiHelper.COLOR_CARD;
            bannerBorder = UiHelper.COLOR_BORDER;
            accentColor = !hasVitals || stale ? UiHelper.COLOR_MUTED : UiHelper.COLOR_PRIMARY;
            pillBg = !hasVitals || stale ? UiHelper.COLOR_SURFACE_SUB : UiHelper.COLOR_SUCCESS_SOFT;
            statusLabel = !hasVitals ? "Thiếu dữ liệu" : stale ? "Dữ liệu cũ" : "Chưa thấy cảnh báo";
        }

        LinearLayout heroCard = UiHelper.createCard(activity, bannerBg, bannerBorder);
        LinearLayout heroTop = UiHelper.createHorizontalRow(activity);

        LinearLayout heroLeft = new LinearLayout(activity);
        heroLeft.setOrientation(LinearLayout.VERTICAL);
        heroLeft.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        LinearLayout greetRow = UiHelper.createHorizontalRow(activity);
        TextView greeting = UiHelper.createBodyText(activity,
                "Xin chào" + (profile.fullName.isEmpty() ? "" : ", " + profile.fullName) + (profile.age > 0 ? " (" + profile.age + " tuổi)" : ""), 14, UiHelper.COLOR_MUTED);
        greeting.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        greetRow.addView(greeting);
        heroLeft.addView(greetRow);

        TextView headline = new TextView(activity);
        headline.setText(!hasVitals ? "Chưa có chỉ số đo" : stale ? "Chỉ số đã lưu, chưa có dữ liệu mới" : cleanEmojiPrefix(analysis.headline));
        headline.setTextSize(20);
        headline.setTypeface(null, Typeface.BOLD);
        headline.setTextColor(analysis.overallLevel == HealthAnalysisResult.Level.NORMAL ? UiHelper.COLOR_TEXT : accentColor);
        headline.setPadding(0, UiHelper.dp(activity, 4), UiHelper.dp(activity, 8), UiHelper.dp(activity, 6));
        heroLeft.addView(headline);

        LinearLayout pillRow = new LinearLayout(activity);
        pillRow.setOrientation(LinearLayout.HORIZONTAL);
        pillRow.addView(UiHelper.createBadge(activity, statusLabel, pillBg,
                analysis.overallLevel == HealthAnalysisResult.Level.NORMAL && hasVitals && !stale ? UiHelper.COLOR_SUCCESS : accentColor));
        heroLeft.addView(pillRow);
        heroTop.addView(heroLeft);

        // Circular Wellness Score Ring
        LinearLayout scoreCircle = new LinearLayout(activity);
        scoreCircle.setOrientation(LinearLayout.VERTICAL);
        scoreCircle.setGravity(Gravity.CENTER);
        int sz = UiHelper.dp(activity, 68);
        scoreCircle.setLayoutParams(new LinearLayout.LayoutParams(sz, sz));
        scoreCircle.setBackground(UiHelper.roundedRect(
                analysis.overallLevel == HealthAnalysisResult.Level.NORMAL ? UiHelper.COLOR_MINT_BG : Color.WHITE,
                sz / 2, accentColor, UiHelper.dp(activity, 3)));

        TextView scoreNum = new TextView(activity);
        scoreNum.setText(!hasVitals || stale ? "—" : analysis.wellnessScore < 0 ? "—" : String.valueOf(analysis.wellnessScore));
        scoreNum.setTextSize(22);
        scoreNum.setTypeface(null, Typeface.BOLD);
        scoreNum.setTextColor(accentColor);
        scoreNum.setGravity(Gravity.CENTER);
        scoreCircle.addView(scoreNum);

        TextView scoreLbl = new TextView(activity);
        scoreLbl.setText("điểm");
        scoreLbl.setTextSize(10);
        scoreLbl.setTypeface(null, Typeface.BOLD);
        scoreLbl.setTextColor(UiHelper.COLOR_SUBTLE);
        scoreLbl.setGravity(Gravity.CENTER);
        scoreCircle.addView(scoreLbl);
        heroTop.addView(scoreCircle);

        heroCard.addView(heroTop);

        String sourceText = (latest != null)
                ? "Nguồn: " + latest.source + "  •  Cập nhật " +
                  new SimpleDateFormat("HH:mm dd/MM", Locale.getDefault()).format(new Date(latest.timestamp))
                : "Chưa có dữ liệu từ đồng hồ";
        if (latest != null && latest.batteryPercent >= 0) {
            sourceText += "  •  Pin " + latest.batteryPercent + "%";
        }
        TextView srcTv = UiHelper.createBodyText(activity, sourceText, 12, UiHelper.COLOR_SUBTLE);
        srcTv.setPadding(0, UiHelper.dp(activity, 10), 0, UiHelper.dp(activity, 6));
        heroCard.addView(srcTv);
        heroCard.addView(UiHelper.createBodyText(activity, "Chỉ số tham khảo, không dùng để chẩn đoán hoặc thay thế cấp cứu.", 13, UiHelper.COLOR_MUTED));

        Button speakBtn = UiHelper.createPrimaryButton(activity, "Nghe đọc kết quả", "#0F766E");
        speakBtn.setOnClickListener(v -> activity.speakAloud(!hasVitals || stale ? "Chưa có chỉ số mới để đánh giá." : analysis.speechSummary));

        Button syncBtn = UiHelper.createOutlineButton(activity, "Đồng bộ ngay", UiHelper.COLOR_BLUE);
        syncBtn.setOnClickListener(v -> activity.syncHealthConnectNow());

        heroCard.addView(UiHelper.createTwoColRow(activity, speakBtn, syncBtn));
        root.addView(heroCard);

        // 2. Big Vitals 2x2 Grid (High-contrast senior-readable clinical tiles)
        int hrColor = getHrStatusColor(latest, profile);
        String hrBadge = getHrBadgeText(latest, profile);
        int spo2Color = getSpo2StatusColor(latest, profile);
        String spo2Badge = getSpo2BadgeText(latest, profile);

        LinearLayout row1 = UiHelper.createHorizontalRow(activity);
        row1.setGravity(Gravity.TOP);
        row1.addView(buildVitalTile(activity,
                "NHỊP TIM",
                latest != null && latest.heartRate > 0 ? String.valueOf(latest.heartRate) : "--",
                "nhịp/phút (bpm)",
                hrBadge, hrColor, true));
        row1.addView(buildVitalTile(activity,
                "OXY MÁU (SpO2)",
                latest != null && latest.spo2 > 0 ? latest.spo2 + "%" : "--",
                "an toàn ≥ 95%",
                spo2Badge, spo2Color, false));
        root.addView(row1);

        int bpColor = getBpStatusColor(latest, profile);
        String bpBadge = getBpBadgeText(latest, profile);
        String bpVal = (latest != null && latest.systolicBp > 0)
                ? latest.systolicBp + "/" + latest.diastolicBp : "--/--";
        String sleepVal = (latest != null && latest.sleepHours > 0)
                ? String.format(Locale.US, "%.1f giờ", latest.sleepHours) : "--";
        String sleepBadge = (latest != null && latest.sleepHours > 0)
                ? (latest.sleepHours >= 6.5 ? "Đủ giấc" : "Ngủ ít")
                : "Chưa đo";
        int sleepColor = (latest != null && latest.sleepHours > 0 && latest.sleepHours < 6.0)
                ? UiHelper.COLOR_WARN : UiHelper.COLOR_INDIGO;

        LinearLayout row2 = UiHelper.createHorizontalRow(activity);
        row2.setGravity(Gravity.TOP);
        row2.addView(buildVitalTile(activity,
                "HUYẾT ÁP",
                bpVal,
                "mmHg • Thở: " + (latest != null && latest.respiratoryRate > 0 ? latest.respiratoryRate + "/ph" : "--"),
                bpBadge, bpColor, true));
        row2.addView(buildVitalTile(activity,
                "GIẤC NGỦ",
                sleepVal,
                "đêm qua • " + (latest != null ? latest.caloriesBurned : 0) + " kcal",
                sleepBadge, sleepColor, false));
        root.addView(row2);

        // 3. Steps Progress Card
        int steps = latest != null ? latest.steps : 0;
        int goal = Math.max(1000, profile.stepGoal);
        int pct = Math.min(100, (int) Math.round(steps * 100.0 / goal));
        int stepColor = pct >= 80 ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_PRIMARY;

        LinearLayout stepsCard = UiHelper.createCard(activity);
        stepsCard.addView(UiHelper.createCardHeader(activity,
                "Vận động hôm nay",
                pct + "% mục tiêu",
                pct >= 80 ? UiHelper.COLOR_SUCCESS_SOFT : UiHelper.COLOR_MINT_BG,
                stepColor));

        LinearLayout stepNumRow = UiHelper.createHorizontalRow(activity);
        TextView stepNum = new TextView(activity);
        stepNum.setText(String.format(Locale.getDefault(), "%,d", steps));
        stepNum.setTextSize(28);
        stepNum.setTypeface(null, Typeface.BOLD);
        stepNum.setTextColor(UiHelper.COLOR_TEXT);
        stepNumRow.addView(stepNum);

        TextView stepGoalTv = UiHelper.createBodyText(activity,
                String.format(Locale.getDefault(), "  / %,d bước", goal), 15, UiHelper.COLOR_SUBTLE);
        stepNumRow.addView(stepGoalTv);
        stepsCard.addView(stepNumRow);

        stepsCard.addView(UiHelper.createRoundedProgressBar(activity, pct, stepColor));
        root.addView(stepsCard);

        // 4. Clinical Findings & Personalized Advice Card
        LinearLayout adviceCard = UiHelper.createCard(activity);
        adviceCard.addView(UiHelper.createCardHeader(activity,
                "Phân tích & Tư vấn sức khỏe",
                analysis.findings.size() + " ghi nhận",
                UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY));

        for (int i = 0; i < analysis.findings.size(); i++) {
            String f = analysis.findings.get(i);
            TextView tv = UiHelper.createBodyText(activity, f, 14, UiHelper.COLOR_TEXT);
            tv.setPadding(0, UiHelper.dp(activity, 5), 0, UiHelper.dp(activity, 5));
            adviceCard.addView(tv);
            if (i < analysis.findings.size() - 1) {
                adviceCard.addView(UiHelper.createDivider(activity));
            }
        }

        if (!analysis.recommendations.isEmpty()) {
            StringBuilder recBody = new StringBuilder();
            for (int i = 0; i < analysis.recommendations.size(); i++) {
                if (i > 0) recBody.append("\n");
                recBody.append("• ").append(analysis.recommendations.get(i));
            }
            adviceCard.addView(UiHelper.createCalloutBox(activity,
                    "Lời khuyên dành cho bác",
                    recBody.toString(),
                    UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY));
        }
        root.addView(adviceCard);

        // 5. Heart Rate & SpO2 Trend Charts
        List<HealthReading> recent = db.getRecentReadings(12);
        Collections.reverse(recent);
        List<Integer> hrVals = new ArrayList<>();
        List<String> hrTimes = new ArrayList<>();
        List<Integer> spo2Vals = new ArrayList<>();
        List<String> spo2Times = new ArrayList<>();
        SimpleDateFormat fmt = new SimpleDateFormat("HH:mm", Locale.getDefault());
        for (HealthReading r : recent) {
            String t = fmt.format(new Date(r.timestamp));
            if (r.heartRate > 0) {
                hrVals.add(r.heartRate);
                hrTimes.add(t);
            }
            if (r.spo2 > 0) {
                spo2Vals.add(r.spo2);
                spo2Times.add(t);
            }
        }

        LinearLayout chartCard = UiHelper.createCard(activity);
        chartCard.addView(UiHelper.createCardHeader(activity,
                "Xu hướng Nhịp tim & SpO2",
                recent.size() + " lần đo",
                UiHelper.COLOR_BLUE_SOFT, UiHelper.COLOR_BLUE));

        chartCard.addView(UiHelper.createFieldLabel(activity, "Nhịp tim (bpm) — vùng xanh là ngưỡng an toàn 60–100"));
        HealthChartView hrChart = new HealthChartView(activity);
        hrChart.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, UiHelper.dp(activity, 155)));
        hrChart.setChartData(hrVals, hrTimes, UiHelper.COLOR_DANGER, 40, 150, 60, 100, "bpm");
        chartCard.addView(hrChart);

        chartCard.addView(UiHelper.createDivider(activity));
        chartCard.addView(UiHelper.createFieldLabel(activity, "Oxy máu SpO2 (%) — vùng xanh là ngưỡng an toàn 95–100%"));
        HealthChartView spo2Chart = new HealthChartView(activity);
        spo2Chart.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, UiHelper.dp(activity, 145)));
        spo2Chart.setChartData(spo2Vals, spo2Times, UiHelper.COLOR_BLUE, 82, 100, 95, 100, "%");
        chartCard.addView(spo2Chart);
        root.addView(chartCard);

        // 6. Manual Entry Action
        Button manualBtn = UiHelper.createOutlineButton(activity,
                "Nhập chỉ số đo thủ công (Tim / SpO2 / Huyết áp)", UiHelper.COLOR_PRIMARY);
        manualBtn.setOnClickListener(v -> showManualEntryDialog(activity, latest));
        root.addView(manualBtn);

        scroll.addView(root);
        return scroll;
    }

    private static View buildVitalTile(MainActivity ctx, String label, String value, String sub,
                                       String badgeText, int accentColor, boolean leftCol) {
        LinearLayout tile = new LinearLayout(ctx);
        tile.setOrientation(LinearLayout.VERTICAL);
        tile.setBackground(UiHelper.roundedRect(Color.WHITE, UiHelper.dp(ctx, 16), UiHelper.COLOR_BORDER, UiHelper.dp(ctx, 1)));
        tile.setElevation(UiHelper.dp(ctx, 2));

        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        lp.bottomMargin = UiHelper.dp(ctx, 10);
        if (leftCol) lp.rightMargin = UiHelper.dp(ctx, 5);
        else lp.leftMargin = UiHelper.dp(ctx, 5);
        tile.setLayoutParams(lp);

        // Crisp top color accent strip
        View accentStrip = new View(ctx);
        accentStrip.setBackground(UiHelper.roundedRect(accentColor, UiHelper.dp(ctx, 3), 0, 0));
        LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(UiHelper.dp(ctx, 36), UiHelper.dp(ctx, 4));
        slp.leftMargin = UiHelper.dp(ctx, 14);
        slp.topMargin = UiHelper.dp(ctx, 12);
        accentStrip.setLayoutParams(slp);
        tile.addView(accentStrip);

        LinearLayout body = new LinearLayout(ctx);
        body.setOrientation(LinearLayout.VERTICAL);
        body.setPadding(UiHelper.dp(ctx, 14), UiHelper.dp(ctx, 8), UiHelper.dp(ctx, 14), UiHelper.dp(ctx, 14));

        TextView lbl = UiHelper.createBodyText(ctx, label, 11, UiHelper.COLOR_SUBTLE);
        lbl.setTypeface(null, Typeface.BOLD);
        lbl.setLetterSpacing(0.05f);
        body.addView(lbl);

        TextView val = new TextView(ctx);
        val.setText(value);
        val.setTextSize(29);
        val.setTypeface(null, Typeface.BOLD);
        val.setTextColor(UiHelper.COLOR_TEXT);
        val.setPadding(0, UiHelper.dp(ctx, 2), 0, UiHelper.dp(ctx, 2));
        body.addView(val);

        TextView subTv = UiHelper.createBodyText(ctx, sub, 12, UiHelper.COLOR_SUBTLE);
        subTv.setPadding(0, 0, 0, UiHelper.dp(ctx, 6));
        body.addView(subTv);

        LinearLayout badgeWrap = new LinearLayout(ctx);
        badgeWrap.setOrientation(LinearLayout.HORIZONTAL);
        int softBg = (accentColor & 0x00FFFFFF) | 0x1A000000;
        badgeWrap.addView(UiHelper.createBadge(ctx, badgeText, softBg, accentColor));
        body.addView(badgeWrap);

        tile.addView(body);
        return tile;
    }

    private static String cleanEmojiPrefix(String text) {
        if (text == null) return "";
        return text.replaceAll("^[\\u2600-\\u27BF\\uD83C-\\uDBFF\\uDC00-\\uDFFF\\uFE0F\\s]+", "").trim();
    }

    private static int getHrStatusColor(HealthReading r, UserProfile p) {
        if (r == null || r.heartRate <= 0) return UiHelper.COLOR_SUBTLE;
        if (r.heartRate < p.hrMinAlert || r.heartRate >= p.hrCriticalHigh) return UiHelper.COLOR_DANGER;
        if (r.heartRate > p.hrMaxAlert) return UiHelper.COLOR_WARN;
        return UiHelper.COLOR_SUCCESS;
    }

    private static String getHrBadgeText(HealthReading r, UserProfile p) {
        if (r == null || r.heartRate <= 0) return "Chưa đo";
        if (r.heartRate < p.hrMinAlert) return "Tim chậm";
        if (r.heartRate >= p.hrCriticalHigh) return "Nguy hiểm";
        if (r.heartRate > p.hrMaxAlert) return "Hơi cao";
        return "Ổn định";
    }

    private static int getSpo2StatusColor(HealthReading r, UserProfile p) {
        if (r == null || r.spo2 <= 0) return UiHelper.COLOR_SUBTLE;
        if (r.spo2 < p.spo2Critical) return UiHelper.COLOR_DANGER;
        if (r.spo2 < p.spo2Warn) return UiHelper.COLOR_WARN;
        return UiHelper.COLOR_BLUE;
    }

    private static String getSpo2BadgeText(HealthReading r, UserProfile p) {
        if (r == null || r.spo2 <= 0) return "Chưa đo";
        if (r.spo2 < p.spo2Critical) return "Tụt oxy";
        if (r.spo2 < p.spo2Warn) return "Theo dõi";
        return "Tốt";
    }

    private static int getBpStatusColor(HealthReading r, UserProfile p) {
        if (r == null || r.systolicBp <= 0) return UiHelper.COLOR_SUBTLE;
        if (r.systolicBp >= p.bpSysAlert || r.systolicBp < 90) return UiHelper.COLOR_DANGER;
        if (r.systolicBp >= 140 || r.diastolicBp >= 90) return UiHelper.COLOR_WARN;
        return UiHelper.COLOR_PRIMARY;
    }

    private static String getBpBadgeText(HealthReading r, UserProfile p) {
        if (r == null || r.systolicBp <= 0) return "Chưa đo";
        if (r.systolicBp >= p.bpSysAlert) return "Rất cao";
        if (r.systolicBp < 90) return "Huyết áp thấp";
        if (r.systolicBp >= 140 || r.diastolicBp >= 90) return "Hơi cao";
        return "Ổn định";
    }

    private static void showManualEntryDialog(MainActivity activity, HealthReading prev) {
        LinearLayout form = new LinearLayout(activity);
        form.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 18);
        form.setPadding(p, p, p, p);

        EditText etHr = UiHelper.createInput(activity, "vd: 74", "");
        etHr.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etSpo2 = UiHelper.createInput(activity, "vd: 97", "");
        etSpo2.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etSteps = UiHelper.createInput(activity, "vd: 3500", "");
        etSteps.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etSys = UiHelper.createInput(activity, "vd: 125", "");
        etSys.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etDia = UiHelper.createInput(activity, "vd: 80", "");
        etDia.setInputType(InputType.TYPE_CLASS_NUMBER);

        form.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Nhịp tim (bpm)", etHr),
                UiHelper.createLabeledFieldColumn(activity, "Oxy máu SpO2 (%)", etSpo2)));
        form.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Huyết áp trên", etSys),
                UiHelper.createLabeledFieldColumn(activity, "Huyết áp dưới", etDia)));
        form.addView(UiHelper.createFieldLabel(activity, "Số bước chân hôm nay"));
        form.addView(etSteps);

        ScrollView sv = new ScrollView(activity);
        sv.addView(form);

        AlertDialog entryDialog = new AlertDialog.Builder(activity)
                .setTitle("Nhập chỉ số sức khỏe")
                .setView(sv)
                .setPositiveButton("Lưu & Phân tích", null)
                .setNegativeButton("Hủy", null).create();
        entryDialog.show();
        entryDialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
                    int hr = parseIntSafe(etHr.getText().toString(), 0);
                    int spo2 = parseIntSafe(etSpo2.getText().toString(), 0);
                    int steps = parseIntSafe(etSteps.getText().toString(), -1);
                    if (etSteps.getText().toString().trim().isEmpty()) steps = 0;
                    if (steps < 0 || steps > 200000) { etSteps.setError("Số bước 0–200000"); return; }
                    int sys = parseIntSafe(etSys.getText().toString(), 0);
                    int dia = parseIntSafe(etDia.getText().toString(), 0);

                    if (!etHr.getText().toString().trim().isEmpty() && (hr < 25 || hr > 240)) {
                        Toast.makeText(activity, "Nhịp tim cần nằm trong khoảng 25–240 bpm!", Toast.LENGTH_LONG).show();
                        return;
                    }
                    if (!etSpo2.getText().toString().trim().isEmpty() && (spo2 < 50 || spo2 > 100)) {
                        Toast.makeText(activity, "SpO2 cần nằm trong khoảng 50–100%!", Toast.LENGTH_LONG).show();
                        return;
                    }
                    if (!etSys.getText().toString().trim().isEmpty() && (sys < 60 || sys > 260)) {
                        Toast.makeText(activity, "Huyết áp tâm thu cần trong khoảng 60–260 mmHg!", Toast.LENGTH_LONG).show();
                        return;
                    }
                    if (!etDia.getText().toString().trim().isEmpty() && (dia < 35 || dia > 160)) {
                        Toast.makeText(activity, "Huyết áp tâm trương cần trong khoảng 35–160 mmHg!", Toast.LENGTH_LONG).show();
                        return;
                    }

                    if (hr == 0 && spo2 == 0 && sys == 0 && dia == 0 && etSteps.getText().toString().trim().isEmpty()) {
                        Toast.makeText(activity, "Nhập ít nhất một chỉ số đo.", Toast.LENGTH_LONG).show(); return;
                    }
                    if ((sys == 0) != (dia == 0) || (sys > 0 && sys <= dia)) {
                        Toast.makeText(activity, "Huyết áp cần đủ cả hai số, số trên lớn hơn số dưới.", Toast.LENGTH_LONG).show(); return;
                    }
                    HealthReading r = new HealthReading();
                    r.heartRate = hr;
                    r.spo2 = spo2;
                    r.steps = steps;
                    r.systolicBp = sys;
                    r.diastolicBp = dia;
                    r.sleepHours = 0;
                    r.respiratoryRate = 0;
                    r.caloriesBurned = 0;
                    r.source = "Nhập thủ công";
                    activity.onNewReadingRecorded(r, true);
                    Toast.makeText(activity, "Đã lưu chỉ số mới!", Toast.LENGTH_SHORT).show();
                    entryDialog.dismiss();
                });
    }

    private static int parseIntSafe(String s, int fallback) {
        try { return Integer.parseInt(s.trim()); } catch (Exception e) { return fallback; }
    }
}
