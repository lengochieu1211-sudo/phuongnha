package com.antam.seniorcare.service;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;

import com.antam.seniorcare.R;
import com.antam.seniorcare.alert.AlertDispatcher;
import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.engine.HealthAnalyzer;
import com.antam.seniorcare.engine.VoiceAdvisor;
import com.antam.seniorcare.model.HealthAnalysisResult;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.UserProfile;
import com.antam.seniorcare.ui.MainActivity;
import com.antam.seniorcare.watch.BleWatchManager;
import com.antam.seniorcare.watch.HealthConnectReader;
import com.antam.seniorcare.watch.PhoneStepTracker;

import java.util.List;

/**
 * 24/7 Foreground Monitoring Service:
 * - Periodically syncs Huawei Watch Fit 3/4 & other watches via Health Connect (every 3 minutes)
 * - Maintains BLE GATT live link if a BLE device was saved
 * - Tracks fallback phone steps
 * - Automatically detects critical HR/SpO2 events and dispatches family SMS/Call/Email alerts
 */
public class HealthMonitorService extends Service {
    public static final String CHANNEL_MONITOR = "antam_monitor_channel";
    public static final String ACTION_REFRESH_BLE = "com.antam.seniorcare.REFRESH_BLE";
    private static volatile String bleStatus = "Chưa kết nối BLE";
    public static String getBleStatus() { return bleStatus; }
    private volatile boolean stopping;
    public static final String ACTION_DATA_UPDATED = "com.antam.seniorcare.DATA_UPDATED";
    private static final int NOTIF_ID = 1001;
    private static final long SYNC_INTERVAL_MS = 180_000L; // 3 minutes
    private static final long ALERT_COOLDOWN_MS = 300_000L; // 5 minutes cooldown

    private Handler handler;
    private HealthConnectReader healthConnectReader;
    private BleWatchManager bleWatchManager;
    private PhoneStepTracker stepTracker;
    private VoiceAdvisor voiceAdvisor;
    private AlertDispatcher alertDispatcher;

    private final Runnable periodicSyncTask = new Runnable() {
        @Override
        public void run() {
            if (stopping) return;
            if (bleWatchManager != null && !bleWatchManager.isConnected()) setupBleIfSaved();
            syncFromHealthConnect();
            handler.postDelayed(this, SYNC_INTERVAL_MS);
        }
    };

    private long lastBleDbSaveMs = 0L;
    private int lastBleHr = 0;
    private int lastBleSpo2 = 0;
    private int lastSavedPhoneSteps = 0;

    @Override
    public void onCreate() {
        super.onCreate();
        handler = new Handler(Looper.getMainLooper());
        healthConnectReader = new HealthConnectReader(this);
        bleWatchManager = new BleWatchManager(this);
        stepTracker = new PhoneStepTracker(this);
        voiceAdvisor = new VoiceAdvisor(this);
        alertDispatcher = new AlertDispatcher(this);

        // Keep database compact (30 days retention)
        try { DatabaseHelper.getInstance(this).pruneOldReadings(30); } catch (Exception ignored) {}

        createNotificationChannel();
        Notification initial = buildNotification("Đang chờ dữ liệu; Health Connect nền phụ thuộc quyền và hệ điều hành");
        if (Build.VERSION.SDK_INT >= 34) {
            startForeground(NOTIF_ID, initial, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC);
        } else {
            startForeground(NOTIF_ID, initial);
        }

        setupBleIfSaved();
        stepTracker.start(todaySteps -> {
            if (todaySteps - lastSavedPhoneSteps >= 30) {
                lastSavedPhoneSteps = todaySteps;
                DatabaseHelper.getInstance(this).updateLatestSteps(todaySteps);
                broadcastUpdate();
            }
        });

        handler.post(this::syncFromHealthConnect);
        handler.postDelayed(periodicSyncTask, SYNC_INTERVAL_MS);
    }

