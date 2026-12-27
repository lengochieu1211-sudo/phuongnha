package com.antam.seniorcare.data;

import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.database.sqlite.SQLiteDatabase;
import android.database.sqlite.SQLiteOpenHelper;

import com.antam.seniorcare.model.AlertLog;
import com.antam.seniorcare.model.EmergencyContact;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.MealEntry;
import com.antam.seniorcare.model.ReminderItem;

import java.util.ArrayList;
import java.util.Calendar;
import java.util.List;

public class DatabaseHelper extends SQLiteOpenHelper {
    private static final String DB_NAME = "antam_seniorcare.db";
    private static final int DB_VERSION = 2;

    private static DatabaseHelper instance;

    public static synchronized DatabaseHelper getInstance(Context context) {
        if (instance == null) {
            instance = new DatabaseHelper(context.getApplicationContext());
        }
        return instance;
    }

    private DatabaseHelper(Context context) {
        super(context, DB_NAME, null, DB_VERSION);
    }

    @Override
    public void onCreate(SQLiteDatabase db) {
        db.execSQL("CREATE TABLE health_readings (" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT," +
                "timestamp INTEGER NOT NULL," +
                "hr_measured_at INTEGER DEFAULT 0," +
                "spo2_measured_at INTEGER DEFAULT 0," +
                "bp_measured_at INTEGER DEFAULT 0," +
                "heart_rate INTEGER DEFAULT 0," +
                "spo2 INTEGER DEFAULT 0," +
                "steps INTEGER DEFAULT 0," +
                "sleep_hours REAL DEFAULT 0," +
                "sys_bp INTEGER DEFAULT 0," +
                "dia_bp INTEGER DEFAULT 0," +
                "resp_rate INTEGER DEFAULT 0," +
                "calories_burned INTEGER DEFAULT 0," +
                "battery_pct INTEGER DEFAULT -1," +
                "source TEXT)");

        db.execSQL("CREATE TABLE emergency_contacts (" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT," +
                "name TEXT NOT NULL," +
                "relation TEXT," +
                "phone TEXT," +
                "email TEXT," +
                "is_primary INTEGER DEFAULT 0)");

        db.execSQL("CREATE TABLE meals (" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT," +
                "timestamp INTEGER NOT NULL," +
                "meal_type TEXT," +
                "food_name TEXT NOT NULL," +
                "calories INTEGER DEFAULT 0," +
                "carbs_g REAL DEFAULT 0," +
                "sugar_g REAL DEFAULT 0," +
                "sodium_mg INTEGER DEFAULT 0," +
                "protein_g REAL DEFAULT 0," +
                "fiber_g REAL DEFAULT 0," +
                "gi INTEGER DEFAULT 50," +
                "has_caffeine INTEGER DEFAULT 0," +
                "note TEXT)");

        db.execSQL("CREATE TABLE reminders (" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT," +
                "title TEXT NOT NULL," +
                "category TEXT," +
                "hour INTEGER NOT NULL," +
                "minute INTEGER NOT NULL," +
                "enabled INTEGER DEFAULT 1," +
                "message TEXT)");

        db.execSQL("CREATE TABLE alert_logs (" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT," +
                "timestamp INTEGER NOT NULL," +
                "severity TEXT," +
                "reason TEXT," +
                "channels_sent TEXT)");

        seedDefaults(db);
    }

