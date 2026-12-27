package com.antam.seniorcare.ui;

import android.app.AlertDialog;
import android.graphics.Color;
import android.graphics.Typeface;
import android.text.Editable;
import android.text.InputType;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.TextView;
import android.widget.Toast;

import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.data.VietnameseFoodCatalog;
import com.antam.seniorcare.engine.NutritionAnalyzer;
import com.antam.seniorcare.model.FoodItem;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.MealEntry;
import com.antam.seniorcare.model.UserProfile;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.List;
import java.util.Locale;

public class NutritionTab {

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
        List<MealEntry> meals = db.getTodayMeals();
        int waterMl = prefs.getTodayWaterMl();
        HealthReading latest = db.getLatestReading();

        NutritionAnalyzer.NutritionReport report = NutritionAnalyzer.analyze(meals, waterMl, latest, profile);

        // 1. Daily Nutrition 2x2 Summary Grid Card
        boolean hasWarn = !report.warnings.isEmpty();
        LinearLayout sumCard = UiHelper.createCard(activity);
        sumCard.addView(UiHelper.createCardHeader(activity,
                "Dinh dưỡng hôm nay",
                hasWarn ? report.warnings.size() + " lưu ý" : "Chưa có lưu ý",
                hasWarn ? UiHelper.COLOR_WARN_SOFT : UiHelper.COLOR_SUCCESS_SOFT,
                hasWarn ? UiHelper.COLOR_WARN : UiHelper.COLOR_SUCCESS));

        sumCard.addView(UiHelper.createBodyText(activity, report.summaryStatus, 14,
                hasWarn ? UiHelper.COLOR_WARN : UiHelper.COLOR_SUCCESS));
        sumCard.addView(UiHelper.createSpacer(activity, 10));

        int calPct = report.calorieTarget > 0 ? Math.min(100, (int) Math.round(report.totalCalories * 100.0 / report.calorieTarget)) : 0;
        int calColor = report.totalCalories > report.calorieTarget * 1.15 ? UiHelper.COLOR_WARN : UiHelper.COLOR_PRIMARY;

        int sodPct = report.sodiumLimitMg > 0 ? Math.min(100, (int) Math.round(report.totalSodiumMg * 100.0 / report.sodiumLimitMg)) : 0;
        int sodColor = report.totalSodiumMg > report.sodiumLimitMg ? UiHelper.COLOR_DANGER
                : (sodPct >= 80 ? UiHelper.COLOR_WARN : UiHelper.COLOR_SUCCESS);

        int sugPct = report.sugarLimitG > 0 ? Math.min(100, (int) Math.round(report.totalSugarG * 100.0 / report.sugarLimitG)) : 0;
        int sugColor = report.totalSugarG > report.sugarLimitG ? UiHelper.COLOR_DANGER
                : (sugPct >= 80 ? UiHelper.COLOR_WARN : UiHelper.COLOR_SUCCESS);

        int proPct = Math.min(100, (int) Math.round(report.totalProteinG * 100.0 / 60.0));

        LinearLayout gridRow1 = UiHelper.createTwoColRow(activity,
                buildMiniMacroTile(activity, "NĂNG LƯỢNG",
                        report.totalCalories + " / " + report.calorieTarget + " kcal", calPct, calColor),
                buildMiniMacroTile(activity, "MUỐI (NATRI)",
                        report.totalSodiumMg + " / " + report.sodiumLimitMg + " mg", sodPct, sodColor));
        sumCard.addView(gridRow1);
        sumCard.addView(UiHelper.createSpacer(activity, 8));

        LinearLayout gridRow2 = UiHelper.createTwoColRow(activity,
                buildMiniMacroTile(activity, "ĐƯỜNG",
                        String.format(Locale.US, "%.1f / %.0f g", report.totalSugarG, report.sugarLimitG), sugPct, sugColor),
                buildMiniMacroTile(activity, "ĐẠM & CHẤT XƠ",
                        String.format(Locale.US, "%.0fg đạm • %.0fg xơ", report.totalProteinG, report.totalFiberG), proPct, UiHelper.COLOR_INDIGO));
        sumCard.addView(gridRow2);