    private void setupBleIfSaved() {
        PrefsManager prefs = new PrefsManager(this);
        String mac = prefs.getSavedBleAddress();
        String name = prefs.getSavedBleName();
        if (mac == null || mac.isEmpty()) {
            bleStatus = "Chưa chọn thiết bị BLE"; broadcastUpdate(); return;
        }
        if (!bleWatchManager.hasScanAndConnectPermissions() || !bleWatchManager.isBluetoothEnabled()) {
            bleStatus = "BLE chưa sẵn sàng: kiểm tra quyền và Bluetooth"; updateNotification(bleStatus); broadcastUpdate(); return;
        }
        if (!stopping) {
            if (Build.VERSION.SDK_INT >= 34) {
                try {
                    startForeground(NOTIF_ID, buildNotification("Đang thử kết nối thiết bị BLE"),
                            ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC | ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE);
                } catch (RuntimeException e) {
                    bleStatus = "Không thể bật kiểu dịch vụ BLE nền; kiểm tra quyền";
                    updateNotification(bleStatus); broadcastUpdate(); return;
                }
            }
            bleWatchManager.setListener(new BleWatchManager.Listener() {
                @Override
                public void onScanResults(List<BleWatchManager.ScannedDevice> devices) {}

                @Override
                public void onConnectionStateChanged(boolean connected, String deviceName, String statusMessage) {
                    if (stopping) return;
                    bleStatus = statusMessage;
                    updateNotification(statusMessage);
                    broadcastUpdate();
                }

                @Override
                public void onVitalUpdate(int heartRate, int spo2, int batteryPct, String deviceName) {
                    if (stopping || (heartRate <= 0 && spo2 <= 0)) return;
                    DatabaseHelper db = DatabaseHelper.getInstance(HealthMonitorService.this);
                    HealthReading r = new HealthReading();
                    r.heartRate = Math.max(0, heartRate);
                    r.spo2 = Math.max(0, spo2);
                    r.steps = stepTracker.getTodaySteps();
                    r.source = "BLE Trực tiếp (" + deviceName + ")";
                    r.batteryPercent = batteryPct;
                    // Throttle 1Hz BLE packets: save every 60s or immediately on significant vital shift / danger
                    long now = System.currentTimeMillis();
                    UserProfile profile = new PrefsManager(HealthMonitorService.this).loadProfile();
                    HealthAnalysisResult check = HealthAnalyzer.analyze(r, profile);
                    boolean significantChange = (heartRate > 0 && Math.abs(heartRate - lastBleHr) >= 6)
                            || (spo2 > 0 && Math.abs(spo2 - lastBleSpo2) >= 2)
                            || check.overallLevel != HealthAnalysisResult.Level.NORMAL;
                    if (now - lastBleDbSaveMs >= 60_000L || significantChange) {
                        lastBleDbSaveMs = now;
                        if (heartRate > 0) lastBleHr = heartRate;
                        if (spo2 > 0) lastBleSpo2 = spo2;
                        db.insertReading(r);
                        evaluateAndNotify(r, r);
                    }
                }
            });
            bleWatchManager.connect(mac, name);
        }
    }

    private void syncFromHealthConnect() {
        if (android.os.Build.VERSION.SDK_INT < 34) return; // Legacy Health Connect is foreground-only.
        DatabaseHelper db = DatabaseHelper.getInstance(this);
        HealthReading baseline = db.getLatestReading();
        healthConnectReader.syncLatest(baseline, new HealthConnectReader.Callback() {
            @Override
            public void onSuccess(HealthReading reading, int recordsFound, String details) {
                handler.post(() -> {
                    if (stopping) return;
                    if (recordsFound > 0) {
                        reading.steps = Math.max(reading.steps, stepTracker.getTodaySteps());
                        if (!HealthConnectReader.sameSnapshot(db.getLatestReading(), reading)) db.insertReading(reading);
                        new PrefsManager(HealthMonitorService.this).setLastSyncTimestamp(System.currentTimeMillis());
                        evaluateAndNotify(reading, HealthConnectReader.freshAlertReading(reading, System.currentTimeMillis()));
                    } else {
                        updateNotification("HC chưa có dữ liệu trong lần đồng bộ; hãy kiểm tra quyền mở ứng dụng.");
                    }
                });
            }

            @Override
            public void onError(String message) {
                handler.post(() -> { if (!stopping) updateNotification("HC chưa đồng bộ: kiểm tra quyền/nền."); });
            }
        });
    }

