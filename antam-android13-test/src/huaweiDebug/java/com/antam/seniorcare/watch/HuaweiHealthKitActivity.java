package com.antam.seniorcare.watch;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import com.antam.seniorcare.BuildConfig;
import com.huawei.hms.hihealth.HuaweiHiHealth;
import com.huawei.hms.hihealth.data.DataType;
import com.huawei.hms.hihealth.data.Field;
import com.huawei.hms.hihealth.data.HealthDataTypes;
import com.huawei.hms.hihealth.data.HealthFields;
import com.huawei.hms.hihealth.data.SamplePoint;
import com.huawei.hms.hihealth.data.SampleSet;
import com.huawei.hms.hihealth.data.Scopes;
import com.huawei.hms.hihealth.data.Value;
import com.huawei.hms.hihealth.options.ReadOptions;
import com.huawei.hms.hihealth.result.HealthKitAuthResult;
import com.huawei.hms.hihealth.result.ReadReply;
import com.huawei.hms.support.api.entity.auth.Scope;

import java.text.DateFormat;
import java.util.ArrayList;
import java.util.Calendar;
import java.util.Date;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.TimeUnit;

/** Official SDK foreground-only TEST. No storage, alert routing, health-data logging or writes. */
public final class HuaweiHealthKitActivity extends Activity {
    private static final int AUTH = 1704;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Set<String> grants = new HashSet<>();
    private TextView status, heart, oxygen, steps;
    private Button authorize, read, clear;
    private int epoch, pending;
    private boolean awaitingAuth, foreground, busy, destroyed;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE | WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        ScrollView scroll = new ScrollView(this);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int pad = (int)(16 * getResources().getDisplayMetrics().density);
        root.setPadding(pad, pad, pad, pad);
        scroll.addView(root);
        root.addView(label("Huawei Health Kit • TEST", 22));
        root.addView(label("Nguồn: SDK Huawei Health. Chưa chứng minh số liệu đến từ Watch Fit 4 Pro. Chỉ đọc khi mở màn hình; không cấp cứu, không lưu, không gửi người khác.", 15));
        status = label(BuildConfig.HUAWEI_CONFIGURED ? "Chưa cấp quyền" :
                "Bản kiểm biên dịch. Chưa có mã ứng dụng và chữ ký được Huawei phê duyệt.", 16);
        root.addView(status);
        authorize = new Button(this); authorize.setText("Cấp quyền Huawei Health"); root.addView(authorize);
        read = new Button(this); read.setText("Đọc dữ liệu Huawei"); root.addView(read);
        clear = new Button(this); clear.setText("Xóa kết quả phiên này"); root.addView(clear);
        heart = label("", 17); root.addView(heart);
        oxygen = label("", 17); root.addView(oxygen);
        steps = label("", 17); root.addView(steps);
        root.addView(label("Đồng bộ đồng hồ vào Huawei Health trước. Dữ liệu có thể đến chậm. Muốn thu hồi quyền: vào cài đặt quyền chia sẻ dữ liệu của tài khoản/Huawei Health.", 14));
        setContentView(scroll);
        resetValues();
        authorize.setOnClickListener(v -> requestAccess());
        read.setOnClickListener(v -> checkAndRead());
        clear.setOnClickListener(v -> invalidateSession("Đã xóa phiên; cấp quyền lại để đọc."));
        updateButtons();
    }
    private TextView label(String text, int sp) {
        TextView t = new TextView(this); t.setText(text); t.setTextSize(sp);
        t.setPadding(0, 12, 0, 12);
        return t;
    }
    @Override protected void onResume() {
        super.onResume();
        foreground = true;
        updateButtons();
    }
    @Override protected void onStop() {
        foreground = false;
        // Preserve only the pending official authorization flow; never display old health values.
        if (!awaitingAuth) {
            invalidateSession("Phiên đã đóng. Cấp quyền lại khi mở.");
            if (BuildConfig.HUAWEI_CONFIGURED) {
                try { HuaweiHiHealth.disconnect(); } catch (RuntimeException ignored) { }
            }
        }
        else resetValues();
        super.onStop();
    }
    @Override protected void onDestroy() {
        destroyed = true;
        epoch++;
        grants.clear();
        handler.removeCallbacksAndMessages(null);
        super.onDestroy();
    }
    private void updateButtons() {
        if (authorize == null || destroyed) return;
        authorize.setEnabled(BuildConfig.HUAWEI_CONFIGURED && foreground && !awaitingAuth && !busy);
        read.setEnabled(BuildConfig.HUAWEI_CONFIGURED && foreground && !grants.isEmpty() && !awaitingAuth && !busy);
        clear.setEnabled(foreground && !awaitingAuth);
    }
    private void resetValues() {
        heart.setText("Nhịp tim: —");
        oxygen.setText(BuildConfig.HUAWEI_SPO2 ? "SpO₂: —" : "SpO₂: chưa phê duyệt phạm vi");
        steps.setText("Bước hôm nay: —");
    }
    private void invalidateSession(String message) {
        epoch++; pending = 0; busy = false;
        handler.removeCallbacksAndMessages(null);
        grants.clear();
        resetValues(); status.setText(message); updateButtons();
    }
    private boolean active(int token) {
        return !destroyed && foreground && token == epoch;
    }
    private void requestAccess() {
        if (!BuildConfig.HUAWEI_CONFIGURED || !foreground || busy || awaitingAuth) return;
        invalidateSession("Đang yêu cầu quyền chỉ đọc…");
        List<String> requested = new ArrayList<>();
        requested.add(Scopes.HEALTHKIT_HEARTRATE_READ);
        requested.add(Scopes.HEALTHKIT_STEP_READ);
        if (BuildConfig.HUAWEI_SPO2) requested.add(Scopes.HEALTHKIT_OXYGEN_SATURATION_READ);
        try {
            Intent intent = HuaweiHiHealth.getSettingController(this)
                    .requestAuthorizationIntent(requested.toArray(new String[0]), true);
            if (intent == null) { status.setText("Huawei không trả về màn hình cấp quyền."); return; }
            awaitingAuth = true; updateButtons();
            startActivityForResult(intent, AUTH);
        } catch (RuntimeException e) {
            awaitingAuth = false;
            invalidateSession("Không mở được Huawei Health Kit. Kiểm tra HMS Core, tài khoản và đăng ký ứng dụng.");
        }
    }
    @Override protected void onActivityResult(int request, int code, Intent data) {
        super.onActivityResult(request, code, data);
        if (request != AUTH || destroyed) return;
        awaitingAuth = false; grants.clear();
        if (code != RESULT_OK || data == null) {
            invalidateSession("Chưa cấp quyền hoặc đã hủy.");
            return;
        }
        try {
            HealthKitAuthResult result = HuaweiHiHealth.getSettingController(this)
                    .parseHealthKitAuthResultFromIntent(data);
            if (result != null && result.isSuccess() && result.getAuthAccount() != null
                    && result.getAuthAccount().getAuthorizedScopes() != null) {
                for (Scope scope : result.getAuthAccount().getAuthorizedScopes()) {
                    if (scope == null) continue;
                    String uri = scope.getScopeUri();
                    if (Scopes.HEALTHKIT_HEARTRATE_READ.equals(uri)
                            || Scopes.HEALTHKIT_STEP_READ.equals(uri)
                            || (BuildConfig.HUAWEI_SPO2 && Scopes.HEALTHKIT_OXYGEN_SATURATION_READ.equals(uri))) grants.add(uri);
                }
            }
            status.setText(grants.isEmpty() ? "Chưa có quyền đọc được xác nhận." :
                    "Đã cấp " + grants.size() + "/" + (BuildConfig.HUAWEI_SPO2 ? 3 : 2) + " quyền. Bấm Đọc để kiểm tra liên kết và dữ liệu.");
        } catch (RuntimeException e) {
            invalidateSession("Không xác minh được quyền Huawei. Cấp lại quyền.");
        }
        updateButtons();
    }
    private void checkAndRead() {
        if (!BuildConfig.HUAWEI_CONFIGURED || !foreground || busy || grants.isEmpty()) return;
        int token = ++epoch;
        busy = true; resetValues(); updateButtons();
        status.setText("Đang kiểm tra chia sẻ dữ liệu Huawei Health…");
        handler.postDelayed(() -> {
            if (active(token) && busy) invalidateSession("Quá thời gian phản hồi. Hãy kiểm tra mạng, HMS Core và quyền chia sẻ.");
        }, 30000);
        try {
            HuaweiHiHealth.getSettingController(this).getHealthAppAuthorization()
                    .addOnSuccessListener(this, linked -> {
                        if (!active(token)) return;
                        if (!Boolean.TRUE.equals(linked)) {
                            invalidateSession("Huawei Health chưa cho phép chia sẻ dữ liệu.");
                            return;
                        }
                        readGranted(token);
                    }).addOnFailureListener(this, err -> {
                        if (active(token)) invalidateSession("Không kiểm tra được quyền chia sẻ Huawei Health.");
                    });
        } catch (RuntimeException e) {
            invalidateSession("Không truy cập được dịch vụ Huawei Health Kit.");
        }
    }
    private void readGranted(int token) {
        boolean hr = grants.contains(Scopes.HEALTHKIT_HEARTRATE_READ);
        boolean sp = HuaweiReadPolicy.canReadSpO2(BuildConfig.HUAWEI_SPO2,
                grants.contains(Scopes.HEALTHKIT_OXYGEN_SATURATION_READ));
        boolean st = grants.contains(Scopes.HEALTHKIT_STEP_READ);
        heart.setText(hr ? "Nhịp tim: đang đọc…" : "Nhịp tim: chưa cấp quyền");
        if (BuildConfig.HUAWEI_SPO2) oxygen.setText(sp ? "SpO₂: đang đọc…" : "SpO₂: chưa cấp quyền");
        steps.setText(st ? "Bước hôm nay: đang đọc…" : "Bước hôm nay: chưa cấp quyền");
        pending = (hr ? 1 : 0) + (sp ? 1 : 0) + (st ? 1 : 0);
        if (pending == 0) { invalidateSession("Chưa có quyền đọc dữ liệu."); return; }
        long end = System.currentTimeMillis();
        if (hr) readMetric(token, end, DataType.DT_INSTANTANEOUS_HEART_RATE, Field.FIELD_BPM, 300, heart, "Nhịp tim", " bpm");
        if (sp) readMetric(token, end, HealthDataTypes.DT_INSTANTANEOUS_SPO2, HealthFields.FIELD_SATURATION, 100, oxygen, "SpO₂", "%");
        if (st) readSteps(token, end);
    }
    private void finished(int token) {
        if (!active(token)) return;
        if (--pending == 0) {
            busy = false;
            handler.removeCallbacksAndMessages(null);
            status.setText("Đã kiểm tra các phạm vi được cấp. Không có dữ liệu không đồng nghĩa chỉ số bằng 0.");
            updateButtons();
        }
    }
    private void readMetric(int token, long end, DataType type, Field field, double max, TextView view, String name, String unit) {
        long start = end - HuaweiReadPolicy.WINDOW_MS;
        try {
            ReadOptions options = new ReadOptions.Builder().read(type).setTimeRange(start, end, TimeUnit.MILLISECONDS)
                    .allowRemoteInquiry().build();
            HuaweiHiHealth.getDataController(this).read(options)
                    .addOnSuccessListener(this, reply -> {
                        if (!active(token)) return;
                        try {
                            Metric latest = latest(reply, type, field, start, end, max);
                            view.setText(latest == null ? name + ": chưa có mẫu hợp lệ trong 24 giờ" :
                                    name + ": " + String.format(Locale.getDefault(), "%.1f", latest.value) + unit +
                                    "\nMẫu trả về: " + formatTime(latest.time));
                        } catch (RuntimeException e) { view.setText(name + ": không xác minh được dữ liệu"); }
                        finished(token);
                    }).addOnFailureListener(this, err -> {
                        if (!active(token)) return;
                        view.setText(name + ": không đọc được; kiểm tra quyền và đồng bộ");
                        finished(token);
                    });
        } catch (RuntimeException e) { if (active(token)) { view.setText(name + ": không đọc được"); finished(token); } }
    }
    private static final class Metric {
        long time; double value;
        Metric(long time, double value) { this.time = time; this.value = value; }
    }
    private static Metric latest(ReadReply reply, DataType type, Field field, long start, long end, double max) {
        if (reply == null || reply.getSampleSets() == null) return null;
        Metric best = null;
        boolean ambiguous = false;
        for (SampleSet set : reply.getSampleSets()) {
            if (set == null || !type.equals(set.getDataType()) || set.getSamplePoints() == null) continue;
            for (SamplePoint point : set.getSamplePoints()) {
                if (point == null || point.getFieldValues() == null) continue;
                Value value = point.getFieldValues().get(field.getName());
                if (value == null || !value.isSet()) continue;
                long time = point.getSamplingTime(TimeUnit.MILLISECONDS);
                if (time <= 0) time = point.getEndTime(TimeUnit.MILLISECONDS);
                double v = value.asFloatValue();
                if (!HuaweiReadPolicy.validPoint(time, start, end, v, max)) continue;
                if (best == null || time > best.time) { best = new Metric(time, v); ambiguous = false; }
                else if (time == best.time && v != best.value) ambiguous = true;
            }
        }
        return ambiguous ? null : best;
    }
    private void readSteps(int token, long requestEnd) {
        Calendar midnight = Calendar.getInstance();
        midnight.setTimeInMillis(requestEnd);
        midnight.set(Calendar.HOUR_OF_DAY, 0); midnight.set(Calendar.MINUTE, 0);
        midnight.set(Calendar.SECOND, 0); midnight.set(Calendar.MILLISECOND, 0);
        long start = midnight.getTimeInMillis();
        midnight.add(Calendar.DAY_OF_MONTH, 1);
        long dayEnd = midnight.getTimeInMillis();
        try {
            HuaweiHiHealth.getDataController(this).readTodaySummation(DataType.DT_CONTINUOUS_STEPS_DELTA)
                    .addOnSuccessListener(this, sample -> {
                        if (!active(token)) return;
                        try {
                            String result = "Bước hôm nay: chưa xác minh số tổng";
                            if (sample != null && sample.getSamplePoints() != null && sample.getSamplePoints().size() == 1) {
                                SamplePoint p = sample.getSamplePoints().get(0);
                                if (p != null && p.getFieldValues() != null) {
                                    Value value = p.getFieldValues().get(Field.FIELD_STEPS_DELTA.getName());
                                    long time = p.getEndTime(TimeUnit.MILLISECONDS);
                                    int count = value == null || !value.isSet() ? -1 : value.asIntValue();
                                    // Today's aggregate period may end after the request time; label period, never imply a recent measurement.
                                    if (HuaweiReadPolicy.validSteps(time, start, dayEnd, count)
                                            && System.currentTimeMillis() < dayEnd)
                                        result = "Bước hôm nay: " + count + "\nTổng ngày do Huawei trả về; chưa xác minh thời điểm đồng bộ.";
                                }
                            }
                            steps.setText(result);
                        } catch (RuntimeException e) { steps.setText("Bước hôm nay: không xác minh được dữ liệu"); }
                        finished(token);
                    }).addOnFailureListener(this, err -> {
                        if (!active(token)) return;
                        steps.setText("Bước hôm nay: không đọc được; kiểm tra quyền và đồng bộ");
                        finished(token);
                    });
        } catch (RuntimeException e) { if (active(token)) { steps.setText("Bước hôm nay: không đọc được"); finished(token); } }
    }
    private static String formatTime(long time) {
        return DateFormat.getDateTimeInstance(DateFormat.SHORT, DateFormat.SHORT).format(new Date(time));
    }
}
