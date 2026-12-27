package com.antam.seniorcare.watch;

import android.app.Activity;
import android.content.Context;
import android.content.pm.PackageManager;
import android.os.Build;

import com.antam.seniorcare.model.HealthReading;

import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Safe API-level facade for Android Health Connect.
 * Zero direct android.health.connect.* imports so this class loads safely on Android 8-13 (API 26-33)
 * and delegates to HealthConnectApi34Impl only on Android 14+ (API 34+).
 */
public class HealthConnectReader {

    public interface Callback {
        void onSuccess(HealthReading reading, int recordsFound, String details);
        void onError(String message);
    }

    private final Context context;
    private final boolean foregroundOwner;
    private volatile java.util.concurrent.atomic.AtomicReference<Runnable> legacyCancel;
    private volatile boolean closed;
    private final java.util.concurrent.atomic.AtomicBoolean syncing = new java.util.concurrent.atomic.AtomicBoolean();
    private final ExecutorService executor = Executors.newFixedThreadPool(4);
    private final java.util.concurrent.ScheduledExecutorService timeouts = Executors.newSingleThreadScheduledExecutor();

    public HealthConnectReader(Context context) {
        this.context = context.getApplicationContext();
        this.foregroundOwner = context instanceof Activity;
    }

    public static boolean isSupported() {
        return Build.VERSION.SDK_INT >= 28;
    }

    public boolean isHuaweiHealthInstalled() {
        return isPackageInstalled("com.huawei.health");
    }

    public boolean isLegacyHealthConnectAppInstalled() {
        return isPackageInstalled("com.google.android.apps.healthdata");
    }

    public boolean isPackageInstalled(String pkg) {
        try {
            context.getPackageManager().getPackageInfo(pkg, 0);
            return true;
        } catch (PackageManager.NameNotFoundException e) {
            return false;
        }
    }

    public void openPermissionsScreen(Activity activity) {
        if (!isSupported()) return;
        if (Build.VERSION.SDK_INT >= 34) HealthConnectApi34Impl.openPermissionsScreen(activity);
        else LegacyHealthConnectBridge.showPermissions(activity);
    }

    public boolean isProviderAvailable() {
        return Build.VERSION.SDK_INT >= 34 || (isSupported() && LegacyHealthConnectBridge.available(context));
    }

    public String providerStatusMessage() {
        if (Build.VERSION.SDK_INT >= 34) return "Health Connect hệ thống. Cần cấp quyền đọc và có bản ghi thực tế.";
        if (!isSupported()) return "Health Connect không hỗ trợ phiên bản Android này.";
        return LegacyHealthConnectBridge.statusMessage(context);
    }

    public static String friendlySourceName(String packageName) {
        if (packageName == null || packageName.isEmpty()) return "Health Connect";
        if (packageName.equals("com.huawei.health")) return "Huawei Health";
        if (packageName.contains("shealth") || packageName.contains("samsung")) return "Samsung Health";
        if (packageName.contains("xiaomi") || packageName.contains("mi.health")) return "Mi Fitness / Xiaomi Health";
        if (packageName.contains("huami") || packageName.contains("zepp")) return "Zepp";
        if (packageName.contains("garmin")) return "Garmin Connect";
        if (packageName.contains("fitbit")) return "Fitbit";
        if (packageName.contains("google.android.apps.fitness")) return "Google Fit";
        return "Health Connect (" + packageName + ")";
    }