    private void evaluateAndNotify(HealthReading r, HealthReading alertReading) {
        PrefsManager prefs = new PrefsManager(this);
        UserProfile profile = prefs.loadProfile();
        HealthAnalysisResult analysis = HealthAnalyzer.analyze(r, profile);

        String summary = "Tim: " + (r.heartRate > 0 ? r.heartRate + " bpm" : "--") +
                " • SpO2: " + (r.spo2 > 0 ? r.spo2 + "%" : "--") +
                " • Bước: " + r.steps + " (" + analysis.shortReason + ")";
        updateNotification(summary);
        broadcastUpdate();

        if (alertReading != null && !stopping) {
            HealthAnalysisResult fresh = HealthAnalyzer.analyze(alertReading, profile);
            long now = System.currentTimeMillis();
            if (fresh.overallLevel == HealthAnalysisResult.Level.CRITICAL
                    && alertReading.timestamp > prefs.getLastAlertTimestamp()
                    && now - prefs.getLastAlertTimestamp() >= ALERT_COOLDOWN_MS) {
                alertDispatcher.dispatchEmergency("NGUY HIỂM (Tự động)", fresh.shortReason, alertReading,
                        false, true, voiceAdvisor, null);
            }
        }
    }

    private void broadcastUpdate() {
        Intent i = new Intent(ACTION_DATA_UPDATED);
        i.setPackage(getPackageName());
        sendBroadcast(i);
    }

    private void createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel ch = new NotificationChannel(
                    CHANNEL_MONITOR,
                    "Giám sát sức khỏe đồng hồ 24/7",
                    NotificationManager.IMPORTANCE_LOW);
            NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
            if (nm != null) nm.createNotificationChannel(ch);
        }
    }

    private Notification buildNotification(String text) {
        Intent open = new Intent(this, MainActivity.class);
        int piFlags = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0);
        PendingIntent pi = PendingIntent.getActivity(this, 0, open, piFlags);

        Notification.Builder b = (Build.VERSION.SDK_INT >= 26)
                ? new Notification.Builder(this, CHANNEL_MONITOR)
                : new Notification.Builder(this);
        return b.setSmallIcon(R.drawable.ic_notification)
                .setContentTitle("An Tâm Cao Tuổi • Đang theo dõi")
                .setContentText(text)
                .setOngoing(true)
                .setContentIntent(pi)
                .build();
    }

    private void updateNotification(String text) {
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        if (nm != null) nm.notify(NOTIF_ID, buildNotification(text));
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (!new PrefsManager(this).isMonitorServiceEnabled()) {
            stopSelf();
            return START_NOT_STICKY;
        }
        if (intent != null && ACTION_REFRESH_BLE.equals(intent.getAction())) {
            bleWatchManager.disconnect();
            setupBleIfSaved();
        }
        return START_STICKY;
    }

    @Override
    public void onDestroy() {
        stopping = true;
        bleStatus = "Giám sát nền đã dừng";
        handler.removeCallbacksAndMessages(null);
        super.onDestroy();
        if (healthConnectReader != null) healthConnectReader.shutdown();
        if (bleWatchManager != null) bleWatchManager.disconnect();
        if (stepTracker != null) stepTracker.stop();
        if (voiceAdvisor != null) voiceAdvisor.shutdown();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }
}