        sumCard.addView(UiHelper.createSpacer(activity, 10));
        Button addMealBtn = UiHelper.createPrimaryButton(activity, "Ghi nhận món vừa ăn (36+ món Việt)", "#0F766E");
        addMealBtn.setOnClickListener(v -> showAddMealDialog(activity));
        sumCard.addView(addMealBtn);
        root.addView(sumCard);

        // 2. Hydration Card
        int waterPct = report.waterTargetMl > 0 ? Math.min(100, (int) Math.round(waterMl * 100.0 / report.waterTargetMl)) : 0;
        LinearLayout waterCard = UiHelper.createCard(activity, UiHelper.COLOR_BLUE_SOFT, UiHelper.COLOR_BLUE_LINE);
        waterCard.addView(UiHelper.createCardHeader(activity,
                "Lượng nước uống",
                (waterMl / 250) + " ly (" + waterPct + "%)",
                Color.WHITE, UiHelper.COLOR_BLUE));

        TextView waterNum = new TextView(activity);
        waterNum.setText(waterMl + " / " + report.waterTargetMl + " ml");
        waterNum.setTextSize(22);
        waterNum.setTypeface(null, Typeface.BOLD);
        waterNum.setTextColor(UiHelper.COLOR_BLUE);
        waterCard.addView(waterNum);

        waterCard.addView(UiHelper.createRoundedProgressBar(activity, waterPct, UiHelper.COLOR_BLUE));
        waterCard.addView(UiHelper.createSpacer(activity, 6));

        Button addGlass = UiHelper.createPrimaryButton(activity, "+ 1 ly nước (250ml)", "#0369A1");
        addGlass.setOnClickListener(v -> {
            prefs.addWaterMl(250);
            activity.refreshCurrentTab();
            Toast.makeText(activity, "Đã ghi nhận thêm 1 ly nước 250ml.", Toast.LENGTH_SHORT).show();
        });

        Button minusGlass = UiHelper.createOutlineButton(activity, "- 1 ly (250ml)", UiHelper.COLOR_BLUE);
        minusGlass.setOnClickListener(v -> {
            prefs.addWaterMl(-250);
            activity.refreshCurrentTab();
        });

        waterCard.addView(UiHelper.createTwoColRow(activity, addGlass, minusGlass));
        root.addView(waterCard);

        // 3. Smart Diet + Watch Vitals Cross-Analysis Card
        LinearLayout analysisCard = UiHelper.createCard(activity);
        analysisCard.addView(UiHelper.createCardHeader(activity,
                "Phân tích nhật ký dinh dưỡng",
                "Cá nhân hóa",
                UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY));
        analysisCard.addView(UiHelper.createBodyText(activity,
                "Bệnh nền theo dõi: " + profile.getConditionsSummary(), 13, UiHelper.COLOR_SUBTLE));
        analysisCard.addView(UiHelper.createBodyText(activity,
                "Mục tiêu và thực đơn chỉ để tham khảo, không thay thế chế độ ăn do bác sĩ chỉ định.", 12, UiHelper.COLOR_MUTED));

        if (!report.warnings.isEmpty()) {
            StringBuilder wb = new StringBuilder();
            for (int i = 0; i < report.warnings.size(); i++) {
                if (i > 0) wb.append("\n");
                wb.append(report.warnings.get(i));
            }
            analysisCard.addView(UiHelper.createCalloutBox(activity,
                    "Điểm cần lưu ý", wb.toString(), UiHelper.COLOR_WARN_SOFT, UiHelper.COLOR_WARN));
        }

        if (!report.positiveNotes.isEmpty()) {
            StringBuilder pb = new StringBuilder();
            for (int i = 0; i < report.positiveNotes.size(); i++) {
                if (i > 0) pb.append("\n");
                pb.append(report.positiveNotes.get(i));
            }
            analysisCard.addView(UiHelper.createCalloutBox(activity,
                    "Điểm tích cực hôm nay", pb.toString(), UiHelper.COLOR_SUCCESS_SOFT, UiHelper.COLOR_SUCCESS));
        }

