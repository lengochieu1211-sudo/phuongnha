package com.antam.seniorcare.ui;

import android.app.AlertDialog;
import android.content.Intent;
import android.graphics.Typeface;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;

import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.model.AlertLog;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.ReminderItem;
import com.antam.seniorcare.model.UserProfile;
import com.antam.seniorcare.service.ReminderScheduler;

import java.util.List;
import java.util.Locale;

public class RemindersTab {

    public static View build(MainActivity activity) {
        ScrollView scroll = new ScrollView(activity);
        scroll.setBackgroundColor(UiHelper.COLOR_BG);

        LinearLayout root = new LinearLayout(activity);
        root.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 14);
        root.setPadding(p, p, p, UiHelper.dp(activity, 24));

        DatabaseHelper db = DatabaseHelper.getInstance(activity);
        UserProfile profile = new PrefsManager(activity).loadProfile();
        List<ReminderItem> reminders = db.getAllReminders();

        int activeCount = 0;
        for (ReminderItem r : reminders) {
            if (r.enabled) activeCount++;
        }

        // 1. Daily Reminders Card
        LinearLayout remCard = UiHelper.createCard(activity);
        remCard.addView(UiHelper.createCardHeader(activity,
                "Lịch nhắc nhở hằng ngày",
                activeCount + "/" + reminders.size() + " đang bật",
                UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY));
        remCard.addView(UiHelper.createBodyText(activity,
                "Nhắc uống thuốc, uống nước, đo nhịp tim/SpO2 và đi bộ đúng giờ kèm giọng nói tiếng Việt.",
                13, UiHelper.COLOR_MUTED));

        Button addBtn = UiHelper.createPrimaryButton(activity, "Thêm lịch nhắc mới", "#0F766E");
        addBtn.setOnClickListener(v -> showAddReminderDialog(activity));
        remCard.addView(addBtn);

        if (android.os.Build.VERSION.SDK_INT >= 31) {
            android.app.AlarmManager am = (android.app.AlarmManager) activity.getSystemService(android.content.Context.ALARM_SERVICE);
            if (am != null && !am.canScheduleExactAlarms()) {
                Button exactBtn = UiHelper.createOutlineButton(activity,
                        "Bật quyền Báo thức đúng phút (Android 12+)", UiHelper.COLOR_WARN);
                exactBtn.setOnClickListener(v -> {
                    try {
                        android.content.Intent i = new android.content.Intent(
                                android.provider.Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM);
                        i.setData(android.net.Uri.parse("package:" + activity.getPackageName()));
                        activity.startActivity(i);
                    } catch (Exception ignored) {}
                });
                remCard.addView(exactBtn);
            }
        }
        remCard.addView(UiHelper.createSpacer(activity, 8));

