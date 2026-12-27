package com.antam.seniorcare.watch;

import android.content.Context;
import android.content.SharedPreferences;
import android.hardware.Sensor;
import android.hardware.SensorEvent;
import android.hardware.SensorEventListener;
import android.hardware.SensorManager;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/**
 * Fallback step tracker using the phone's built-in low-power hardware STEP_COUNTER sensor,
 * useful when a smartwatch hasn't synced steps recently.
 */
public class PhoneStepTracker implements SensorEventListener {
    public interface StepListener {
        void onStepsUpdated(int todaySteps);
    }

    private final SensorManager sensorManager;
    private final Sensor stepSensor;
    private final SharedPreferences prefs;
    private StepListener listener;
    private boolean registered = false;

    public PhoneStepTracker(Context context) {
        Context app = context.getApplicationContext();
        this.sensorManager = (SensorManager) app.getSystemService(Context.SENSOR_SERVICE);
        this.stepSensor = sensorManager != null ? sensorManager.getDefaultSensor(Sensor.TYPE_STEP_COUNTER) : null;
        this.prefs = app.getSharedPreferences("antam_steps_prefs", Context.MODE_PRIVATE);
    }

    public boolean isAvailable() {
        return stepSensor != null;
    }

    public void start(StepListener listener) {
        this.listener = listener;
        if (stepSensor != null && !registered) {
            try {
                registered = sensorManager.registerListener(this, stepSensor, SensorManager.SENSOR_DELAY_NORMAL);
            } catch (SecurityException ignored) {}
        }
    }

    public void stop() {
        if (registered && sensorManager != null) {
            sensorManager.unregisterListener(this);
            registered = false;
        }
    }

    private String todayKey() {
        return "base_" + new SimpleDateFormat("yyyyMMdd", Locale.US).format(new Date());
    }

    public int getTodaySteps() {
        return prefs.getInt("today_" + todayKey(), 0);
    }

    @Override
    public void onSensorChanged(SensorEvent event) {
        if (event.sensor.getType() != Sensor.TYPE_STEP_COUNTER) return;
        float totalSinceBoot = event.values[0];
        String key = todayKey();
        float baseline = prefs.getFloat(key, -1f);
        if (baseline < 0 || totalSinceBoot < baseline) {
            baseline = totalSinceBoot;
            prefs.edit().putFloat(key, baseline).apply();
        }
        int todaySteps = Math.max(0, Math.round(totalSinceBoot - baseline));
        prefs.edit().putInt("today_" + key, todaySteps).apply();
        if (listener != null) {
            listener.onStepsUpdated(todaySteps);
        }
    }

    @Override
    public void onAccuracyChanged(Sensor sensor, int accuracy) {}
}