    private void seedDefaults(SQLiteDatabase db) {
        // Default helpful reminders for Vietnamese seniors
        insertReminderInternal(db, "Uống nước ấm & đo chỉ số sáng", "Đo chỉ số", 7, 0, false,
                "Chào buổi sáng! Bác hãy uống 1 ly nước ấm và kiểm tra nhịp tim, SpO2 trên đồng hồ nhé.");
        insertReminderInternal(db, "Uống thuốc buổi sáng", "Thuốc", 8, 0, false,
                "Đã đến giờ uống thuốc sáng sau ăn. Bác nhớ uống đủ liều theo đơn bác sĩ.");
        insertReminderInternal(db, "Uống nước giữa buổi sáng", "Uống nước", 10, 30, false,
                "Bác hãy uống thêm 1 ly nước lọc để tuần hoàn máu tốt và ổn định huyết áp.");
        insertReminderInternal(db, "Đi bộ nhẹ buổi chiều", "Vận động", 16, 30, false,
                "Thời tiết chiều mát mẻ, bác hãy đi bộ nhẹ nhàng 15 đến 20 phút để đạt mục tiêu bước chân.");
        insertReminderInternal(db, "Uống thuốc buổi tối", "Thuốc", 20, 0, false,
                "Đã đến giờ uống thuốc buổi tối và chuẩn bị nghỉ ngơi sớm cho giấc ngủ sâu.");

        // Never insert fictitious clinical measurements into a live history.

    }

    private void insertReminderInternal(SQLiteDatabase db, String title, String category,
                                        int hour, int minute, boolean enabled, String msg) {
        ContentValues cv = new ContentValues();
        cv.put("title", title);
        cv.put("category", category);
        cv.put("hour", hour);
        cv.put("minute", minute);
        cv.put("enabled", enabled ? 1 : 0);
        cv.put("message", msg);
        db.insert("reminders", null, cv);
    }

    @Override
    public void onUpgrade(SQLiteDatabase db, int oldVersion, int newVersion) {
        if (oldVersion < 2) {
            db.execSQL("ALTER TABLE health_readings ADD COLUMN hr_measured_at INTEGER DEFAULT 0");
            db.execSQL("ALTER TABLE health_readings ADD COLUMN spo2_measured_at INTEGER DEFAULT 0");
            db.execSQL("ALTER TABLE health_readings ADD COLUMN bp_measured_at INTEGER DEFAULT 0");
        }
    }

    // ==================== HEALTH READINGS ====================

    public long insertReading(HealthReading r) {
        SQLiteDatabase db = getWritableDatabase();
        ContentValues cv = new ContentValues();
        cv.put("timestamp", r.timestamp);
        cv.put("hr_measured_at", r.heartRateMeasuredAt);
        cv.put("spo2_measured_at", r.spo2MeasuredAt);
        cv.put("bp_measured_at", r.bloodPressureMeasuredAt);
        cv.put("heart_rate", r.heartRate);
        cv.put("spo2", r.spo2);
        cv.put("steps", r.steps);
        cv.put("sleep_hours", r.sleepHours);
        cv.put("sys_bp", r.systolicBp);
        cv.put("dia_bp", r.diastolicBp);
        cv.put("resp_rate", r.respiratoryRate);
        cv.put("calories_burned", r.caloriesBurned);
        cv.put("battery_pct", r.batteryPercent);
        cv.put("source", r.source);
        long id = db.insert("health_readings", null, cv);
        r.id = id;
        return id;
    }

    public void updateLatestSteps(int steps) {
        HealthReading latest = getLatestReading();
        if (latest == null || !sameLocalDate(latest.timestamp, System.currentTimeMillis())) {
            HealthReading r = new HealthReading();
            r.steps = steps;
            r.source = "Cảm biến bước chân điện thoại";
            insertReading(r);
            return;
        }
        if (steps >= 0 && steps != latest.steps && "Cảm biến bước chân điện thoại".equals(latest.source)) {
            ContentValues cv = new ContentValues();
            cv.put("steps", steps);
            getWritableDatabase().update("health_readings", cv, "id=?", new String[]{String.valueOf(latest.id)});
        }
    }

    private static boolean sameLocalDate(long a, long b) {
        Calendar ca = Calendar.getInstance(); ca.setTimeInMillis(a);
        Calendar cb = Calendar.getInstance(); cb.setTimeInMillis(b);
        return ca.get(Calendar.YEAR) == cb.get(Calendar.YEAR)
                && ca.get(Calendar.DAY_OF_YEAR) == cb.get(Calendar.DAY_OF_YEAR);
    }