    public void syncLatest(HealthReading baseline, Callback callback) {
        if (!isSupported()) {
            callback.onError("Health Connect cần Android 9 trở lên và ứng dụng nhà cung cấp phù hợp.");
            return;
        }
        if (Build.VERSION.SDK_INT < 34 && !foregroundOwner) {
            callback.onError("Health Connect Android 9–13: chỉ đọc khi mở ứng dụng.");
            return;
        }
        if (closed || !syncing.compareAndSet(false, true)) {
            callback.onError("Đồng bộ đang chạy hoặc đã kết thúc.");
            return;
        }
        final java.util.concurrent.atomic.AtomicBoolean finished = new java.util.concurrent.atomic.AtomicBoolean();
        final java.util.concurrent.atomic.AtomicReference<Runnable> attemptCancel = new java.util.concurrent.atomic.AtomicReference<>();
        if (Build.VERSION.SDK_INT < 34) legacyCancel = attemptCancel;
        final java.util.concurrent.ScheduledFuture<?> timeout;
        try {
            timeout = timeouts.schedule(() -> {
                if (finished.compareAndSet(false, true)) {
                    Runnable pending = attemptCancel.getAndSet(null);
                    if (pending != null) pending.run();
                    if (legacyCancel == attemptCancel) legacyCancel = null;
                    syncing.set(false);
                    if (!closed) callback.onError("Health Connect chưa phản hồi. Kiểm tra quyền hoặc thử lại.");
                }
            }, 45, java.util.concurrent.TimeUnit.SECONDS);
        } catch (java.util.concurrent.RejectedExecutionException e) {
            if (legacyCancel == attemptCancel) legacyCancel = null;
            syncing.set(false); return;
        }
        Callback guarded = new Callback() {
            public void onSuccess(HealthReading reading, int recordsFound, String details) {
                if (!finished.compareAndSet(false, true)) return;
                timeout.cancel(false); if (legacyCancel == attemptCancel) legacyCancel = null; syncing.set(false);
                if (!closed) callback.onSuccess(reading, recordsFound, details);
            }
            public void onError(String message) {
                if (!finished.compareAndSet(false, true)) return;
                timeout.cancel(false); if (legacyCancel == attemptCancel) legacyCancel = null; syncing.set(false);
                if (!closed) callback.onError(message);
            }
        };
        try {
            if (Build.VERSION.SDK_INT >= 34) HealthConnectApi34Impl.syncLatest(context, executor, baseline, guarded);
            else {
                Runnable cancel = LegacyHealthConnectBridge.syncLatest(context, guarded);
                attemptCancel.set(cancel);
                if (closed || finished.get()) {
                    Runnable pending = attemptCancel.getAndSet(null);
                    if (pending != null) pending.run();
                }
            }
        } catch (RuntimeException e) {
            guarded.onError("Không đọc được Health Connect; kiểm tra quyền và trạng thái kết nối.");
        }
    }

    // Transport freshness window, NOT a medical threshold. Historical values are
    // still shown as observations, but cannot trigger immediate automatic alerts.
    public static HealthReading freshAlertReading(HealthReading r, long nowMs) {
        if (r == null) return null;
        HealthReading result = new HealthReading();
        long start = nowMs - 300_000L;
        if (r.heartRateMeasuredAt > 0 && r.heartRateMeasuredAt >= start && r.heartRateMeasuredAt <= nowMs) result.heartRate = r.heartRate;
        if (r.spo2MeasuredAt > 0 && r.spo2MeasuredAt >= start && r.spo2MeasuredAt <= nowMs) result.spo2 = r.spo2;
        if (r.bloodPressureMeasuredAt > 0 && r.bloodPressureMeasuredAt >= start && r.bloodPressureMeasuredAt <= nowMs) {
            result.systolicBp = r.systolicBp; result.diastolicBp = r.diastolicBp;
        }
        result.timestamp = Math.max(Math.max(result.heartRate > 0 ? r.heartRateMeasuredAt : 0, result.spo2 > 0 ? r.spo2MeasuredAt : 0),
                result.systolicBp > 0 && result.diastolicBp > 0 ? r.bloodPressureMeasuredAt : 0);
        result.source = r.source;
        result.heartRateMeasuredAt = result.heartRate > 0 ? r.heartRateMeasuredAt : 0;
        result.spo2MeasuredAt = result.spo2 > 0 ? r.spo2MeasuredAt : 0;
        result.bloodPressureMeasuredAt = result.systolicBp > 0 ? r.bloodPressureMeasuredAt : 0;
        return result.timestamp > 0 ? result : null;
    }

    // Same data with different sync clock is not a new measurement.
    public static boolean sameSnapshot(HealthReading a, HealthReading b) {
        return a != null && b != null && java.util.Objects.equals(a.source, b.source)
                && a.heartRate == b.heartRate && a.spo2 == b.spo2
                && a.steps == b.steps && a.systolicBp == b.systolicBp && a.diastolicBp == b.diastolicBp
                && a.respiratoryRate == b.respiratoryRate && a.caloriesBurned == b.caloriesBurned
                && Double.compare(a.sleepHours, b.sleepHours) == 0;
    }

    public static boolean shouldEvaluateAlerts(HealthReading r) {
        return freshAlertReading(r, System.currentTimeMillis()) != null;
    }

    public void shutdown() {
        closed = true;
        java.util.concurrent.atomic.AtomicReference<Runnable> current = legacyCancel;
        legacyCancel = null;
        Runnable pending = current == null ? null : current.getAndSet(null);
        if (pending != null) pending.run();
        executor.shutdownNow();
        timeouts.shutdownNow();
    }
}