        if (reminders.isEmpty()) {
            remCard.addView(UiHelper.createBodyText(activity,
                    "Chưa có lịch nhắc nhở nào. Bấm 'Thêm lịch nhắc mới' để cài giờ uống thuốc hoặc đo sức khỏe.",
                    14, UiHelper.COLOR_MUTED));
        } else {
            for (ReminderItem r : reminders) {
                LinearLayout row = new LinearLayout(activity);
                row.setOrientation(LinearLayout.VERTICAL);
                row.setBackground(UiHelper.roundedRect(
                        r.enabled ? UiHelper.COLOR_SURFACE_SUB : UiHelper.COLOR_CARD,
                        UiHelper.dp(activity, 14),
                        r.enabled ? UiHelper.COLOR_BORDER : UiHelper.COLOR_DIVIDER,
                        UiHelper.dp(activity, 1)));
                int rp = UiHelper.dp(activity, 12);
                row.setPadding(rp, rp, rp, rp);
                LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                rlp.bottomMargin = UiHelper.dp(activity, 8);
                row.setLayoutParams(rlp);

                LinearLayout top = UiHelper.createHorizontalRow(activity);

                // Bold Time Pill
                TextView timePill = new TextView(activity);
                timePill.setText(r.getFormattedTime());
                timePill.setTextSize(18);
                timePill.setTypeface(null, Typeface.BOLD);
                timePill.setTextColor(r.enabled ? UiHelper.COLOR_PRIMARY : UiHelper.COLOR_SUBTLE);
                timePill.setGravity(Gravity.CENTER);
                timePill.setBackground(UiHelper.roundedRect(
                        r.enabled ? UiHelper.COLOR_MINT_BG : UiHelper.COLOR_BG,
                        UiHelper.dp(activity, 10), 0, 0));
                timePill.setPadding(UiHelper.dp(activity, 10), UiHelper.dp(activity, 6), UiHelper.dp(activity, 10), UiHelper.dp(activity, 6));
                LinearLayout.LayoutParams tlp = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                tlp.rightMargin = UiHelper.dp(activity, 10);
                timePill.setLayoutParams(tlp);
                top.addView(timePill);

                LinearLayout mid = new LinearLayout(activity);
                mid.setOrientation(LinearLayout.VERTICAL);
                mid.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
                TextView titleTv = UiHelper.createBodyText(activity, r.title, 15,
                        r.enabled ? UiHelper.COLOR_TEXT : UiHelper.COLOR_SUBTLE);
                titleTv.setTypeface(null, Typeface.BOLD);
                mid.addView(titleTv);

                LinearLayout catRow = new LinearLayout(activity);
                catRow.setOrientation(LinearLayout.HORIZONTAL);
                catRow.setPadding(0, UiHelper.dp(activity, 3), 0, 0);
                catRow.addView(UiHelper.createBadge(activity, r.category, UiHelper.COLOR_BLUE_SOFT, UiHelper.COLOR_BLUE));
                mid.addView(catRow);
                top.addView(mid);

                Switch sw = new Switch(activity);
                sw.setChecked(r.enabled);
                sw.setOnCheckedChangeListener((b, checked) -> {
                    db.updateReminderEnabled(r.id, checked);
                    r.enabled = checked;
                    if (checked) ReminderScheduler.schedule(activity, r);
                    else ReminderScheduler.cancel(activity, r.id);
                    activity.refreshCurrentTab();
                });
                top.addView(sw);
                row.addView(top);

                if (r.message != null && !r.message.isEmpty()) {
                    TextView msgTv = UiHelper.createBodyText(activity, r.message, 13, UiHelper.COLOR_MUTED);
                    msgTv.setPadding(0, UiHelper.dp(activity, 8), 0, UiHelper.dp(activity, 8));
                    row.addView(msgTv);
                } else {
                    row.addView(UiHelper.createSpacer(activity, 6));
                }

                LinearLayout actions = UiHelper.createHorizontalRow(activity);
                Button speakBtn = UiHelper.createChipButton(activity, "Nghe thử", UiHelper.COLOR_BLUE_SOFT, UiHelper.COLOR_BLUE);
                speakBtn.setOnClickListener(v -> activity.speakAloud(
                        r.message != null && !r.message.isEmpty() ? r.message : r.title));
                actions.addView(speakBtn);

                Button delBtn = UiHelper.createChipButton(activity, "Xóa", UiHelper.COLOR_DANGER_SOFT, UiHelper.COLOR_DANGER);
                delBtn.setOnClickListener(v -> {
                    new AlertDialog.Builder(activity).setTitle("Xóa lịch nhắc này?")
                            .setPositiveButton("Xóa", (d,w) -> { ReminderScheduler.cancel(activity, r.id); db.deleteReminder(r.id); activity.refreshCurrentTab(); })
                            .setNegativeButton("Hủy", null).show();
                });
                actions.addView(delBtn);
                row.addView(actions);

                remCard.addView(row);
            }
        }
        root.addView(remCard);

        // 2. 7-Day Health Summary & Share Report Card
        long sevenDaysAgo = System.currentTimeMillis() - 7L * 24 * 3600_000L;
        List<HealthReading> weekReadings = db.getReadingsSince(sevenDaysAgo);
        List<AlertLog> alerts = db.getRecentAlertLogs(20);