    public void pruneOldReadings(int keepDays) {
        long cutoff = System.currentTimeMillis() - keepDays * 24L * 3600_000L;
        getWritableDatabase().delete("health_readings", "timestamp < ?", new String[]{String.valueOf(cutoff)});
    }

    public HealthReading getLatestReading() {
        SQLiteDatabase db = getReadableDatabase();
        try (Cursor c = db.rawQuery("SELECT * FROM health_readings WHERE (source IS NULL OR source NOT LIKE 'Dữ liệu mẫu%') ORDER BY timestamp DESC LIMIT 1", null)) {
            if (c.moveToFirst()) return readReading(c);
        }
        return null;
    }

    public List<HealthReading> getRecentReadings(int limit) {
        List<HealthReading> list = new ArrayList<>();
        SQLiteDatabase db = getReadableDatabase();
        try (Cursor c = db.rawQuery("SELECT * FROM health_readings WHERE (source IS NULL OR source NOT LIKE 'Dữ liệu mẫu%') ORDER BY timestamp DESC LIMIT ?",
                new String[]{String.valueOf(limit)})) {
            while (c.moveToNext()) {
                list.add(readReading(c));
            }
        }
        return list;
    }

    public List<HealthReading> getReadingsSince(long sinceMillis) {
        List<HealthReading> list = new ArrayList<>();
        SQLiteDatabase db = getReadableDatabase();
        try (Cursor c = db.rawQuery("SELECT * FROM health_readings WHERE timestamp >= ? AND (source IS NULL OR source NOT LIKE 'Dữ liệu mẫu%') ORDER BY timestamp ASC",
                new String[]{String.valueOf(sinceMillis)})) {
            while (c.moveToNext()) {
                list.add(readReading(c));
            }
        }
        return list;
    }

    private HealthReading readReading(Cursor c) {
        HealthReading r = new HealthReading();
        r.id = c.getLong(c.getColumnIndexOrThrow("id"));
        r.timestamp = c.getLong(c.getColumnIndexOrThrow("timestamp"));
        r.heartRateMeasuredAt = c.getLong(c.getColumnIndexOrThrow("hr_measured_at"));
        r.spo2MeasuredAt = c.getLong(c.getColumnIndexOrThrow("spo2_measured_at"));
        r.bloodPressureMeasuredAt = c.getLong(c.getColumnIndexOrThrow("bp_measured_at"));
        r.heartRate = c.getInt(c.getColumnIndexOrThrow("heart_rate"));
        r.spo2 = c.getInt(c.getColumnIndexOrThrow("spo2"));
        r.steps = c.getInt(c.getColumnIndexOrThrow("steps"));
        r.sleepHours = c.getDouble(c.getColumnIndexOrThrow("sleep_hours"));
        r.systolicBp = c.getInt(c.getColumnIndexOrThrow("sys_bp"));
        r.diastolicBp = c.getInt(c.getColumnIndexOrThrow("dia_bp"));
        r.respiratoryRate = c.getInt(c.getColumnIndexOrThrow("resp_rate"));
        r.caloriesBurned = c.getInt(c.getColumnIndexOrThrow("calories_burned"));
        r.batteryPercent = c.getInt(c.getColumnIndexOrThrow("battery_pct"));
        r.source = c.getString(c.getColumnIndexOrThrow("source"));
        return r;
    }

    // ==================== EMERGENCY CONTACTS ====================

    public long insertContact(EmergencyContact contact) {
        SQLiteDatabase db = getWritableDatabase();
        if (contact.isPrimary) {
            ContentValues reset = new ContentValues();
            reset.put("is_primary", 0);
            db.update("emergency_contacts", reset, null, null);
        }
        ContentValues cv = new ContentValues();
        cv.put("name", contact.name);
        cv.put("relation", contact.relation);
        cv.put("phone", contact.phone);
        cv.put("email", contact.email);
        cv.put("is_primary", contact.isPrimary ? 1 : 0);
        long id = db.insert("emergency_contacts", null, cv);
        contact.id = id;
        return id;
    }

