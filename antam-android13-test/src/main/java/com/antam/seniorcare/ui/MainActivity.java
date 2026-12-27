package com.antam.seniorcare.ui;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.graphics.Typeface;
import android.os.Build;
import android.os.Bundle;
import android.os.CountDownTimer;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import com.antam.seniorcare.R;
import com.antam.seniorcare.alert.AlertDispatcher;
import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.engine.HealthAnalyzer;
import com.antam.seniorcare.engine.VoiceAdvisor;
import com.antam.seniorcare.model.HealthAnalysisResult;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.UserProfile;
import com.antam.seniorcare.service.HealthMonitorService;
import com.antam.seniorcare.service.ReminderScheduler;
import com.antam.seniorcare.watch.BleWatchManager;
import com.antam.seniorcare.watch.HealthConnectReader;
import com.antam.seniorcare.watch.PhoneStepTracker;

import java.util.ArrayList;
import java.util.List;

/**
 * Main Activity for "An Tâm Cao Tuổi" (SeniorCare Watch).
 * Features minimalist header logo, always-accessible SOS button with cancel countdown,
 * 5-tab senior-friendly navigation, scroll-position preservation, Health Connect, and BLE GATT.
 */
public class MainActivity extends Activity {

    private static final int REQ_PERMISSIONS = 101;

    private FrameLayout contentContainer;
    private TextView headerSubtitleTv;
    private final FrameLayout[] navPills = new FrameLayout[5];
    private final ImageView[] navIcons = new ImageView[5];
    private final TextView[] navLabels = new TextView[5];
    private int currentTab = 0;

    private static final String[] TAB_SUBTITLES = {
            "Tổng quan chỉ số sức khỏe",
            "Kết nối Huawei Watch & BLE",
            "Phân tích dinh dưỡng hằng ngày",
            "Nhắc uống thuốc & Báo cáo",
            "Hồ sơ CCCD & Người thân"
    };

    private VoiceAdvisor voiceAdvisor;
    private HealthConnectReader healthConnectReader;
    private BleWatchManager bleWatchManager;
    private PhoneStepTracker phoneStepTracker;
    private AlertDispatcher alertDispatcher;

    private final List<BleWatchManager.ScannedDevice> scannedDevices = new ArrayList<>();
    private String lastBleStatus = "Chưa kết nối BLE";
    private AlertDialog activeSosDialog;
    private CountDownTimer activeSosTimer;

    private long lastBleUiSaveMs = 0L;
    private int lastBleUiHr = 0;
    private int lastBleUiSpo2 = 0;
    private int lastPhoneStepSynced = 0;

    private final BroadcastReceiver dataUpdateReceiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            if (currentTab == 0 || currentTab == 1) refreshCurrentTab();
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        voiceAdvisor = new VoiceAdvisor(this);
        healthConnectReader = new HealthConnectReader(this);
        bleWatchManager = new BleWatchManager(this);
        phoneStepTracker = new PhoneStepTracker(this);
        alertDispatcher = new AlertDispatcher(this);

        setupBleCallbacks();
        buildRootLayout();
        ReminderScheduler.scheduleAll(this);

        phoneStepTracker.start(todaySteps -> {
            if (todaySteps - lastPhoneStepSynced >= 30) {
                lastPhoneStepSynced = todaySteps;
                DatabaseHelper.getInstance(this).updateLatestSteps(todaySteps);
                if (currentTab == 0) refreshCurrentTab();
            }
        });

        switchTab(0);