        Button readNutrition = UiHelper.createOutlineButton(activity, "Nghe đọc tư vấn dinh dưỡng", UiHelper.COLOR_PRIMARY);
        readNutrition.setOnClickListener(v -> {
            StringBuilder speech = new StringBuilder("Tư vấn dinh dưỡng hôm nay: " + report.summaryStatus + ". ");
            for (String w : report.warnings) {
                speech.append(w.replaceAll("[🔴🟠🟡💧🟢]", "")).append(" ");
            }
            activity.speakAloud(speech.toString());
        });
        analysisCard.addView(readNutrition);
        root.addView(analysisCard);

        // 4. Suggested Personalized Menu Card
        LinearLayout menuCard = UiHelper.createCard(activity, UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY_SOFT);
        menuCard.addView(UiHelper.createCardHeader(activity,
                "Thực đơn gợi ý cho bác",
                "Dễ tiêu",
                Color.WHITE, UiHelper.COLOR_PRIMARY));
        for (int i = 0; i < report.suggestedMenu.size(); i++) {
            TextView tv = UiHelper.createBodyText(activity, report.suggestedMenu.get(i), 14, UiHelper.COLOR_TEXT);
            tv.setPadding(0, UiHelper.dp(activity, 4), 0, UiHelper.dp(activity, 4));
            menuCard.addView(tv);
            if (i < report.suggestedMenu.size() - 1) {
                menuCard.addView(UiHelper.createDivider(activity));
            }
        }
        root.addView(menuCard);

        // 5. Today's Logged Meals List
        LinearLayout logCard = UiHelper.createCard(activity);
        logCard.addView(UiHelper.createCardHeader(activity,
                "Nhật ký bữa ăn hôm nay",
                meals.size() + " món",
                UiHelper.COLOR_SURFACE_SUB, UiHelper.COLOR_MUTED));

        if (meals.isEmpty()) {
            logCard.addView(UiHelper.createBodyText(activity,
                    "Chưa có món ăn nào hôm nay. Bấm 'Ghi nhận món vừa ăn' để hệ thống tự động tính Calo, Đường, Muối và cảnh báo tương tác sức khỏe.",
                    14, UiHelper.COLOR_MUTED));
        } else {
            SimpleDateFormat tf = new SimpleDateFormat("HH:mm", Locale.getDefault());
            for (int i = 0; i < meals.size(); i++) {
                MealEntry m = meals.get(i);
                LinearLayout row = UiHelper.createHorizontalRow(activity);
                row.setPadding(0, UiHelper.dp(activity, 6), 0, UiHelper.dp(activity, 6));

                LinearLayout info = new LinearLayout(activity);
                info.setOrientation(LinearLayout.VERTICAL);
                info.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

                LinearLayout metaRow = UiHelper.createHorizontalRow(activity);
                metaRow.addView(UiHelper.createBadge(activity, m.mealType, UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY));
                TextView timeTv = UiHelper.createBodyText(activity, "  " + tf.format(new Date(m.timestamp)), 12, UiHelper.COLOR_SUBTLE);
                metaRow.addView(timeTv);
                info.addView(metaRow);

                TextView nameTv = UiHelper.createBodyText(activity, m.foodName, 15, UiHelper.COLOR_TEXT);
                nameTv.setTypeface(null, Typeface.BOLD);
                nameTv.setPadding(0, UiHelper.dp(activity, 4), 0, UiHelper.dp(activity, 2));
                info.addView(nameTv);

                info.addView(UiHelper.createBodyText(activity,
                        m.calories + " kcal • Natri " + m.sodiumMg + "mg • Đường " +
                                String.format(Locale.US, "%.1fg", m.sugarG) + " • Đạm " +
                                String.format(Locale.US, "%.1fg", m.proteinG),
                        12, UiHelper.COLOR_SUBTLE));
                row.addView(info);

                Button del = UiHelper.createChipButton(activity, "Xóa", UiHelper.COLOR_DANGER_SOFT, UiHelper.COLOR_DANGER);
                LinearLayout.LayoutParams dlp = (LinearLayout.LayoutParams) del.getLayoutParams();
                dlp.rightMargin = 0;
                dlp.leftMargin = UiHelper.dp(activity, 8);
                del.setLayoutParams(dlp);
                del.setOnClickListener(v -> {
                    new AlertDialog.Builder(activity).setTitle("Xóa món ăn đã ghi?")
                            .setPositiveButton("Xóa", (d,w) -> { db.deleteMeal(m.id); activity.refreshCurrentTab(); })
                            .setNegativeButton("Hủy", null).show();
                });
                row.addView(del);
                logCard.addView(row);

                if (i < meals.size() - 1) {
                    logCard.addView(UiHelper.createDivider(activity));
                }
            }
        }
        root.addView(logCard);