    public void deleteContact(long id) {
        getWritableDatabase().delete("emergency_contacts", "id=?", new String[]{String.valueOf(id)});
    }

    public void setPrimaryContact(long id) {
        SQLiteDatabase db = getWritableDatabase();
        ContentValues reset = new ContentValues();
        reset.put("is_primary", 0);
        db.update("emergency_contacts", reset, null, null);
        ContentValues set = new ContentValues();
        set.put("is_primary", 1);
        db.update("emergency_contacts", set, "id=?", new String[]{String.valueOf(id)});
    }

    public List<EmergencyContact> getAllContacts() {
        List<EmergencyContact> list = new ArrayList<>();
        SQLiteDatabase db = getReadableDatabase();
        try (Cursor c = db.rawQuery("SELECT * FROM emergency_contacts ORDER BY is_primary DESC, id ASC", null)) {
            while (c.moveToNext()) {
                list.add(new EmergencyContact(
                        c.getLong(c.getColumnIndexOrThrow("id")),
                        c.getString(c.getColumnIndexOrThrow("name")),
                        c.getString(c.getColumnIndexOrThrow("relation")),
                        c.getString(c.getColumnIndexOrThrow("phone")),
                        c.getString(c.getColumnIndexOrThrow("email")),
                        c.getInt(c.getColumnIndexOrThrow("is_primary")) == 1
                ));
            }
        }
        return list;
    }

    // ==================== MEALS ====================

    public long insertMeal(MealEntry m) {
        SQLiteDatabase db = getWritableDatabase();
        ContentValues cv = new ContentValues();
        cv.put("timestamp", m.timestamp);
        cv.put("meal_type", m.mealType);
        cv.put("food_name", m.foodName);
        cv.put("calories", m.calories);
        cv.put("carbs_g", m.carbsG);
        cv.put("sugar_g", m.sugarG);
        cv.put("sodium_mg", m.sodiumMg);
        cv.put("protein_g", m.proteinG);
        cv.put("fiber_g", m.fiberG);
        cv.put("gi", m.glycemicIndex);
        cv.put("has_caffeine", m.hasCaffeine ? 1 : 0);
        cv.put("note", m.note);
        long id = db.insert("meals", null, cv);
        m.id = id;
        return id;
    }

    public void deleteMeal(long id) {
        getWritableDatabase().delete("meals", "id=?", new String[]{String.valueOf(id)});
    }

    public List<MealEntry> getTodayMeals() {
        Calendar cal = Calendar.getInstance();
        cal.set(Calendar.HOUR_OF_DAY, 0);
        cal.set(Calendar.MINUTE, 0);
        cal.set(Calendar.SECOND, 0);
        cal.set(Calendar.MILLISECOND, 0);
        long startOfDay = cal.getTimeInMillis();
        cal.add(Calendar.DAY_OF_YEAR, 1);
        long nextDay = cal.getTimeInMillis();

        List<MealEntry> list = new ArrayList<>();
        SQLiteDatabase db = getReadableDatabase();
        try (Cursor c = db.rawQuery("SELECT * FROM meals WHERE timestamp >= ? AND timestamp < ? ORDER BY timestamp DESC",
                new String[]{String.valueOf(startOfDay), String.valueOf(nextDay)})) {
            while (c.moveToNext()) {
                MealEntry m = new MealEntry();
                m.id = c.getLong(c.getColumnIndexOrThrow("id"));
                m.timestamp = c.getLong(c.getColumnIndexOrThrow("timestamp"));
                m.mealType = c.getString(c.getColumnIndexOrThrow("meal_type"));
                m.foodName = c.getString(c.getColumnIndexOrThrow("food_name"));
                m.calories = c.getInt(c.getColumnIndexOrThrow("calories"));
                m.carbsG = c.getDouble(c.getColumnIndexOrThrow("carbs_g"));
                m.sugarG = c.getDouble(c.getColumnIndexOrThrow("sugar_g"));
                m.sodiumMg = c.getInt(c.getColumnIndexOrThrow("sodium_mg"));
                m.proteinG = c.getDouble(c.getColumnIndexOrThrow("protein_g"));
                m.fiberG = c.getDouble(c.getColumnIndexOrThrow("fiber_g"));
                m.glycemicIndex = c.getInt(c.getColumnIndexOrThrow("gi"));
                m.hasCaffeine = c.getInt(c.getColumnIndexOrThrow("has_caffeine")) == 1;
                m.note = c.getString(c.getColumnIndexOrThrow("note"));
                list.add(m);
            }
        }
        return list;
    }