        int hrSum = 0, hrCount = 0, hrMax = 0, hrMin = 999;
        int spo2Min = 100, spo2Count = 0, maxSteps = 0;
        for (HealthReading r : weekReadings) {
            if (r.heartRate > 0) {
                hrSum += r.heartRate;
                hrCount++;
                if (r.heartRate > hrMax) hrMax = r.heartRate;
                if (r.heartRate < hrMin) hrMin = r.heartRate;
            }
            if (r.spo2 > 0) {
                spo2Count++;
                if (r.spo2 < spo2Min) spo2Min = r.spo2;
            }
            if (r.steps > maxSteps) maxSteps = r.steps;
        }

        String hrSummary = hrCount > 0 ? (hrSum / hrCount) + " bpm (" + hrMin + "–" + hrMax + ")" : "Chưa có";
        String spo2Summary = spo2Count > 0 ? spo2Min + "%" : "Chưa có";
        String stepSummary = String.format(Locale.getDefault(), "%,d / %,d", maxSteps, profile.stepGoal);

        String reportText = "BÁO CÁO SỨC KHỎE 7 NGÀY - AN TÂM CAO TUỔI\n" +
                "Người cao tuổi: " + profile.fullName + " (" + profile.age + " tuổi, BMI " +
                String.format(Locale.US, "%.1f", profile.getBmi()) + ")\n" +
                "Bệnh nền: " + profile.getConditionsSummary() + "\n" +
                "• Số lần ghi nhận chỉ số: " + weekReadings.size() + "\n" +
                "• Nhịp tim TB: " + (hrCount > 0 ? (hrSum / hrCount) + " bpm (thấp nhất " + hrMin + ", cao nhất " + hrMax + ")" : "Chưa có") + "\n" +
                "• SpO2 thấp nhất ghi nhận: " + spo2Summary + "\n" +
                "• Bước chân cao nhất trong ngày: " + maxSteps + " / mục tiêu " + profile.stepGoal + "\n" +
                "• Số lần phát cảnh báo khẩn cấp: " + alerts.size();

        LinearLayout repCard = UiHelper.createCard(activity);
        repCard.addView(UiHelper.createCardHeader(activity,
                "Báo cáo sức khỏe 7 ngày",
                weekReadings.size() + " lần đo",
                UiHelper.COLOR_BLUE_SOFT, UiHelper.COLOR_BLUE));

        repCard.addView(UiHelper.createKeyValueRow(activity, "Người cao tuổi",
                profile.fullName + " (" + profile.age + " tuổi)", UiHelper.COLOR_TEXT));
        repCard.addView(UiHelper.createDivider(activity));
        repCard.addView(UiHelper.createKeyValueRow(activity, "Chỉ số BMI",
                String.format(Locale.US, "%.1f", profile.getBmi()), UiHelper.COLOR_PRIMARY));
        repCard.addView(UiHelper.createDivider(activity));
        repCard.addView(UiHelper.createKeyValueRow(activity, "Nhịp tim trung bình", hrSummary, UiHelper.COLOR_TEXT));
        repCard.addView(UiHelper.createDivider(activity));
        repCard.addView(UiHelper.createKeyValueRow(activity, "SpO2 thấp nhất", spo2Summary,
                (spo2Count > 0 && spo2Min < profile.spo2Warn) ? UiHelper.COLOR_DANGER : UiHelper.COLOR_BLUE));
        repCard.addView(UiHelper.createDivider(activity));
        repCard.addView(UiHelper.createKeyValueRow(activity, "Bước chân cao nhất", stepSummary, UiHelper.COLOR_SUCCESS));
        repCard.addView(UiHelper.createDivider(activity));
        repCard.addView(UiHelper.createKeyValueRow(activity, "Cảnh báo khẩn cấp",
                alerts.size() + " lần", alerts.isEmpty() ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_DANGER));
        repCard.addView(UiHelper.createSpacer(activity, 8));

