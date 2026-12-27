package com.antam.seniorcare.watch;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.health.connect.HealthConnectException;
import android.health.connect.AggregateRecordsRequest;
import android.health.connect.AggregateRecordsResponse;
import android.health.connect.datatypes.units.Energy;
import android.health.connect.HealthConnectManager;
import android.health.connect.ReadRecordsRequestUsingFilters;
import android.health.connect.ReadRecordsResponse;
import android.health.connect.TimeInstantRangeFilter;
import android.health.connect.datatypes.BloodPressureRecord;
import android.health.connect.datatypes.DataOrigin;
import android.health.connect.datatypes.Metadata;
import android.health.connect.datatypes.HeartRateRecord;
import android.health.connect.datatypes.OxygenSaturationRecord;
import android.health.connect.datatypes.RespiratoryRateRecord;
import android.health.connect.datatypes.SleepSessionRecord;
import android.health.connect.datatypes.StepsRecord;
import android.health.connect.datatypes.TotalCaloriesBurnedRecord;
import android.os.OutcomeReceiver;

import com.antam.seniorcare.model.HealthReading;

import java.time.Duration;
import java.time.Instant;
import java.time.LocalDate;
import java.time.ZoneId;
import java.util.Set;
import java.util.TreeSet;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Isolated Android 14+ (API 34+) Health Connect implementation.
 * Kept in a separate class so Android 8-13 (API 26-33) ART class verification
 * never loads android.health.connect.* classes and never throws NoClassDefFoundError.
 */
final class HealthConnectApi34Impl {

    private HealthConnectApi34Impl() {}
    private static String measurementNote(String label, long time) {
        if (time <= 0) return "";
        return " • " + label + " " + new java.text.SimpleDateFormat("HH:mm dd/MM", java.util.Locale.getDefault()).format(new java.util.Date(time));
    }

    static void openPermissionsScreen(Activity activity) {
        try {
            Intent intent = new Intent(HealthConnectManager.ACTION_MANAGE_HEALTH_PERMISSIONS);
            intent.putExtra(Intent.EXTRA_PACKAGE_NAME, activity.getPackageName());
            activity.startActivity(intent);
        } catch (Exception e) {
            try {
                Intent fallback = new Intent("android.health.connect.action.HEALTH_HOME_SETTINGS");
                activity.startActivity(fallback);
            } catch (Exception ignored) {}
        }
    }

    private static String origin(Metadata data) {
        return data == null || data.getDataOrigin() == null ? "" : data.getDataOrigin().getPackageName();
    }

    private static String origins(Set<DataOrigin> data) {
        TreeSet<String> result = new TreeSet<>();
        if (data != null) for (DataOrigin d : data) if (d != null && d.getPackageName() != null) result.add(d.getPackageName());
        return join(result);
    }

    private static String join(Iterable<String> data) {
        StringBuilder out = new StringBuilder();
        for (String d : data) { if (out.length() > 0) out.append(", "); out.append(d); }
        return out.toString();
    }

    private static String errorLabel(HealthConnectException e) {
        if (e.getErrorCode() == HealthConnectException.ERROR_SECURITY) return "Thiếu quyền hoặc không cho đọc nền";
        if (e.getErrorCode() == HealthConnectException.ERROR_RATE_LIMIT_EXCEEDED) return "Giới hạn lượt đọc; thử lại sau";
        if (e.getErrorCode() == HealthConnectException.ERROR_DATA_SYNC_IN_PROGRESS) return "Đang đồng bộ; thử lại sau";
        return "Lỗi Health Connect (" + e.getErrorCode() + ")";
    }

    private interface ResultReader<T> { String accept(T response); }
    private interface Request<T> { void start(OutcomeReceiver<T, HealthConnectException> receiver); }

    private static <T> void runMetric(Context context, String permission, int idx,
                                      HealthConnectDiagnostics results, Runnable finishOne,
                                      Request<T> request, ResultReader<T> reader) {
        java.util.concurrent.atomic.AtomicBoolean completed = new java.util.concurrent.atomic.AtomicBoolean();
        // Protect each metric from double decrement if the provider invokes then throws.
        java.util.function.BiConsumer<Boolean, String> finish = (success, detail) -> {
            if (completed.compareAndSet(false, true)) {
                results.complete(idx, success, detail);
                finishOne.run();
            }
        };
        if (context.checkSelfPermission(permission) != android.content.pm.PackageManager.PERMISSION_GRANTED) {
            finish.accept(false, "Chưa cấp quyền");
            return;
        }
        try {
            request.start(new OutcomeReceiver<T, HealthConnectException>() {
                public void onResult(T response) {
                    if (completed.get()) return;
                    try {
                        // Empty string = observed reading but origin unspecified. Null = no valid reading.
                        String source = reader.accept(response);
                        finish.accept(source != null, source != null ? source : "Không có dữ liệu hợp lệ trong khoảng đọc");
                    } catch (RuntimeException e) {
                        finish.accept(false, "Không giải mã được bản ghi");
                    }
                }
                public void onError(HealthConnectException e) { finish.accept(false, errorLabel(e)); }
            });
        } catch (SecurityException e) {
            finish.accept(false, "Thiếu quyền hoặc không cho đọc nền");
        } catch (RuntimeException e) {
            finish.accept(false, "Không khởi tạo được truy vấn");
        }
    }