        scroll.addView(root);
        return scroll;
    }

    private static LinearLayout buildMiniMacroTile(MainActivity ctx, String label, String value, int pct, int color) {
        LinearLayout tile = new LinearLayout(ctx);
        tile.setOrientation(LinearLayout.VERTICAL);
        tile.setBackground(UiHelper.roundedRect(UiHelper.COLOR_SURFACE_SUB, UiHelper.dp(ctx, 12), UiHelper.COLOR_BORDER, UiHelper.dp(ctx, 1)));
        int p = UiHelper.dp(ctx, 10);
        tile.setPadding(p, p, p, p);

        TextView lbl = UiHelper.createBodyText(ctx, label, 11, UiHelper.COLOR_SUBTLE);
        lbl.setTypeface(null, Typeface.BOLD);
        lbl.setLetterSpacing(0.04f);
        tile.addView(lbl);

        TextView val = UiHelper.createBodyText(ctx, value, 14, UiHelper.COLOR_TEXT);
        val.setTypeface(null, Typeface.BOLD);
        val.setPadding(0, UiHelper.dp(ctx, 3), 0, UiHelper.dp(ctx, 2));
        tile.addView(val);

        tile.addView(UiHelper.createRoundedProgressBar(ctx, pct, color));
        return tile;
    }

    private static void showAddMealDialog(MainActivity activity) {
        LinearLayout box = new LinearLayout(activity);
        box.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 16);
        box.setPadding(p, p, p, p);

        box.addView(UiHelper.createFieldLabel(activity, "Chọn bữa ăn"));
        Spinner mealTypeSp = new Spinner(activity);
        String[] types = {"Sáng", "Trưa", "Tối", "Phụ"};
        mealTypeSp.setAdapter(new ArrayAdapter<>(activity, android.R.layout.simple_spinner_dropdown_item, types));
        box.addView(mealTypeSp);

        EditText searchEt = UiHelper.createInput(activity, "Tìm món ăn (vd: phở, cháo, cá, cơm, sữa...)", "");
        box.addView(searchEt);

        LinearLayout listContainer = new LinearLayout(activity);
        listContainer.setOrientation(LinearLayout.VERTICAL);

        ScrollView listScroll = new ScrollView(activity);
        listScroll.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, UiHelper.dp(activity, 280)));
        listScroll.addView(listContainer);
        box.addView(listScroll);

        AlertDialog dialog = new AlertDialog.Builder(activity)
                .setTitle("Thêm món ăn hôm nay")
                .setView(box)
                .setNeutralButton("Tự nhập món khác", (d, w) -> showCustomMealDialog(activity, mealTypeSp.getSelectedItem().toString()))
                .setNegativeButton("Đóng", null)
                .create();

        Runnable renderList = () -> {
            listContainer.removeAllViews();
            List<FoodItem> items = VietnameseFoodCatalog.search(searchEt.getText().toString());
            for (FoodItem item : items) {
                LinearLayout row = new LinearLayout(activity);
                row.setOrientation(LinearLayout.VERTICAL);
                row.setBackground(UiHelper.rippleRect(
                        UiHelper.COLOR_SURFACE_SUB, Color.parseColor("#220F766E"),
                        UiHelper.dp(activity, 10), UiHelper.COLOR_BORDER, UiHelper.dp(activity, 1)));
                int rp = UiHelper.dp(activity, 10);
                row.setPadding(rp, rp, rp, rp);
                LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                rlp.bottomMargin = UiHelper.dp(activity, 6);
                row.setLayoutParams(rlp);

                TextView t = UiHelper.createBodyText(activity, item.name + " (" + item.servingDesc + ")", 15, UiHelper.COLOR_TEXT);
                t.setTypeface(null, Typeface.BOLD);
                row.addView(t);
                row.addView(UiHelper.createBodyText(activity,
                        item.calories + " kcal • Natri " + item.sodiumMg + "mg • Đường " + item.sugarG + "g • GI " + item.glycemicIndex,
                        12, UiHelper.COLOR_SUBTLE));
                row.setOnClickListener(v -> {
                    MealEntry entry = new MealEntry();
                    entry.mealType = mealTypeSp.getSelectedItem().toString();
                    entry.foodName = item.name;
                    entry.calories = item.calories;
                    entry.carbsG = item.carbsG;
                    entry.sugarG = item.sugarG;
                    entry.sodiumMg = item.sodiumMg;
                    entry.proteinG = item.proteinG;
                    entry.fiberG = item.fiberG;
                    entry.glycemicIndex = item.glycemicIndex;
                    entry.hasCaffeine = item.hasCaffeine;
                    DatabaseHelper.getInstance(activity).insertMeal(entry);
                    dialog.dismiss();
                    activity.refreshCurrentTab();
                    Toast.makeText(activity, "Đã thêm: " + item.name, Toast.LENGTH_SHORT).show();
                });
                listContainer.addView(row);
            }
        };

        renderList.run();
        searchEt.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) { renderList.run(); }
            @Override public void afterTextChanged(Editable s) {}
        });

        dialog.show();
    }

    private static void showCustomMealDialog(MainActivity activity, String mealType) {
        LinearLayout form = new LinearLayout(activity);
        form.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 16);
        form.setPadding(p, p, p, p);

        EditText etName = UiHelper.createInput(activity, "vd: Bún măng vịt", "");
        EditText etCal = UiHelper.createInput(activity, "vd: 350", "");
        etCal.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etSalt = UiHelper.createInput(activity, "vd: 500", "");
        etSalt.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etSugar = UiHelper.createInput(activity, "vd: 5", "");
        etSugar.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_FLAG_DECIMAL);

        form.addView(UiHelper.createFieldLabel(activity, "Tên món ăn"));
        form.addView(etName);
        form.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Calo (kcal)", etCal),
                UiHelper.createLabeledFieldColumn(activity, "Natri (mg)", etSalt)));
        form.addView(UiHelper.createFieldLabel(activity, "Đường (g)"));
        form.addView(etSugar);

        ScrollView mealScroll = new ScrollView(activity);
        mealScroll.addView(form);
        AlertDialog mealDialog = new AlertDialog.Builder(activity)
                .setTitle("Tự nhập món ăn (" + mealType + ")")
                .setView(mealScroll)
                .setPositiveButton("Lưu món", null)
                .setNegativeButton("Hủy", null).create();
        mealDialog.show();
        mealDialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
                    String name = etName.getText().toString().trim();
                    if (name.isEmpty()) { etName.setError("Nhập tên món"); return; }
                    MealEntry entry = new MealEntry();
                    entry.mealType = mealType;
                    entry.foodName = name;
                    try {
                        entry.calories = Integer.parseInt(etCal.getText().toString().trim());
                        entry.sodiumMg = Integer.parseInt(etSalt.getText().toString().trim());
                        entry.sugarG = Double.parseDouble(etSugar.getText().toString().trim().replace(',', '.'));
                        if (entry.calories < 0 || entry.sodiumMg < 0 || entry.sugarG < 0 || (Double.isNaN(entry.sugarG) || Double.isInfinite(entry.sugarG)))
                            throw new NumberFormatException();
                    } catch (NumberFormatException e) {
                        etCal.setError("Nhập số hợp lệ (không âm) cho cả 3 ô");
                        return;
                    }
                    // Unknown supplementary nutrients are not fabricated.
                    entry.proteinG = 0;
                    entry.fiberG = 0;
                    entry.glycemicIndex = 0;
                    DatabaseHelper.getInstance(activity).insertMeal(entry);
                    activity.refreshCurrentTab();
                    mealDialog.dismiss();
                });
    }
}
