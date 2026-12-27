package com.antam.seniorcare.ui;

import android.Manifest;
import android.app.AlertDialog;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.Typeface;
import android.os.Build;
import android.text.InputType;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ArrayAdapter;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Spinner;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;

import com.antam.seniorcare.alert.AlertDispatcher;
import com.antam.seniorcare.alert.DirectSmsHelper;
import com.antam.seniorcare.alert.SmtpEmailSender;
import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.model.AlertLog;
import com.antam.seniorcare.model.EmergencyContact;
import com.antam.seniorcare.model.UserProfile;
import com.antam.seniorcare.watch.HealthConnectReader;

import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class SettingsTab {

    public static View build(MainActivity activity) {
        ScrollView scroll = new ScrollView(activity);
        scroll.setBackgroundColor(UiHelper.COLOR_BG);

        LinearLayout root = new LinearLayout(activity);
        root.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 14);
        root.setPadding(p, p, p, UiHelper.dp(activity, 28));

        DatabaseHelper db = DatabaseHelper.getInstance(activity);
        PrefsManager prefs = new PrefsManager(activity);
        UserProfile profile = prefs.loadProfile();
        List<EmergencyContact> contacts = db.getAllContacts();

        // 1. Emergency Family Contacts Card
        LinearLayout contactCard = UiHelper.createCard(activity);
        contactCard.addView(UiHelper.createCardHeader(activity,
                "Danh bạ người thân khẩn cấp",
                contacts.size() + " liên hệ",
                contacts.isEmpty() ? UiHelper.COLOR_DANGER_SOFT : UiHelper.COLOR_SUCCESS_SOFT,
                contacts.isEmpty() ? UiHelper.COLOR_DANGER : UiHelper.COLOR_SUCCESS));
        contactCard.addView(UiHelper.createBodyText(activity,
                "Khi phát hiện nhịp tim / SpO2 nguy hiểm hoặc bấm SOS, hệ thống sẽ tự động gọi cho người thân ưu tiên, nhắn SMS kèm vị trí GPS và gửi Email tới người thân.",
                13, UiHelper.COLOR_MUTED));
        contactCard.addView(UiHelper.createSpacer(activity, 6));

        Button pickContactBtn = UiHelper.createPrimaryButton(activity, "Chọn từ Danh bạ", "#0369A1");
        pickContactBtn.setOnClickListener(v -> activity.pickContactForEmergency());

        Button addContactBtn = UiHelper.createOutlineButton(activity, "Tự nhập mới", UiHelper.COLOR_PRIMARY);
        addContactBtn.setOnClickListener(v -> showAddContactDialog(activity, "", ""));

        contactCard.addView(UiHelper.createTwoColRow(activity, pickContactBtn, addContactBtn));
        contactCard.addView(UiHelper.createSpacer(activity, 8));

        if (contacts.isEmpty()) {
            contactCard.addView(UiHelper.createCalloutBox(activity,
                    "Chưa có liên hệ người thân",
                    "Vui lòng thêm ít nhất 1 số điện thoại và email của con cháu để hệ thống có thể cảnh báo khi khẩn cấp.",
                    UiHelper.COLOR_DANGER_SOFT, UiHelper.COLOR_DANGER));
        } else {
            for (EmergencyContact c : contacts) {
                LinearLayout row = new LinearLayout(activity);
                row.setOrientation(LinearLayout.VERTICAL);
                row.setBackground(UiHelper.roundedRect(
                        c.isPrimary ? UiHelper.COLOR_DANGER_SOFT : UiHelper.COLOR_SURFACE_SUB,
                        UiHelper.dp(activity, 14),
                        c.isPrimary ? UiHelper.COLOR_DANGER_LINE : UiHelper.COLOR_BORDER,
                        UiHelper.dp(activity, 1)));
                int rp = UiHelper.dp(activity, 12);
                row.setPadding(rp, rp, rp, rp);
                LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                rlp.bottomMargin = UiHelper.dp(activity, 8);
                row.setLayoutParams(rlp);

                LinearLayout topRow = UiHelper.createHorizontalRow(activity);
                TextView nameTv = UiHelper.createBodyText(activity,
                        c.name + (c.relation != null && !c.relation.isEmpty() ? " (" + c.relation + ")" : ""),
                        15, UiHelper.COLOR_TEXT);
                nameTv.setTypeface(null, Typeface.BOLD);
                nameTv.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
                topRow.addView(nameTv);

                if (c.isPrimary) {
                    topRow.addView(UiHelper.createBadge(activity, "Ưu tiên gọi", Color.parseColor("#FEE2E2"), UiHelper.COLOR_DANGER));
                }
                row.addView(topRow);

                TextView detailTv = UiHelper.createBodyText(activity,
                        "SĐT: " + (c.phone != null && !c.phone.isEmpty() ? c.phone : "Chưa có") +
                        "\nEmail: " + (c.email != null && !c.email.isEmpty() ? c.email : "Chưa có"),
                        13, UiHelper.COLOR_MUTED);
                detailTv.setPadding(0, UiHelper.dp(activity, 4), 0, UiHelper.dp(activity, 8));
                row.addView(detailTv);

                LinearLayout actRow = UiHelper.createHorizontalRow(activity);
                if (!c.isPrimary) {
                    Button setPri = UiHelper.createChipButton(activity, "Đặt gọi chính", UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY);
                    setPri.setOnClickListener(v -> {
                        db.setPrimaryContact(c.id);
                        activity.refreshCurrentTab();
                    });
                    actRow.addView(setPri);
                }
                Button del = UiHelper.createChipButton(activity, "Xóa", UiHelper.COLOR_DANGER_SOFT, UiHelper.COLOR_DANGER);
                del.setOnClickListener(v -> {
                    new AlertDialog.Builder(activity).setTitle("Xóa người thân?")
                            .setMessage("Liên hệ này sẽ không nhận cảnh báo từ ứng dụng.")
                            .setPositiveButton("Xóa", (d, w) -> { db.deleteContact(c.id); activity.refreshCurrentTab(); })
                            .setNegativeButton("Hủy", null).show();
                });
                actRow.addView(del);
                row.addView(actRow);
                contactCard.addView(row);
            }
        }
        root.addView(contactCard);

        // 2. Senior Profile & CCCD QR Card
        LinearLayout profCard = UiHelper.createCard(activity);
        profCard.addView(UiHelper.createCardHeader(activity,
                "Hồ sơ người lớn tuổi",
                String.format(Locale.US, "BMI %.1f", profile.getBmi()),
                UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY));

        Button scanCccdBtn = UiHelper.createPrimaryButton(activity,
                "Quét mã QR trên CCCD (Tự điền hồ sơ)", "#0F766E");
        scanCccdBtn.setOnClickListener(v -> activity.launchCccdScannerFlow());
        profCard.addView(scanCccdBtn);
        profCard.addView(UiHelper.createSpacer(activity, 6));

        EditText etName = UiHelper.createInput(activity, "Họ và tên", profile.fullName);
        EditText etAge = UiHelper.createInput(activity, "18–120", profile.age > 0 ? String.valueOf(profile.age) : "");
        etAge.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etGender = UiHelper.createInput(activity, "Nam / Nữ", profile.gender);
        EditText etAddress = UiHelper.createInput(activity, "Địa chỉ thường trú (gửi kèm Email khẩn)", profile.address);
        EditText etHeight = UiHelper.createInput(activity, "cm", profile.heightCm > 0 ? String.valueOf(profile.heightCm) : "");
        etHeight.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etWeight = UiHelper.createInput(activity, "kg", profile.weightKg > 0 ? String.valueOf(profile.weightKg) : "");
        etWeight.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_FLAG_DECIMAL);

        profCard.addView(UiHelper.createFieldLabel(activity, "Họ và tên"));
        profCard.addView(etName);
        profCard.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Tuổi", etAge),
                UiHelper.createLabeledFieldColumn(activity, "Giới tính", etGender)));
        profCard.addView(UiHelper.createFieldLabel(activity, "Địa chỉ thường trú"));
        profCard.addView(etAddress);
        profCard.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Chiều cao (cm)", etHeight),
                UiHelper.createLabeledFieldColumn(activity, "Cân nặng (kg)", etWeight)));

        profCard.addView(UiHelper.createDivider(activity));
        profCard.addView(UiHelper.createFieldLabel(activity, "Tình trạng bệnh nền (cá nhân hóa dinh dưỡng & ngưỡng đo)"));
        CheckBox cbHyper = makeCheck(activity, "Cao huyết áp", profile.hasHypertension);
        CheckBox cbDiab = makeCheck(activity, "Tiểu đường (Đái tháo đường)", profile.hasDiabetes);
        CheckBox cbHeart = makeCheck(activity, "Bệnh tim mạch / Loạn nhịp", profile.hasHeartDisease);
        CheckBox cbCopd = makeCheck(activity, "Hen suyễn / Bệnh phổi (COPD)", profile.hasCopdAsthma);
        CheckBox cbVest = makeCheck(activity, "Rối loạn tiền đình / Hay chóng mặt", profile.hasVestibular);
        profCard.addView(cbHyper);
        profCard.addView(cbDiab);
        profCard.addView(cbHeart);
        profCard.addView(cbCopd);
        profCard.addView(cbVest);
        root.addView(profCard);

        // 3. Alert Thresholds, Dual-SIM & Channels Card
        LinearLayout thrCard = UiHelper.createCard(activity);
        thrCard.addView(UiHelper.createCardHeader(activity,
                "Ngưỡng cảnh báo & Kênh gọi",
                "Tự động",
                UiHelper.COLOR_WARN_SOFT, UiHelper.COLOR_WARN));

        EditText etHrMin = UiHelper.createInput(activity, "30–70", String.valueOf(profile.hrMinAlert));
        etHrMin.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etHrCrit = UiHelper.createInput(activity, "100–200", String.valueOf(profile.hrCriticalHigh));
        etHrCrit.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etSpo2Crit = UiHelper.createInput(activity, "75–95", String.valueOf(profile.spo2Critical));
        etSpo2Crit.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etBpSys = UiHelper.createInput(activity, "130–220", String.valueOf(profile.bpSysAlert));
        etBpSys.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etStepGoal = UiHelper.createInput(activity, "500–30000", String.valueOf(profile.stepGoal));
        etStepGoal.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etCountdown = UiHelper.createInput(activity, "5–60", String.valueOf(profile.sosCountdownSec));
        etCountdown.setInputType(InputType.TYPE_CLASS_NUMBER);

        thrCard.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Tim thấp (< bpm)", etHrMin),
                UiHelper.createLabeledFieldColumn(activity, "Tim cao (≥ bpm)", etHrCrit)));
        thrCard.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "SpO2 nguy (< %)", etSpo2Crit),
                UiHelper.createLabeledFieldColumn(activity, "Huyết áp (≥ mmHg)", etBpSys)));
        thrCard.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Bước chân / ngày", etStepGoal),
                UiHelper.createLabeledFieldColumn(activity, "Đếm ngược SOS (giây)", etCountdown)));

        thrCard.addView(UiHelper.createDivider(activity));
        Switch swCall = makeSwitchRow(activity, thrCard, DirectSmsHelper.isDirectTelephonyEnabled() ? "Yêu cầu tự động gọi người thân chính" : "Hiện nút gọi người thân (Safe)", profile.autoCall);

        // Dual-SIM Selector (bypasses 2-SIM chooser dialog on Xiaomi/Samsung/Android 6-15)
        final Spinner simSpinner = new Spinner(activity);
        if (DirectSmsHelper.isDirectTelephonyEnabled()) {
            thrCard.addView(UiHelper.createFieldLabel(activity, "SIM ưu tiên gọi (tùy khả năng của điện thoại)"));
            List<String> simLabels = DirectSmsHelper.getSimDisplayLabels(activity);
            simSpinner.setAdapter(new ArrayAdapter<>(activity, android.R.layout.simple_spinner_dropdown_item, simLabels));
            int simPos = (profile.preferredCallSim == 2) ? 1 : (profile.preferredCallSim == 0 ? 2 : 0);
            if (simPos < simLabels.size()) simSpinner.setSelection(simPos);
            simSpinner.setBackground(UiHelper.roundedRect(UiHelper.COLOR_SURFACE_SUB, UiHelper.dp(activity, 12), UiHelper.COLOR_BORDER, UiHelper.dp(activity, 1)));
            LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            slp.topMargin = UiHelper.dp(activity, 2);
            slp.bottomMargin = UiHelper.dp(activity, 8);
            simSpinner.setLayoutParams(slp);
            thrCard.addView(simSpinner);
        }

        thrCard.addView(UiHelper.createDivider(activity));
        Switch swSms = makeSwitchRow(activity, thrCard, DirectSmsHelper.isDirectTelephonyEnabled() ? "Yêu cầu tự gửi SMS (vị trí nếu có)" : "Soạn SMS (Safe, cần bấm Gửi)", profile.autoSms);
        thrCard.addView(UiHelper.createDivider(activity));
        Switch swEmail = makeSwitchRow(activity, thrCard, "Gửi Email cảnh báo tới người thân", profile.autoEmail);
        thrCard.addView(UiHelper.createDivider(activity));
        Switch swVoice = makeSwitchRow(activity, thrCard, "Đọc cảnh báo bằng giọng nói tiếng Việt", profile.voiceAlert);
        root.addView(thrCard);

        // 4. Clean Email Mode Card (Default: Built-in phone Mail/Gmail app — NO password required!)
        LinearLayout mailCard = UiHelper.createCard(activity);
        mailCard.addView(UiHelper.createCardHeader(activity,
                "Gửi Email cảnh báo",
                profile.useBuiltInEmail ? "Mail có sẵn" : "SMTP ngầm",
                UiHelper.COLOR_SUCCESS_SOFT, UiHelper.COLOR_SUCCESS));

        mailCard.addView(UiHelper.createCalloutBox(activity,
                "Dùng ứng dụng Mail có sẵn trên máy (Mặc định)",
                "Mở ứng dụng Mail/Gmail để kiểm tra nội dung và bấm gửi. Không tự gửi trong chế độ này.",
                UiHelper.COLOR_MINT_BG, UiHelper.COLOR_PRIMARY));

        Switch swAdvancedSmtp = makeSwitchRow(activity, mailCard,
                "Chế độ nâng cao: tự gửi Email chạy ngầm (SMTP)", !profile.useBuiltInEmail);

        LinearLayout smtpFieldsBox = new LinearLayout(activity);
        smtpFieldsBox.setOrientation(LinearLayout.VERTICAL);
        smtpFieldsBox.setVisibility(profile.useBuiltInEmail ? View.GONE : View.VISIBLE);

        EditText etSmtpHost = UiHelper.createInput(activity, "smtp.gmail.com", profile.smtpHost);
        EditText etSmtpPort = UiHelper.createInput(activity, "465 / 587", String.valueOf(profile.smtpPort));
        etSmtpPort.setInputType(InputType.TYPE_CLASS_NUMBER);
        EditText etSmtpUser = UiHelper.createInput(activity, "sender@example.com", profile.smtpUser);
        etSmtpUser.setInputType(InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
        EditText etSmtpPass = UiHelper.createInput(activity, "Mật khẩu ứng dụng 16 ký tự", profile.smtpPass);
        etSmtpPass.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD);

        smtpFieldsBox.addView(UiHelper.createTwoColRow(activity,
                UiHelper.createLabeledFieldColumn(activity, "Máy chủ SMTP", etSmtpHost),
                UiHelper.createLabeledFieldColumn(activity, "Cổng (SSL/TLS)", etSmtpPort)));
        smtpFieldsBox.addView(UiHelper.createFieldLabel(activity, "Email gửi đi"));
        smtpFieldsBox.addView(etSmtpUser);
        smtpFieldsBox.addView(UiHelper.createFieldLabel(activity, "Mật khẩu ứng dụng (App Password)"));
        smtpFieldsBox.addView(etSmtpPass);
        mailCard.addView(smtpFieldsBox);

        if (android.os.Build.VERSION.SDK_INT < 23) {
            swAdvancedSmtp.setChecked(false);
            swAdvancedSmtp.setEnabled(false);
            smtpFieldsBox.setVisibility(View.GONE);
        }
        swAdvancedSmtp.setOnCheckedChangeListener((b, isAdvanced) ->
                smtpFieldsBox.setVisibility(isAdvanced ? View.VISIBLE : View.GONE));

        Button saveAllBtn = UiHelper.createPrimaryButton(activity, "Lưu toàn bộ cài đặt", "#0F766E");
        saveAllBtn.setOnClickListener(v -> {
            UserProfile updated = prefs.loadProfile();
            updated.fullName = etName.getText().toString().trim();
            
            updated.age = optionalInteger(etAge, 18, 120);
            if (updated.age < 0) return;
            String gStr = etGender.getText().toString().trim();
            if (!gStr.isEmpty()) updated.gender = gStr;
            updated.address = etAddress.getText().toString().trim();
            updated.heightCm = optionalInteger(etHeight, 100, 220);
            if (updated.heightCm < 0) return;
            updated.weightKg = etWeight.getText().toString().trim().isEmpty() ? 0 : parseFloat(etWeight.getText().toString().replace(",", "."), -1f);
            if (updated.weightKg != 0 && (Float.isNaN(updated.weightKg) || Float.isInfinite(updated.weightKg) || updated.weightKg < 25 || updated.weightKg > 180)) { etWeight.setError("Nhập 25–180 kg hoặc để trống"); return; }

            updated.hasHypertension = cbHyper.isChecked();
            updated.hasDiabetes = cbDiab.isChecked();
            updated.hasHeartDisease = cbHeart.isChecked();
            updated.hasCopdAsthma = cbCopd.isChecked();
            updated.hasVestibular = cbVest.isChecked();

            updated.hrMinAlert = requiredInteger(etHrMin, 30, 70);
            if (updated.hrMinAlert < 0) return;
            updated.hrCriticalHigh = requiredInteger(etHrCrit, 100, 200);
            if (updated.hrCriticalHigh < 0) return;
            updated.hrMaxAlert = Math.max(updated.hrMinAlert + 25, updated.hrCriticalHigh - 15);
            updated.spo2Critical = requiredInteger(etSpo2Crit, 75, 95);
            if (updated.spo2Critical < 0) return;
            updated.spo2Warn = Math.min(96, updated.spo2Critical + 3);
            updated.bpSysAlert = requiredInteger(etBpSys, 130, 220);
            if (updated.bpSysAlert < 0) return;
            updated.stepGoal = requiredInteger(etStepGoal, 500, 30000);
            if (updated.stepGoal < 0) return;
            updated.sosCountdownSec = requiredInteger(etCountdown, 5, 60);
            if (updated.sosCountdownSec < 0) return;

            updated.autoSms = swSms.isChecked();
            updated.autoCall = swCall.isChecked();
            updated.autoEmail = swEmail.isChecked();
            updated.voiceAlert = swVoice.isChecked();

            if (DirectSmsHelper.isDirectTelephonyEnabled()) {
                int sel = simSpinner.getSelectedItemPosition();
                updated.preferredCallSim = (sel == 1) ? 2 : (sel == 2 ? 0 : 1);
            }

            updated.useBuiltInEmail = !swAdvancedSmtp.isChecked();
            updated.smtpHost = etSmtpHost.getText().toString().trim();
            updated.smtpPort = parseInt(etSmtpPort.getText().toString(), -1);
            updated.smtpUser = etSmtpUser.getText().toString().trim();
            updated.smtpPass = etSmtpPass.getText().toString().replaceAll("\\s+", "");

            if (!updated.useBuiltInEmail && (updated.smtpHost.isEmpty() ||
                    (updated.smtpPort != 465 && updated.smtpPort != 587) ||
                    !android.util.Patterns.EMAIL_ADDRESS.matcher(updated.smtpUser).matches() || updated.smtpPass.isEmpty())) {
                Toast.makeText(activity, "Kiểm tra máy chủ, cổng 465/587, tài khoản và mật khẩu SMTP.", Toast.LENGTH_LONG).show();
                return;
            }
            UserProfile old = prefs.loadProfile();
            Runnable save = () -> {
                prefs.saveProfile(updated);
                Toast.makeText(activity, "Đã lưu hồ sơ và cấu hình cảnh báo.", Toast.LENGTH_SHORT).show();
                activity.refreshCurrentTab();
            };
            if ((!old.autoCall && updated.autoCall && DirectSmsHelper.isDirectTelephonyEnabled()) ||
                (!old.autoSms && updated.autoSms && DirectSmsHelper.isDirectTelephonyEnabled()) ||
                (updated.autoEmail && !updated.useBuiltInEmail && (!old.autoEmail || old.useBuiltInEmail))) {
                new AlertDialog.Builder(activity).setTitle("Bật liên hệ tự động?")
                    .setMessage("Khi có cảnh báo, ứng dụng có thể gửi thông tin sức khỏe và vị trí (nếu có) tới người thân đã lưu. Cuộc gọi/SMS có thể tính phí. Chỉ bật khi đã được người dùng và người nhận đồng ý.")
                    .setPositiveButton("Đồng ý và lưu", (d,w) -> save.run())
                    .setNegativeButton("Hủy", null).show();
            } else save.run();
        });
        mailCard.addView(saveAllBtn);

        Button testEmailBtn = UiHelper.createOutlineButton(activity, "Thử gửi Email", UiHelper.COLOR_BLUE);
        testEmailBtn.setOnClickListener(v -> {
            List<String> to = new ArrayList<>();
            for (EmergencyContact c : db.getAllContacts()) {
                if (c.email != null && c.email.trim().contains("@")) to.add(c.email.trim());
            }
            if (to.isEmpty()) {
                Toast.makeText(activity, "Hãy thêm ít nhất 1 Email người thân ở mục Danh bạ phía trên trước!", Toast.LENGTH_LONG).show();
                return;
            }
            String testSubject = "[Thử nghiệm] Kết nối cảnh báo An Tâm Cao Tuổi";
            String testBody = "Đây là email kiểm tra kết nối, không phải cảnh báo khẩn cấp. Không chứa dữ liệu sức khỏe hoặc vị trí.";

            if (!swAdvancedSmtp.isChecked()) {
                // Default: open phone's already signed-in Mail/Gmail app immediately!
                activity.openBuiltInEmail(to, testSubject, testBody);
                return;
            }

            String host = etSmtpHost.getText().toString().trim();
            int port = parseInt(etSmtpPort.getText().toString(), -1);
            String user = etSmtpUser.getText().toString().trim();
            String pass = etSmtpPass.getText().toString().replaceAll("\\s+", "");
            if (host.isEmpty() || (port != 465 && port != 587)
                    || !android.util.Patterns.EMAIL_ADDRESS.matcher(user).matches() || pass.isEmpty()) {
                Toast.makeText(activity, "Kiểm tra cấu hình SMTP.", Toast.LENGTH_LONG).show();
                return;
            }
            new AlertDialog.Builder(activity).setTitle("Gửi email kiểm tra thật?")
                    .setMessage("Người nhận: " + android.text.TextUtils.join(", ", to) + "\n\n" + testSubject + "\n" + testBody)
                    .setPositiveButton("Gửi email thử", (d,w) -> {
                        testEmailBtn.setEnabled(false);
                        ExecutorService exec = Executors.newSingleThreadExecutor();
                        exec.execute(() -> {
                            try {
                                SmtpEmailSender.SendResult res = SmtpEmailSender.sendEmail(host, port, user, pass, to, testSubject, testBody);
                                activity.runOnUiThread(() -> {
                                    testEmailBtn.setEnabled(true);
                                    if (!activity.isFinishing() && !activity.isDestroyed()) new AlertDialog.Builder(activity)
                                        .setTitle(res.success ? "Máy chủ đã nhận yêu cầu" : "Lỗi gửi Email")
                                        .setMessage(res.message).setPositiveButton("Đóng", null).show();
                                });
                            } finally { exec.shutdown(); }
                        });
                    }).setNegativeButton("Hủy", null).show();
        });

        Button testAllBtn = UiHelper.createOutlineButton(activity, "Mô phỏng Gọi/SMS", UiHelper.COLOR_BLUE);
        testAllBtn.setOnClickListener(v -> new AlertDialog.Builder(activity)
                .setTitle("Mô phỏng • không gửi thật")
                .setMessage("Gọi: " + (swCall.isChecked() ? "Đã chọn" : "Tắt")
                    + "\nSMS: " + (swSms.isChecked() ? "Đã chọn" : "Tắt")
                    + "\nDanh bạ: " + db.getAllContacts().size() + " liên hệ"
                    + "\n\nChỉ xem cấu hình. Không kiểm chứng nhà mạng, không gọi hoặc gửi.")
                .setPositiveButton("Đóng", null).show());

        mailCard.addView(UiHelper.createTwoColRow(activity, testEmailBtn, testAllBtn));
        root.addView(mailCard);

        // 5. System Permissions Status Card
        LinearLayout permCard = UiHelper.createCard(activity);
        boolean directTel = DirectSmsHelper.isDirectTelephonyEnabled();
        boolean canCall = DirectSmsHelper.canDirectCall(activity);
        boolean hasSimState = DirectSmsHelper.hasPhoneStatePermission(activity);
        boolean pLoc = hasPerm(activity, Manifest.permission.ACCESS_FINE_LOCATION);
        boolean pBle = (Build.VERSION.SDK_INT < 31)
                ? pLoc
                : (hasPerm(activity, Manifest.permission.BLUETOOTH_SCAN) && hasPerm(activity, Manifest.permission.BLUETOOTH_CONNECT));
        boolean pNotif = (Build.VERSION.SDK_INT < 33) || hasPerm(activity, Manifest.permission.POST_NOTIFICATIONS);
        boolean allCoreOk = pLoc && pBle && pNotif && (!directTel || (canCall && hasSimState));

        permCard.addView(UiHelper.createCardHeader(activity,
                "Trạng thái quyền hệ thống",
                allCoreOk ? "Đầy đủ" : "Cần cấp thêm",
                allCoreOk ? UiHelper.COLOR_SUCCESS_SOFT : UiHelper.COLOR_WARN_SOFT,
                allCoreOk ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_WARN));

        permCard.addView(UiHelper.createKeyValueRow(activity,
                "Gọi tự động & Chọn SIM (2 SIM)",
                directTel ? ((canCall && hasSimState) ? "Đã cấp đầy đủ" : "Cần cấp quyền Điện thoại")
                          : "An toàn 1 chạm (Safe)",
                directTel ? ((canCall && hasSimState) ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_DANGER)
                          : UiHelper.COLOR_SUCCESS));
        permCard.addView(UiHelper.createDivider(activity));
        permCard.addView(UiHelper.createKeyValueRow(activity, "Vị trí GPS (Google Maps)",
                pLoc ? "Đã cấp" : "Chưa cấp", pLoc ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_DANGER));
        permCard.addView(UiHelper.createDivider(activity));
        permCard.addView(UiHelper.createKeyValueRow(activity, "Bluetooth BLE đồng hồ",
                pBle ? "Đã cấp" : "Chưa cấp", pBle ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_DANGER));
        permCard.addView(UiHelper.createDivider(activity));
        permCard.addView(UiHelper.createKeyValueRow(activity, "Thông báo & Nhắc nhở",
                pNotif ? "Đã cấp" : "Chưa cấp", pNotif ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_DANGER));
        permCard.addView(UiHelper.createDivider(activity));
        permCard.addView(UiHelper.createKeyValueRow(activity, "Health Connect",
                HealthConnectReader.isSupported() ? "Kiểm tra quyền tại tab Đồng hồ" : "Dùng BLE trực tiếp",
                UiHelper.COLOR_BLUE));
        permCard.addView(UiHelper.createSpacer(activity, 6));

        Button permBtn = UiHelper.createOutlineButton(activity, "Cấp các quyền còn thiếu", UiHelper.COLOR_PRIMARY);
        permBtn.setOnClickListener(v -> activity.requestEssentialPermissions());
        permCard.addView(permBtn);
        root.addView(permCard);

        // 6. Recent Alert Logs Card
        LinearLayout logCard = UiHelper.createCard(activity);
        List<AlertLog> logs = db.getRecentAlertLogs(10);
        logCard.addView(UiHelper.createCardHeader(activity,
                "Lịch sử cảnh báo đã gửi",
                logs.size() + " bản ghi",
                UiHelper.COLOR_SURFACE_SUB, UiHelper.COLOR_MUTED));

        if (logs.isEmpty()) {
            logCard.addView(UiHelper.createBodyText(activity,
                    "Chưa có cảnh báo khẩn cấp nào được kích hoạt.", 14, UiHelper.COLOR_MUTED));
        } else {
            SimpleDateFormat df = new SimpleDateFormat("HH:mm dd/MM/yyyy", Locale.getDefault());
            for (int i = 0; i < logs.size(); i++) {
                AlertLog l = logs.get(i);
                LinearLayout item = new LinearLayout(activity);
                item.setOrientation(LinearLayout.VERTICAL);
                item.setPadding(0, UiHelper.dp(activity, 6), 0, UiHelper.dp(activity, 6));

                LinearLayout head = UiHelper.createHorizontalRow(activity);
                boolean isCrit = l.severity != null && (l.severity.contains("KHẨN") || l.severity.contains("SOS") || l.severity.contains("NGUY"));
                head.addView(UiHelper.createBadge(activity,
                        l.severity != null ? l.severity : "CẢNH BÁO",
                        isCrit ? UiHelper.COLOR_DANGER_SOFT : UiHelper.COLOR_WARN_SOFT,
                        isCrit ? UiHelper.COLOR_DANGER : UiHelper.COLOR_WARN));
                TextView ts = UiHelper.createBodyText(activity, "  " + df.format(new Date(l.timestamp)), 12, UiHelper.COLOR_SUBTLE);
                head.addView(ts);
                item.addView(head);

                TextView rsn = UiHelper.createBodyText(activity, l.reason, 14, UiHelper.COLOR_TEXT);
                rsn.setTypeface(null, Typeface.BOLD);
                rsn.setPadding(0, UiHelper.dp(activity, 4), 0, UiHelper.dp(activity, 2));
                item.addView(rsn);

                item.addView(UiHelper.createBodyText(activity, "Kênh gửi: " + l.channelsSent, 12, UiHelper.COLOR_MUTED));
                logCard.addView(item);

                if (i < logs.size() - 1) {
                    logCard.addView(UiHelper.createDivider(activity));
                }
            }
        }
        root.addView(logCard);

        scroll.addView(root);
        return scroll;
    }

    private static boolean hasPerm(MainActivity ctx, String perm) {
        if (Build.VERSION.SDK_INT < 23) return true;
        return ctx.checkSelfPermission(perm) == PackageManager.PERMISSION_GRANTED;
    }

    private static CheckBox makeCheck(MainActivity ctx, String label, boolean checked) {
        CheckBox cb = new CheckBox(ctx);
        cb.setText(label);
        cb.setTextSize(15);
        cb.setTextColor(UiHelper.COLOR_TEXT);
        cb.setChecked(checked);
        return cb;
    }

    private static Switch makeSwitchRow(MainActivity ctx, LinearLayout parent, String label, boolean checked) {
        LinearLayout row = UiHelper.createHorizontalRow(ctx);
        row.setPadding(0, UiHelper.dp(ctx, 6), 0, UiHelper.dp(ctx, 6));
        row.setMinimumHeight(UiHelper.dp(ctx, 48));
        TextView tv = UiHelper.createBodyText(ctx, label, 14, UiHelper.COLOR_TEXT);
        tv.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        row.addView(tv);
        Switch sw = new Switch(ctx);
        sw.setChecked(checked);
        row.addView(sw);
        parent.addView(row);
        return sw;
    }

    public static void showAddContactDialog(MainActivity activity, String prefillName, String prefillPhone) {
        LinearLayout form = new LinearLayout(activity);
        form.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 16);
        form.setPadding(p, p, p, p);

        EditText etName = UiHelper.createInput(activity, "vd: Anh Minh", prefillName != null ? prefillName : "");
        EditText etRel = UiHelper.createInput(activity, "Con trai / Con gái / Bác sĩ", "Con trai");
        EditText etPhone = UiHelper.createInput(activity, "Số điện thoại", prefillPhone != null ? prefillPhone : "");
        etPhone.setInputType(InputType.TYPE_CLASS_PHONE);
        EditText etEmail = UiHelper.createInput(activity, "recipient@example.com", "");
        etEmail.setInputType(InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS);
        CheckBox cbPrimary = makeCheck(activity, "Đặt làm số gọi điện ưu tiên khi khẩn cấp", true);

        form.addView(UiHelper.createFieldLabel(activity, "Tên người thân"));
        form.addView(etName);
        form.addView(UiHelper.createFieldLabel(activity, "Mối quan hệ"));
        form.addView(etRel);
        form.addView(UiHelper.createFieldLabel(activity, "Số điện thoại"));
        form.addView(etPhone);
        form.addView(UiHelper.createFieldLabel(activity, "Email nhận cảnh báo"));
        form.addView(etEmail);
        form.addView(cbPrimary);

        ScrollView sv = new ScrollView(activity);
        sv.addView(form);

        AlertDialog contactDialog = new AlertDialog.Builder(activity)
                .setTitle("Thêm người thân khẩn cấp")
                .setView(sv)
                .setPositiveButton("Lưu liên hệ", null)
                .setNegativeButton("Hủy", null).create();
        contactDialog.show();
        contactDialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
                    String name = etName.getText().toString().trim();
                    String phone = AlertDispatcher.sanitizePhone(etPhone.getText().toString());
                    String email = etEmail.getText().toString().trim();
                    if (name.isEmpty()) {
                        Toast.makeText(activity, "Vui lòng nhập tên người thân!", Toast.LENGTH_SHORT).show();
                        return;
                    }
                    if ((!phone.isEmpty() && !phone.matches("\\+?[0-9]{8,15}")) || (!email.isEmpty() && !android.util.Patterns.EMAIL_ADDRESS.matcher(email).matches()) || (phone.isEmpty() && email.isEmpty())) {
                        Toast.makeText(activity, "Vui lòng nhập ít nhất Số điện thoại hợp lệ hoặc Email!", Toast.LENGTH_LONG).show();
                        return;
                    }
                    EmergencyContact c = new EmergencyContact(0, name,
                            etRel.getText().toString().trim(),
                            phone,
                            email,
                            cbPrimary.isChecked());
                    DatabaseHelper.getInstance(activity).insertContact(c);
                    activity.refreshCurrentTab();
                    Toast.makeText(activity, "Đã thêm người thân: " + name, Toast.LENGTH_SHORT).show();
                    contactDialog.dismiss();
                });
    }

    private static int optionalInteger(EditText field, int min, int max) {
        if (field.getText().toString().trim().isEmpty()) return 0;
        return requiredInteger(field, min, max);
    }

    private static int requiredInteger(EditText field, int min, int max) {
        int n = parseInt(field.getText().toString(), -1);
        if (n < min || n > max) {
            field.setError("Nhập giá trị " + min + "–" + max);
            return -1;
        }
        return n;
    }

    private static int parseInt(String s, int def) {
        try { return Integer.parseInt(s.trim()); } catch (Exception e) { return def; }
    }

    private static float parseFloat(String s, float def) {
        try { return Float.parseFloat(s.trim()); } catch (Exception e) { return def; }
    }

    private static int clamp(int v, int lo, int hi) {
        return Math.max(lo, Math.min(hi, v));
    }
}
