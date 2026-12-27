package com.antam.seniorcare.model;

/**
 * Snapshot of vital signs & activity collected from Huawei Watch Fit 3/4 (via Health Connect),
 * standard BLE GATT watches/sensors, phone pedometer, or manual/test input.
 */
public class HealthReading {
    public long id;
    public long heartRateMeasuredAt, spo2MeasuredAt, bloodPressureMeasuredAt; // transient acquisition provenance
    public long timestamp;          // epoch millis
    public int heartRate;           // bpm (0 if unavailable)
    public int spo2;                // percentage 0-100 (0 if unavailable)
    public int steps;               // daily steps count
    public double sleepHours;       // hours slept last night (0 if unavailable)
    public int systolicBp;          // mmHg (0 if unavailable)
    public int diastolicBp;         // mmHg (0 if unavailable)
    public int respiratoryRate;     // breaths/min (0 if unavailable)
    public int caloriesBurned;      // kcal
    public int batteryPercent;      // watch battery % (-1 if unknown)
    public String source;           // e.g. "Health Connect (Huawei Watch Fit 3/4)", "BLE GATT", "Thủ công"

    public HealthReading() {
        this.timestamp = System.currentTimeMillis();
        this.batteryPercent = -1;
        this.source = "Chưa kết nối";
    }

    public HealthReading(long timestamp, int heartRate, int spo2, int steps,
                         double sleepHours, int systolicBp, int diastolicBp,
                         int respiratoryRate, int caloriesBurned, String source) {
        this.timestamp = timestamp;
        this.heartRate = heartRate;
        this.spo2 = spo2;
        this.steps = steps;
        this.sleepHours = sleepHours;
        this.systolicBp = systolicBp;
        this.diastolicBp = diastolicBp;
        this.respiratoryRate = respiratoryRate;
        this.caloriesBurned = caloriesBurned;
        this.batteryPercent = -1;
        this.source = source;
    }
}