    // ==================== REMINDERS ====================

    public long insertReminder(ReminderItem r) {
        SQLiteDatabase db = getWritableDatabase();
        ContentValues cv = new ContentValues();
        cv.put("title", r.title);
        cv.put("category", r.category);
        cv.put("hour", r.hour);
        cv.put("minute", r.minute);
        cv.put("enabled", r.enabled ? 1 : 0);
        cv.put("message", r.message);
        long id = db.insert("reminders", null, cv);
        r.id = id;
        return id;
    }

    public void updateReminderEnabled(long id, boolean enabled) {
        ContentValues cv = new ContentValues();
        cv.put("enabled", enabled ? 1 : 0);
        getWritableDatabase().update("reminders", cv, "id=?", new String[]{String.valueOf(id)});
    }

    public void deleteReminder(long id) {
        getWritableDatabase().delete("reminders", "id=?", new String[]{String.valueOf(id)});
    }

    public List<ReminderItem> getAllReminders() {
        List<ReminderItem> list = new ArrayList<>();
        SQLiteDatabase db = getReadableDatabase();
        try (Cursor c = db.rawQuery("SELECT * FROM reminders ORDER BY hour ASC, minute ASC", null)) {
            while (c.moveToNext()) {
                list.add(new ReminderItem(
                        c.getLong(c.getColumnIndexOrThrow("id")),
                        c.getString(c.getColumnIndexOrThrow("title")),
                        c.getString(c.getColumnIndexOrThrow("category")),
                        c.getInt(c.getColumnIndexOrThrow("hour")),
                        c.getInt(c.getColumnIndexOrThrow("minute")),
                        c.getInt(c.getColumnIndexOrThrow("enabled")) == 1,
                        c.getString(c.getColumnIndexOrThrow("message"))
                ));
            }
        }
        return list;
    }

    // ==================== ALERT LOGS ====================

    public long insertAlertLog(AlertLog log) {
        SQLiteDatabase db = getWritableDatabase();
        ContentValues cv = new ContentValues();
        cv.put("timestamp", log.timestamp);
        cv.put("severity", log.severity);
        cv.put("reason", log.reason);
        cv.put("channels_sent", log.channelsSent);
        long id = db.insert("alert_logs", null, cv);
        log.id = id;
        return id;
    }

    public List<AlertLog> getRecentAlertLogs(int limit) {
        List<AlertLog> list = new ArrayList<>();
        SQLiteDatabase db = getReadableDatabase();
        try (Cursor c = db.rawQuery("SELECT * FROM alert_logs ORDER BY timestamp DESC LIMIT ?",
                new String[]{String.valueOf(limit)})) {
            while (c.moveToNext()) {
                AlertLog log = new AlertLog();
                log.id = c.getLong(c.getColumnIndexOrThrow("id"));
                log.timestamp = c.getLong(c.getColumnIndexOrThrow("timestamp"));
                log.severity = c.getString(c.getColumnIndexOrThrow("severity"));
                log.reason = c.getString(c.getColumnIndexOrThrow("reason"));
                log.channelsSent = c.getString(c.getColumnIndexOrThrow("channels_sent"));
                list.add(log);
            }
        }
        return list;
    }
}