        String speakExtra = getIntent().getStringExtra("speak_text");
        if (speakExtra != null && !speakExtra.isEmpty()) {
            speakAloud(speakExtra);
        }
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        if (intent != null) {
            String speakExtra = intent.getStringExtra("speak_text");
            if (speakExtra != null && !speakExtra.isEmpty()) {
                speakAloud(speakExtra);
            }
        }
        refreshCurrentTab();
    }

    private void buildRootLayout() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(UiHelper.COLOR_BG);

        // Top App Bar: calm clinical gradient + minimalist logo + dynamic screen subtitle + sleek SOS pill
        LinearLayout header = new LinearLayout(this);
        header.setOrientation(LinearLayout.HORIZONTAL);
        header.setGravity(Gravity.CENTER_VERTICAL);
        header.setBackground(UiHelper.gradientHeader(Color.parseColor("#0D9488"), UiHelper.COLOR_PRIMARY_DARK));
        int hp = UiHelper.dp(this, 16);
        header.setPadding(hp, UiHelper.dp(this, 12), hp, UiHelper.dp(this, 12));
        header.setElevation(UiHelper.dp(this, 4));

        ImageView logoView = new ImageView(this);
        logoView.setImageResource(R.drawable.ic_logo_mark);
        logoView.setContentDescription("Logo An Tâm Cao Tuổi");
        LinearLayout.LayoutParams logoLp = new LinearLayout.LayoutParams(
                UiHelper.dp(this, 40), UiHelper.dp(this, 40));
        logoLp.rightMargin = UiHelper.dp(this, 12);
        logoView.setLayoutParams(logoLp);
        header.addView(logoView);

        LinearLayout titleCol = new LinearLayout(this);
        titleCol.setOrientation(LinearLayout.VERTICAL);
        titleCol.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView appTitle = new TextView(this);
        appTitle.setText("An Tâm Cao Tuổi");
        appTitle.setTextSize(19);
        appTitle.setTypeface(null, Typeface.BOLD);
        appTitle.setTextColor(Color.WHITE);
        titleCol.addView(appTitle);

        headerSubtitleTv = new TextView(this);
        headerSubtitleTv.setText(TAB_SUBTITLES[0]);
        headerSubtitleTv.setTextSize(12);
        headerSubtitleTv.setTextColor(Color.parseColor("#CCFBF1"));
        titleCol.addView(headerSubtitleTv);
        header.addView(titleCol);

        Button sosBtn = new Button(this);
        sosBtn.setText("SOS");
        sosBtn.setAllCaps(true);
        sosBtn.setTextSize(15);
        sosBtn.setLetterSpacing(0.08f);
        sosBtn.setTypeface(null, Typeface.BOLD);
        sosBtn.setTextColor(Color.WHITE);
        sosBtn.setBackground(UiHelper.rippleRect(
                UiHelper.COLOR_DANGER, Color.parseColor("#55FFFFFF"),
                UiHelper.dp(this, 22), Color.parseColor("#FECACA"), UiHelper.dp(this, 1)));
        sosBtn.setPadding(UiHelper.dp(this, 18), UiHelper.dp(this, 6), UiHelper.dp(this, 18), UiHelper.dp(this, 6));
        sosBtn.setMinHeight(UiHelper.dp(this, 48));
        sosBtn.setMinimumHeight(UiHelper.dp(this, 48));
        sosBtn.setMinWidth(0);
        sosBtn.setStateListAnimator(null);
        sosBtn.setOnClickListener(v -> triggerSosCountdown("SOS THỦ CÔNG",
                "Người lớn tuổi vừa bấm nút SOS khẩn cấp!",
                DatabaseHelper.getInstance(this).getLatestReading()));
        header.addView(sosBtn);

        root.addView(header);

        // Main Tab Content Area
        contentContainer = new FrameLayout(this);
        contentContainer.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));
        root.addView(contentContainer);

        // Material 3 Bottom Navigation Bar with crisp vector icons & active indicator pill
        View divider = new View(this);
        divider.setBackgroundColor(UiHelper.COLOR_BORDER);
        divider.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, UiHelper.dp(this, 1)));
        root.addView(divider);

        LinearLayout bottomBar = new LinearLayout(this);
        bottomBar.setOrientation(LinearLayout.HORIZONTAL);
        bottomBar.setBackgroundColor(Color.WHITE);
        bottomBar.setPadding(UiHelper.dp(this, 4), UiHelper.dp(this, 8), UiHelper.dp(this, 4), UiHelper.dp(this, 10));
        bottomBar.setElevation(UiHelper.dp(this, 8));

        int[] iconRes = {
                R.drawable.ic_nav_home,
                R.drawable.ic_nav_watch,
                R.drawable.ic_nav_food,
                R.drawable.ic_nav_alarm,
                R.drawable.ic_nav_family
        };
        String[] labels = {"Tổng quan", "Đồng hồ", "Ăn uống", "Nhắc nhở", "Người thân"};
        for (int i = 0; i < 5; i++) {
            final int idx = i;
            LinearLayout item = new LinearLayout(this);
            item.setOrientation(LinearLayout.VERTICAL);
            item.setGravity(Gravity.CENTER);
            item.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
            item.setPadding(0, UiHelper.dp(this, 2), 0, UiHelper.dp(this, 2));

            FrameLayout pill = new FrameLayout(this);
            LinearLayout.LayoutParams pillLp = new LinearLayout.LayoutParams(UiHelper.dp(this, 56), UiHelper.dp(this, 32));
            pillLp.bottomMargin = UiHelper.dp(this, 4);
            pill.setLayoutParams(pillLp);

            ImageView ic = new ImageView(this);
            ic.setImageResource(iconRes[i]);
            FrameLayout.LayoutParams icLp = new FrameLayout.LayoutParams(UiHelper.dp(this, 22), UiHelper.dp(this, 22), Gravity.CENTER);
            ic.setLayoutParams(icLp);
            pill.addView(ic);
            item.addView(pill);

            TextView lb = new TextView(this);
            lb.setText(labels[i]);
            lb.setTextSize(12);
            lb.setGravity(Gravity.CENTER);
            lb.setMaxLines(2);
            item.addView(lb);

            item.setMinimumHeight(UiHelper.dp(this, 56));
            item.setContentDescription(labels[i]);
            item.setOnClickListener(v -> switchTab(idx));
            navPills[i] = pill;
            navIcons[i] = ic;
            navLabels[i] = lb;
            bottomBar.addView(item);
        }
        root.addView(bottomBar);

        setContentView(root);
    }

    public void switchTab(int index) {
        boolean changedTab = (currentTab != index);
        currentTab = index;
        if (headerSubtitleTv != null && index >= 0 && index < TAB_SUBTITLES.length) {
            headerSubtitleTv.setText(TAB_SUBTITLES[index]);
        }
        for (int i = 0; i < 5; i++) {
            boolean active = (i == index);
            navIcons[i].setColorFilter(active ? UiHelper.COLOR_PRIMARY : UiHelper.COLOR_SUBTLE);
            navLabels[i].setTextColor(active ? UiHelper.COLOR_PRIMARY : UiHelper.COLOR_SUBTLE);
            navLabels[i].setTypeface(null, active ? Typeface.BOLD : Typeface.NORMAL);
            navPills[i].setBackground(active
                    ? UiHelper.roundedRect(UiHelper.COLOR_PRIMARY_SOFT, UiHelper.dp(this, 16), 0, 0)
                    : null);
        }
        rebuildTabView(!changedTab);
    }

    public void refreshCurrentTab() {
        rebuildTabView(true);
    }

    private void rebuildTabView(boolean preserveScroll) {
        int savedScrollY = 0;
        if (preserveScroll && contentContainer.getChildCount() > 0) {
            View old = contentContainer.getChildAt(0);
            if (old instanceof ScrollView) {
                savedScrollY = old.getScrollY();
            }
        }

        contentContainer.removeAllViews();
        View view;
        switch (currentTab) {
            case 1: view = WatchTab.build(this); break;
            case 2: view = NutritionTab.build(this); break;
            case 3: view = RemindersTab.build(this); break;
            case 4: view = SettingsTab.build(this); break;
            default: view = DashboardTab.build(this); break;
        }
        contentContainer.addView(view);

        if (preserveScroll && savedScrollY > 0 && view instanceof ScrollView) {
            final int y = savedScrollY;
            final ScrollView sv = (ScrollView) view;
            sv.post(() -> sv.scrollTo(0, y));
        }
    }

    @Override
    public void onBackPressed() {
        if (currentTab != 0) {
            switchTab(0);
        } else {
            super.onBackPressed();
        }
    }

    // ==================== WATCH & DATA ACTIONS ====================

    public HealthConnectReader getHealthConnectReader() {
        return healthConnectReader;
    }

    public List<BleWatchManager.ScannedDevice> getScannedBleDevices() {
        return scannedDevices;
    }

    public String getLastBleStatus() {
        return new PrefsManager(this).isMonitorServiceEnabled() ? HealthMonitorService.getBleStatus() : lastBleStatus;
    }

    public void syncHealthConnectNow() {
        Toast.makeText(this, "Đang đồng bộ dữ liệu từ Health Connect...", Toast.LENGTH_SHORT).show();
        HealthReading baseline = DatabaseHelper.getInstance(this).getLatestReading();
        final HealthConnectReader sessionReader = healthConnectReader;
        sessionReader.syncLatest(baseline, new HealthConnectReader.Callback() {
            @Override
            public void onSuccess(HealthReading reading, int recordsFound, String details) {
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed() || wasPaused || sessionReader != healthConnectReader) return;
                    if (recordsFound > 0) {
                        new PrefsManager(MainActivity.this).setLastSyncTimestamp(System.currentTimeMillis());
                        if (!HealthConnectReader.sameSnapshot(baseline, reading)) {
                            onNewReadingRecorded(reading, false);
                            HealthReading fresh = HealthConnectReader.freshAlertReading(reading, System.currentTimeMillis());
                            if (fresh != null) evaluateReading(fresh);
                        }
                    }
                    if (isFinishing() || isDestroyed()) return;
                    new android.app.AlertDialog.Builder(MainActivity.this)
                            .setTitle(recordsFound > 0 ? "Kết quả đồng bộ" : "Chưa có dữ liệu Health Connect")
                            .setMessage(details != null && !details.isEmpty() ? details : "Chưa có bản ghi phù hợp; kiểm tra ứng dụng đồng hồ và quyền.")
                            .setPositiveButton("Đóng", null)
                            .setNeutralButton("Quyền Health Connect", (d,w) -> healthConnectReader.openPermissionsScreen(MainActivity.this))
                            .show();
                });
            }

            @Override
            public void onError(String message) {
                runOnUiThread(() -> {
                    if (!wasPaused && sessionReader == healthConnectReader && !isFinishing() && !isDestroyed())
                        Toast.makeText(MainActivity.this, message, Toast.LENGTH_LONG).show();
                });
            }
        });
    }

    private void setupBleCallbacks() {
        bleWatchManager.setListener(new BleWatchManager.Listener() {
            @Override
            public void onScanResults(List<BleWatchManager.ScannedDevice> devices) {
                scannedDevices.clear();
                scannedDevices.addAll(devices);
                if (currentTab == 1) refreshCurrentTab();
            }

            @Override
            public void onConnectionStateChanged(boolean connected, String deviceName, String statusMessage) {
                lastBleStatus = statusMessage;
                if (currentTab == 1) refreshCurrentTab();
                Toast.makeText(MainActivity.this, statusMessage, Toast.LENGTH_SHORT).show();
            }

            @Override
            public void onVitalUpdate(int heartRate, int spo2, int batteryPct, String deviceName) {
                if (heartRate <= 0 && spo2 <= 0) return;
                HealthReading r = new HealthReading();
                r.timestamp = System.currentTimeMillis();
                r.heartRate = Math.max(0, heartRate);
                r.spo2 = Math.max(0, spo2);
                r.steps = phoneStepTracker.getTodaySteps();
                r.batteryPercent = batteryPct;
                r.source = "BLE Trực tiếp (" + deviceName + ")";

                long now = System.currentTimeMillis();
                UserProfile profile = new PrefsManager(MainActivity.this).loadProfile();
                HealthAnalysisResult check = HealthAnalyzer.analyze(r, profile);
                boolean significant = (heartRate > 0 && Math.abs(heartRate - lastBleUiHr) >= 5)
                        || (spo2 > 0 && Math.abs(spo2 - lastBleUiSpo2) >= 2)
                        || check.overallLevel != HealthAnalysisResult.Level.NORMAL;
                if (now - lastBleUiSaveMs >= 15_000L || significant) {
                    lastBleUiSaveMs = now;
                    if (heartRate > 0) lastBleUiHr = heartRate;
                    if (spo2 > 0) lastBleUiSpo2 = spo2;
                    onNewReadingRecorded(r, true);
                }
            }
        });
    }

    public void startBleScan() {
        if (!bleWatchManager.hasScanAndConnectPermissions()) {
            requestEssentialPermissions();
            Toast.makeText(this, "Vui lòng bấm Cho phép quyền 'Thiết bị ở gần' (Bluetooth) rồi bấm Quét lại!", Toast.LENGTH_LONG).show();
            return;
        }
        lastBleStatus = "🔍 Đang quét thiết bị Bluetooth BLE (12 giây)...";
        bleWatchManager.startScan(12000L);
        if (currentTab == 1) refreshCurrentTab();
    }

    public void connectBleDevice(BleWatchManager.ScannedDevice dev) {
        if (!bleWatchManager.hasScanAndConnectPermissions()) {
            requestEssentialPermissions();
            Toast.makeText(this, "Vui lòng cấp quyền Bluetooth (Thiết bị ở gần) trước!", Toast.LENGTH_LONG).show();
            return;
        }
        PrefsManager prefs = new PrefsManager(this);
        prefs.saveBleDevice(dev.address, dev.name);
        if (prefs.isMonitorServiceEnabled()) {
            bleWatchManager.disconnect();
            startService(new Intent(this, HealthMonitorService.class).setAction(HealthMonitorService.ACTION_REFRESH_BLE));
            lastBleStatus = "Đã yêu cầu kết nối qua giám sát nền";
            refreshCurrentTab();
        } else {
            bleWatchManager.connect(dev.address, dev.name);
        }
    }

    public void disconnectBle() {
        PrefsManager prefs = new PrefsManager(this);
        prefs.saveBleDevice("", "");
        if (prefs.isMonitorServiceEnabled())
            startService(new Intent(this, HealthMonitorService.class).setAction(HealthMonitorService.ACTION_REFRESH_BLE));
        bleWatchManager.disconnect();
        lastBleStatus = "Đã ngắt kết nối BLE";
        if (currentTab == 1) refreshCurrentTab();
    }

    public void toggleMonitorService(boolean enable) {
        PrefsManager prefs = new PrefsManager(this);
        prefs.setMonitorServiceEnabled(enable);
        Intent svc = new Intent(this, HealthMonitorService.class);
        if (enable) {
            bleWatchManager.disconnect();
            try {
                if (Build.VERSION.SDK_INT >= 26) startForegroundService(svc);
                else startService(svc);
                Toast.makeText(this, "Đã yêu cầu bật giám sát nền; xem thông báo trạng thái.", Toast.LENGTH_SHORT).show();
            } catch (Exception e) {
                prefs.setMonitorServiceEnabled(false);
                Toast.makeText(this, "Không khởi động được giám sát nền. Kiểm tra quyền hệ thống.", Toast.LENGTH_LONG).show();
            }
        } else {
            stopService(svc);
            Toast.makeText(this, "Đã tắt giám sát nền.", Toast.LENGTH_SHORT).show();
        }
        refreshCurrentTab();
    }

    public void onNewReadingRecorded(HealthReading r, boolean evaluateAlerts) {
        DatabaseHelper.getInstance(this).insertReading(r);
        refreshCurrentTab();

        if (evaluateAlerts) evaluateReading(r);
    }

    private void evaluateReading(HealthReading r) {
        UserProfile profile = new PrefsManager(this).loadProfile();
        HealthAnalysisResult res = HealthAnalyzer.analyze(r, profile);

        if (res.overallLevel == HealthAnalysisResult.Level.CRITICAL) {
            if (profile.voiceAlert) speakAloud(res.speechSummary);
            triggerSosCountdown("NGUY HIỂM (Chỉ số bất thường)", res.shortReason, r);
        } else if (res.overallLevel == HealthAnalysisResult.Level.WARNING && profile.voiceAlert) {
            speakAloud(res.speechSummary);
        }
    }

    // ==================== SOS COUNTDOWN & ALERT DISPATCH ====================

    public void triggerSosCountdown(String severity, String reason, HealthReading reading) {
        if (isFinishing() || isDestroyed() || (activeSosDialog != null && activeSosDialog.isShowing())) return;

        UserProfile profile = new PrefsManager(this).loadProfile();
        int seconds = Math.max(5, profile.sosCountdownSec);

        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(this, 20);
        box.setPadding(p, p, p, p);
        box.setBackgroundColor(UiHelper.COLOR_DANGER_SOFT);

        TextView msgTv = UiHelper.createBodyText(this,
                "Phát hiện: " + reason + "\n\nỨng dụng sẽ xử lý theo các kênh cảnh báo đã bật. Có thể cần bấm gửi hoặc gọi thủ công. Đếm ngược:",
                16, UiHelper.COLOR_TEXT);
        box.addView(msgTv);

        TextView countTv = new TextView(this);
        countTv.setText(seconds + " giây");
        countTv.setTextSize(38);
        countTv.setTypeface(null, Typeface.BOLD);
        countTv.setTextColor(UiHelper.COLOR_DANGER);
        countTv.setGravity(Gravity.CENTER);
        countTv.setPadding(0, UiHelper.dp(this, 12), 0, UiHelper.dp(this, 12));
        box.addView(countTv);

        AlertDialog.Builder builder = new AlertDialog.Builder(this)
                .setTitle("🚨 CẢNH BÁO KHẨN CẤP")
                .setView(box)
                .setCancelable(false)
                .setPositiveButton("GỬI NGAY LẬP TỨC", (d, w) -> {
                    cancelSosTimer();
                    dispatchEmergencyNow(severity, reason, reading);
                })
                .setNegativeButton("TÔI ỔN - HỦY BÁO ĐỘNG", (d, w) -> {
                    cancelSosTimer();
                    voiceAdvisor.stop();
                    Toast.makeText(this, "Đã hủy cảnh báo khẩn cấp.", Toast.LENGTH_SHORT).show();
                });

        activeSosDialog = builder.create();
        activeSosDialog.show();

        activeSosTimer = new CountDownTimer(seconds * 1000L, 1000L) {
            @Override
            public void onTick(long millisUntilFinished) {
                countTv.setText(((millisUntilFinished / 1000) + 1) + " giây");
            }

            @Override
            public void onFinish() {
                if (activeSosDialog != null && activeSosDialog.isShowing()) {
                    activeSosDialog.dismiss();
                }
                dispatchEmergencyNow(severity, reason, reading);
            }
        }.start();
    }

    private void cancelSosTimer() {
        if (activeSosTimer != null) {
            activeSosTimer.cancel();
            activeSosTimer = null;
        }
    }

    public void dispatchEmergencyNow(String severity, String reason, HealthReading reading) {
        alertDispatcher.dispatchEmergency(severity, reason, reading, true, !severity.startsWith("SOS THỦ CÔNG"), voiceAdvisor, report -> {
            refreshCurrentTab();
            showDispatchReportDialog(report);
        });
    }

    public void openBuiltInEmail(List<String> emails, String subject, String body) {
        alertDispatcher.openEmailChooser(emails, subject, body);
    }

    private void showDispatchReportDialog(AlertDispatcher.DispatchReport r) {
        if (isFinishing() || isDestroyed()) return;
        LinearLayout box = new LinearLayout(this);
        final AlertDialog[] reportDialog = new AlertDialog[1];
        box.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(this, 16);
        box.setPadding(p, p, p, p);

        box.addView(UiHelper.createCalloutBox(this, "Gọi điện khẩn cấp", r.callStatus,
                UiHelper.COLOR_DANGER_SOFT, UiHelper.COLOR_DANGER));
        box.addView(UiHelper.createCalloutBox(this, "Tin nhắn SMS (+ GPS)", r.smsStatus,
                r.smsSentAuto ? UiHelper.COLOR_SUCCESS_SOFT : UiHelper.COLOR_BLUE_SOFT,
                r.smsSentAuto ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_BLUE));
        box.addView(UiHelper.createCalloutBox(this, "Gửi Email cảnh báo", r.emailStatus,
                r.emailSentAuto ? UiHelper.COLOR_SUCCESS_SOFT : UiHelper.COLOR_MINT_BG,
                r.emailSentAuto ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_PRIMARY));
        box.addView(UiHelper.createSpacer(this, 6));

        if (r.skipped) {
            // No new dispatch; status above explains why.
        } else if (!r.hasContacts) {
            Button goSettings = UiHelper.createPrimaryButton(this, "Thêm SĐT & Email người thân ngay", "#DC2626");
            goSettings.setOnClickListener(v -> {
                if (reportDialog[0] != null) reportDialog[0].dismiss();
                switchTab(4);
            });
            box.addView(goSettings);
        } else {
            if (!r.emailSentAuto && !r.emailSubmissionUncertain && !r.allEmails.isEmpty()) {
                Button btnMail = UiHelper.createPrimaryButton(this, "Mở Mail có sẵn trên máy để gửi ngay", "#0F766E");
                btnMail.setOnClickListener(v -> alertDispatcher.openEmailChooser(r.allEmails, r.emailSubject, r.emailBody));
                box.addView(btnMail);
            }
            if (!r.primaryPhone.isEmpty()) {
                Button btnCall = UiHelper.createOutlineButton(this, "Gọi lại " + r.primaryName + " (" + r.primaryPhone + ")", UiHelper.COLOR_DANGER);
                btnCall.setOnClickListener(v -> alertDispatcher.placePhoneCall(r.primaryPhone));
                box.addView(btnCall);
            }
            if (!r.smsSentAuto && !r.smsSubmittedAuto && !r.allPhones.isEmpty()) {
                Button btnSms = UiHelper.createOutlineButton(this, "Mở sẵn Tin nhắn SMS (+ GPS)", UiHelper.COLOR_BLUE);
                btnSms.setOnClickListener(v -> alertDispatcher.openSmsComposer(r.allPhones, r.smsBody));
                box.addView(btnSms);
            }
        }

        ScrollView sv = new ScrollView(this);
        sv.addView(box);

        reportDialog[0] = new AlertDialog.Builder(this)
                .setTitle("Trạng thái xử lý cảnh báo")
                .setView(sv)
                .setPositiveButton("Đóng", null)
                .show();
    }

    public void showSimulation(HealthReading reading) {
        UserProfile profile = new PrefsManager(this).loadProfile();
        HealthAnalysisResult analysis = HealthAnalyzer.analyze(reading, profile);
        new AlertDialog.Builder(this)
                .setTitle("Mô phỏng • không gửi thật")
                .setMessage(analysis.shortReason + "\n\nKhông lưu vào hồ sơ, không gọi, không gửi SMS hoặc email.")
                .setPositiveButton("Đóng", null).show();
    }

    public void speakAloud(String text) {
        if (voiceAdvisor != null) voiceAdvisor.speak(text);
    }

    // ==================== PERMISSIONS & LIFECYCLE ====================

    public void requestEssentialPermissions() {
        if (Build.VERSION.SDK_INT < 23) return;
        List<String> needed = new ArrayList<>();
        com.antam.seniorcare.alert.DirectSmsHelper.addTelephonyPermissionsIfNeeded(this, needed);
        addIfMissing(needed, Manifest.permission.ACCESS_COARSE_LOCATION);
        addIfMissing(needed, Manifest.permission.ACCESS_FINE_LOCATION);
        if (Build.VERSION.SDK_INT >= 31) {
            addIfMissing(needed, Manifest.permission.BLUETOOTH_SCAN);
            addIfMissing(needed, Manifest.permission.BLUETOOTH_CONNECT);
        }
        if (Build.VERSION.SDK_INT >= 33) {
            addIfMissing(needed, Manifest.permission.POST_NOTIFICATIONS);
        }
        if (Build.VERSION.SDK_INT >= 29) {
            addIfMissing(needed, Manifest.permission.ACTIVITY_RECOGNITION);
        }
        if (!needed.isEmpty()) {
            requestPermissions(needed.toArray(new String[0]), REQ_PERMISSIONS);
        }
    }

    private void addIfMissing(List<String> list, String perm) {
        if (Build.VERSION.SDK_INT >= 23 && checkSelfPermission(perm) != PackageManager.PERMISSION_GRANTED) {
            list.add(perm);
        }
    }

    private static final int REQ_PICK_CONTACT = 201;
    private static final int REQ_SCAN_QR = 202;
    private boolean waitingCccdClipboard = false;
    private boolean wasPaused = false;

    public void pickContactForEmergency() {
        try {
            Intent pick = new Intent(Intent.ACTION_PICK, android.provider.ContactsContract.CommonDataKinds.Phone.CONTENT_URI);
            startActivityForResult(pick, REQ_PICK_CONTACT);
        } catch (Exception e) {
            Toast.makeText(this, "Không mở được Danh bạ: " + e.getMessage(), Toast.LENGTH_LONG).show();
        }
    }

    public void launchCccdScannerFlow() {
        // 1. If user already copied CCCD QR text to clipboard, import immediately!
        String clip = readClipboardText();
        if (com.antam.seniorcare.data.CccdParser.looksLikeCccdQr(clip)) {
            applyCccdQrString(clip);
            return;
        }

        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(this, 16);
        box.setPadding(p, p, p, p);

        box.addView(UiHelper.createBodyText(this,
                "Hỗ trợ tự động trích xuất Họ tên, Ngày sinh (tự tính Tuổi), Giới tính và Địa chỉ thường trú từ mã QR ở góc trên bên phải thẻ CCCD gắn chip Việt Nam.\n\n" +
                "Cách nhanh nhất trên Xiaomi / Samsung / Huawei:\n" +
                "1. Bấm 'Mở Máy quét QR / Camera' bên dưới.\n" +
                "2. Đưa mã QR trên góc thẻ CCCD vào khung hình → bấm Sao chép (Copy).\n" +
                "3. Quay lại An Tâm Cao Tuổi — ứng dụng TỰ ĐỘNG điền hồ sơ ngay!",
                14, UiHelper.COLOR_TEXT));

        android.widget.EditText etRaw = UiHelper.createInput(this, "Hoặc dán chuỗi QR CCCD vào đây...", "");
        box.addView(etRaw);

        AlertDialog dlg = new AlertDialog.Builder(this)
                .setTitle("🪪 Quét mã QR trên CCCD gắn chip")
                .setView(box)
                .setPositiveButton("Áp dụng chuỗi đã dán", (d, w) -> {
                    if (!applyCccdQrString(etRaw.getText().toString())) {
                        Toast.makeText(this, "Chuỗi chưa đúng định dạng QR CCCD (cần dạng: SốCCCD|CMND|HọTên|DDMMYYYY|GiớiTính|ĐịaChỉ|NgàyCấp)", Toast.LENGTH_LONG).show();
                    }
                })
                .setNeutralButton("📷 Mở Máy quét QR / Camera", (d, w) -> openExternalQrOrCamera())
                .setNegativeButton("Đóng", null)
                .create();
        dlg.show();
    }

    private void openExternalQrOrCamera() {
        waitingCccdClipboard = true;
        // Try standard ZXing QR intent first
        try {
            Intent zxing = new Intent("com.google.zxing.client.android.SCAN");
            zxing.putExtra("SCAN_MODE", "QR_CODE_MODE");
            startActivityForResult(zxing, REQ_SCAN_QR);
            return;
        } catch (Exception ignored) {}

        // Try Xiaomi built-in Scanner app if present
        String[] scannerPkgs = {"com.xiaomi.scanner", "com.huawei.scanner", "com.sec.android.app.camera"};
        for (String pkg : scannerPkgs) {
            try {
                Intent launch = getPackageManager().getLaunchIntentForPackage(pkg);
                if (launch != null) {
                    Toast.makeText(this, "Hãy quét mã QR trên CCCD → bấm Sao chép → quay lại ứng dụng!", Toast.LENGTH_LONG).show();
                    startActivity(launch);
                    return;
                }
            } catch (Exception ignored) {}
        }

        // Fallback to default device Camera app
        try {
            Intent cam = new Intent(android.provider.MediaStore.INTENT_ACTION_STILL_IMAGE_CAMERA);
            Toast.makeText(this, "Hướng Camera vào mã QR góc trên thẻ CCCD → bấm Sao chép → quay lại ứng dụng!", Toast.LENGTH_LONG).show();
            startActivity(cam);
        } catch (Exception e) {
            waitingCccdClipboard = false;
            Toast.makeText(this, "Hãy dùng Zalo hoặc Camera quét mã QR CCCD → Sao chép rồi dán vào ô trên!", Toast.LENGTH_LONG).show();
        }
    }

    private String readClipboardText() {
        try {
            android.content.ClipboardManager cm = (android.content.ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
            if (cm != null && cm.hasPrimaryClip() && cm.getPrimaryClip() != null && cm.getPrimaryClip().getItemCount() > 0) {
                CharSequence cs = cm.getPrimaryClip().getItemAt(0).coerceToText(this);
                return cs != null ? cs.toString() : "";
            }
        } catch (Exception ignored) {}
        return "";
    }

    private boolean applyCccdQrString(String raw) {
        com.antam.seniorcare.data.CccdParser.CccdInfo info = com.antam.seniorcare.data.CccdParser.parse(raw);
        if (info == null) return false;

        PrefsManager prefs = new PrefsManager(this);
        UserProfile p = prefs.loadProfile();
        if (!info.fullName.isEmpty()) p.fullName = info.fullName;
        if (info.age > 0) p.age = info.age;
        p.gender = info.gender;
        p.cccdNumber = info.cccdNumber;
        p.address = info.address;
        prefs.saveProfile(p);
        refreshCurrentTab();

        new AlertDialog.Builder(this)
                .setTitle("✅ Đã đọc thông tin từ CCCD")
                .setMessage("• Họ tên: " + info.fullName +
                        "\n• Ngày sinh: " + info.dobFormatted + " (" + info.age + " tuổi)" +
                        "\n• Giới tính: " + info.gender +
                        "\n• Địa chỉ: " + info.address)
                .setPositiveButton("Tuyệt vời", null)
                .show();
        return true;
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (resultCode != RESULT_OK || data == null) return;

        if (requestCode == REQ_PICK_CONTACT) {
            android.net.Uri uri = data.getData();
            if (uri == null) return;
            String pickedName = "";
            String pickedPhone = "";
            String[] proj = {
                    android.provider.ContactsContract.CommonDataKinds.Phone.DISPLAY_NAME,
                    android.provider.ContactsContract.CommonDataKinds.Phone.NUMBER
            };
            try (android.database.Cursor c = getContentResolver().query(uri, proj, null, null, null)) {
                if (c != null && c.moveToFirst()) {
                    pickedName = c.getString(0);
                    pickedPhone = c.getString(1);
                }
            } catch (Exception ignored) {}

            if (pickedName == null) pickedName = "";
            if (pickedPhone == null) pickedPhone = "";
            SettingsTab.showAddContactDialog(this, pickedName, AlertDispatcher.sanitizePhone(pickedPhone));
        } else if (requestCode == REQ_SCAN_QR) {
            waitingCccdClipboard = false;
            String scanned = data.getStringExtra("SCAN_RESULT");
            if (!applyCccdQrString(scanned)) {
                Toast.makeText(this, "Mã QR vừa quét không phải thẻ CCCD gắn chip Việt Nam!", Toast.LENGTH_LONG).show();
            }
        }
    }

    @Override
    protected void onResume() {
        super.onResume();
        IntentFilter filter = new IntentFilter(HealthMonitorService.ACTION_DATA_UPDATED);
        if (Build.VERSION.SDK_INT >= 33) {
            registerReceiver(dataUpdateReceiver, filter, Context.RECEIVER_NOT_EXPORTED);
        } else {
            registerReceiver(dataUpdateReceiver, filter);
        }
        if (wasPaused) {
            healthConnectReader = new HealthConnectReader(this);
            wasPaused = false;
            if (waitingCccdClipboard) {
                waitingCccdClipboard = false;
                // Delay 350ms so Android 10+ window focus is established before reading clipboard
                contentContainer.postDelayed(() -> {
                    String clip = readClipboardText();
                    if (com.antam.seniorcare.data.CccdParser.looksLikeCccdQr(clip)) {
                        applyCccdQrString(clip);
                    }
                }, 350L);
            }
            refreshCurrentTab();
        }
    }

    @Override
    protected void onPause() {
        super.onPause();
        wasPaused = true;
        if (healthConnectReader != null) healthConnectReader.shutdown();
        try { unregisterReceiver(dataUpdateReceiver); } catch (Exception ignored) {}
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        cancelSosTimer();
        if (healthConnectReader != null) healthConnectReader.shutdown();
        if (bleWatchManager != null) bleWatchManager.disconnect();
        if (phoneStepTracker != null) phoneStepTracker.stop();
        if (voiceAdvisor != null) voiceAdvisor.shutdown();
    }
}