        Button shareBtn = UiHelper.createPrimaryButton(activity, "Chia sẻ báo cáo cho con cháu & bác sĩ", "#0369A1");
        shareBtn.setOnClickListener(v -> {
            Intent send = new Intent(Intent.ACTION_SEND);
            send.setType("text/plain");
            send.putExtra(Intent.EXTRA_SUBJECT, "Báo cáo sức khỏe - " + profile.fullName);
            send.putExtra(Intent.EXTRA_TEXT, reportText);
            try { activity.startActivity(Intent.createChooser(send, "Chia sẻ báo cáo sức khỏe")); } catch (Exception e) { Toast.makeText(activity, "Không có ứng dụng chia sẻ phù hợp.", Toast.LENGTH_LONG).show(); }
        });
        repCard.addView(shareBtn);
        root.addView(repCard);

        scroll.addView(root);
        return scroll;
    }

    private static void showAddReminderDialog(MainActivity activity) {
        LinearLayout form = new LinearLayout(activity);
        form.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 16);
        form.setPadding(p, p, p, p);

        EditText etTitle = UiHelper.createInput(activity, "vd: Uống thuốc huyết áp", "");
        Spinner spCat = new Spinner(activity);
        String[] cats = {"Thuốc", "Uống nước", "Đo chỉ số", "Vận động", "Ăn uống"};
        spCat.setAdapter(new ArrayAdapter<>(activity, android.R.layout.simple_spinner_dropdown_item, cats));

        EditText etHour = UiHelper.createInput(activity, "0–23", "8");
        etHour.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etMin = UiHelper.createInput(activity, "0–59", "30");
        etMin.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etMsg = UiHelper.createInput(activity, "Lời nhắc đọc bằng giọng nói", "Bác nhớ uống thuốc đúng giờ nhé.");

        form.addView(UiHelper.createFieldLabel(activity, "Tên nhắc nhở"));
        form.addView(etTitle);
        form.addView(UiHelper.createFieldLabel(activity, "Nhóm nhắc nhở"));
        form.addView(spCat);
        form.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Giờ (0–23)", etHour),
                UiHelper.createLabeledFieldColumn(activity, "Phút (0–59)", etMin)));
        form.addView(UiHelper.createFieldLabel(activity, "Nội dung đọc giọng nói"));
        form.addView(etMsg);

        ScrollView sv = new ScrollView(activity);
        sv.addView(form);

        AlertDialog reminderDialog = new AlertDialog.Builder(activity)
                .setTitle("Thêm lịch nhắc nhở")
                .setView(sv)
                .setPositiveButton("Lưu & Đặt báo thức", null)
                .setNegativeButton("Hủy", null).create();
        reminderDialog.show();
        reminderDialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
                    String title = etTitle.getText().toString().trim();
                    if (title.isEmpty()) { etTitle.setError("Nhập tên nhắc nhở"); return; }
                    int h = parseInt(etHour.getText().toString(), -1);
                    int m = parseInt(etMin.getText().toString(), -1);
                    if (h < 0 || h > 23) { etHour.setError("Giờ 0–23"); return; }
                    if (m < 0 || m > 59) { etMin.setError("Phút 0–59"); return; }
                    ReminderItem item = new ReminderItem(0, title, spCat.getSelectedItem().toString(),
                            h, m, true, etMsg.getText().toString().trim());
                    DatabaseHelper.getInstance(activity).insertReminder(item);
                    ReminderScheduler.schedule(activity, item);
                    activity.refreshCurrentTab();
                    Toast.makeText(activity, "Đã lưu lịch nhắc lúc " + item.getFormattedTime(), Toast.LENGTH_SHORT).show();
                    reminderDialog.dismiss();
                });
    }

    private static int parseInt(String s, int def) {
        try { return Integer.parseInt(s.trim()); } catch (Exception e) { return def; }
    }

    private static int clamp(int v, int lo, int hi) {
        return Math.max(lo, Math.min(hi, v));
    }
}