    static void syncLatest(Context context, ExecutorService executor,
                           HealthReading baseline, HealthConnectReader.Callback callback) {
        HealthConnectManager hcm = (HealthConnectManager) context.getSystemService(Context.HEALTHCONNECT_SERVICE);
        if (hcm == null) { callback.onError("Thiết bị không có dịch vụ Health Connect."); return; }
        HealthReading merged = new HealthReading();
        Instant now = Instant.now();
        TimeInstantRangeFilter filter24h = new TimeInstantRangeFilter.Builder()
                .setStartTime(now.minus(Duration.ofHours(24))).setEndTime(now).build();
        Instant today = LocalDate.now().atStartOfDay(ZoneId.systemDefault()).toInstant();
        // Strictly increasing range even at local midnight.
        TimeInstantRangeFilter filterToday = new TimeInstantRangeFilter.Builder()
                .setStartTime(today.isBefore(now) ? today : now.minusMillis(1)).setEndTime(now).build();
        TimeInstantRangeFilter filter7d = new TimeInstantRangeFilter.Builder()
                .setStartTime(now.minus(Duration.ofDays(7))).setEndTime(now).build();
        HealthConnectDiagnostics results = new HealthConnectDiagnostics();
        AtomicInteger remaining = new AtomicInteger(7);
        Runnable finishOne = () -> {
            if (remaining.decrementAndGet() == 0) {
                merged.source = results.sourceSummary()
                        + measurementNote("Tim", merged.heartRateMeasuredAt)
                        + measurementNote("SpO2", merged.spo2MeasuredAt)
                        + measurementNote("HA", merged.bloodPressureMeasuredAt);
                callback.onSuccess(merged, results.successCount(), results.report());
            }
        };

        ReadRecordsRequestUsingFilters<HeartRateRecord> hr = new ReadRecordsRequestUsingFilters.Builder<>(HeartRateRecord.class)
                .setTimeRangeFilter(filter24h).setAscending(false).setPageSize(20).build();
        runMetric(context, "android.permission.health.READ_HEART_RATE", 0, results, finishOne,
                cb -> hcm.readRecords(hr, executor, cb), (ReadRecordsResponse<HeartRateRecord> response) -> {
            long latestTs = 0; int latestBpm = 0; String source = "";
            for (HeartRateRecord r : response.getRecords()) for (HeartRateRecord.HeartRateSample sample : r.getSamples()) {
                long t = sample.getTime().toEpochMilli();
                if (t > latestTs && t <= now.toEpochMilli() && t >= now.minus(Duration.ofHours(24)).toEpochMilli()
                        && sample.getBeatsPerMinute() > 0 && sample.getBeatsPerMinute() <= Integer.MAX_VALUE) {
                    latestTs = t; latestBpm = (int) sample.getBeatsPerMinute(); source = origin(r.getMetadata());
                }
            }
            if (latestBpm == 0) return null;
            synchronized (merged) { merged.heartRate = latestBpm; merged.heartRateMeasuredAt = latestTs; }
            return source;
        });
        ReadRecordsRequestUsingFilters<OxygenSaturationRecord> sp = new ReadRecordsRequestUsingFilters.Builder<>(OxygenSaturationRecord.class)
                .setTimeRangeFilter(filter24h).setAscending(false).setPageSize(10).build();
        runMetric(context, "android.permission.health.READ_OXYGEN_SATURATION", 1, results, finishOne,
                cb -> hcm.readRecords(sp, executor, cb), (ReadRecordsResponse<OxygenSaturationRecord> response) -> {
            for (OxygenSaturationRecord r : response.getRecords()) {
                int pct = (int) Math.round(r.getPercentage().getValue());
                long t = r.getTime().toEpochMilli();
                if (pct > 0 && pct <= 100 && t <= now.toEpochMilli() && t >= now.minus(Duration.ofHours(24)).toEpochMilli()) {
                    synchronized (merged) { merged.spo2 = pct; merged.spo2MeasuredAt = t; }
                    return origin(r.getMetadata());
                }
            }
            return null;
        });
        AggregateRecordsRequest<Long> steps = new AggregateRecordsRequest.Builder<Long>(filterToday)
                .addAggregationType(StepsRecord.STEPS_COUNT_TOTAL).build();
        runMetric(context, "android.permission.health.READ_STEPS", 2, results, finishOne,
                cb -> hcm.aggregate(steps, executor, cb), (AggregateRecordsResponse<Long> response) -> {
            Long count = response.get(StepsRecord.STEPS_COUNT_TOTAL);
            if (count == null || count < 0) return null;
            synchronized (merged) { merged.steps = (int) Math.min(count, Integer.MAX_VALUE); }
            return origins(response.getDataOrigins(StepsRecord.STEPS_COUNT_TOTAL));
        });
        AggregateRecordsRequest<Long> sleep = new AggregateRecordsRequest.Builder<Long>(filter24h)
                .addAggregationType(SleepSessionRecord.SLEEP_DURATION_TOTAL).build();
        runMetric(context, "android.permission.health.READ_SLEEP", 3, results, finishOne,
                cb -> hcm.aggregate(sleep, executor, cb), (AggregateRecordsResponse<Long> response) -> {
            Long ms = response.get(SleepSessionRecord.SLEEP_DURATION_TOTAL);
            if (ms == null || ms <= 0) return null;
            synchronized (merged) { merged.sleepHours = Math.round(ms / 360000.0) / 10.0; }
            return origins(response.getDataOrigins(SleepSessionRecord.SLEEP_DURATION_TOTAL));
        });
        ReadRecordsRequestUsingFilters<BloodPressureRecord> bp = new ReadRecordsRequestUsingFilters.Builder<>(BloodPressureRecord.class)
                .setTimeRangeFilter(filter7d).setAscending(false).setPageSize(5).build();
        runMetric(context, "android.permission.health.READ_BLOOD_PRESSURE", 4, results, finishOne,
                cb -> hcm.readRecords(bp, executor, cb), (ReadRecordsResponse<BloodPressureRecord> response) -> {
            for (BloodPressureRecord r : response.getRecords()) {
                int sys = (int) Math.round(r.getSystolic().getInMillimetersOfMercury());
                int dia = (int) Math.round(r.getDiastolic().getInMillimetersOfMercury());
                long t = r.getTime().toEpochMilli();
                if (sys > 0 && dia > 0 && t <= now.toEpochMilli() && t >= now.minus(Duration.ofDays(7)).toEpochMilli()) {
                    synchronized (merged) { merged.systolicBp = sys; merged.diastolicBp = dia; merged.bloodPressureMeasuredAt = t; }
                    return origin(r.getMetadata());
                }
            }
            return null;
        });
        ReadRecordsRequestUsingFilters<RespiratoryRateRecord> rr = new ReadRecordsRequestUsingFilters.Builder<>(RespiratoryRateRecord.class)
                .setTimeRangeFilter(filter24h).setAscending(false).setPageSize(5).build();
        runMetric(context, "android.permission.health.READ_RESPIRATORY_RATE", 5, results, finishOne,
                cb -> hcm.readRecords(rr, executor, cb), (ReadRecordsResponse<RespiratoryRateRecord> response) -> {
            for (RespiratoryRateRecord r : response.getRecords()) {
                int rate = (int) Math.round(r.getRate());
                if (rate > 0) { synchronized (merged) { merged.respiratoryRate = rate; } return origin(r.getMetadata()); }
            }
            return null;
        });
        AggregateRecordsRequest<Energy> cal = new AggregateRecordsRequest.Builder<Energy>(filterToday)
                .addAggregationType(TotalCaloriesBurnedRecord.ENERGY_TOTAL).build();
        runMetric(context, "android.permission.health.READ_TOTAL_CALORIES_BURNED", 6, results, finishOne,
                cb -> hcm.aggregate(cal, executor, cb), (AggregateRecordsResponse<Energy> response) -> {
            Energy energy = response.get(TotalCaloriesBurnedRecord.ENERGY_TOTAL);
            if (energy == null || !Double.isFinite(energy.getInCalories()) || energy.getInCalories() < 0) return null;
            synchronized (merged) { merged.caloriesBurned = (int) Math.min(Integer.MAX_VALUE, Math.round(energy.getInCalories()/1000.0)); }
            return origins(response.getDataOrigins(TotalCaloriesBurnedRecord.ENERGY_TOTAL));
        });
    }
}
