package com.antam.seniorcare.data;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Build;

import com.antam.seniorcare.model.UserProfile;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

public class PrefsManager {
    private static final String PREFS_NAME = "antam_seniorcare_prefs";
    private final SharedPreferences prefs;

    public PrefsManager(Context context) {
        this.prefs = context.getApplicationContext().getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
    }

    public UserProfile loadProfile() {
        UserProfile p = new UserProfile();
        p.fullName = prefs.getString("fullName", p.fullName);
        p.age = prefs.getInt("age", p.age);
        p.gender = prefs.getString("gender", p.gender);
        p.cccdNumber = prefs.getString("cccdNumber", p.cccdNumber);
        p.address = prefs.getString("address", p.address);
        p.heightCm = prefs.getInt("heightCm", p.heightCm);
        p.weightKg = prefs.getFloat("weightKg", p.weightKg);

        p.hasHypertension = prefs.getBoolean("hasHypertension", p.hasHypertension);
        p.hasDiabetes = prefs.getBoolean("hasDiabetes", p.hasDiabetes);
        p.hasHeartDisease = prefs.getBoolean("hasHeartDisease", p.hasHeartDisease);
        p.hasCopdAsthma = prefs.getBoolean("hasCopdAsthma", p.hasCopdAsthma);
        p.hasVestibular = prefs.getBoolean("hasVestibular", p.hasVestibular);

        p.hrMinAlert = prefs.getInt("hrMinAlert", p.hrMinAlert);
        p.hrMaxAlert = prefs.getInt("hrMaxAlert", p.hrMaxAlert);
        p.hrCriticalHigh = prefs.getInt("hrCriticalHigh", p.hrCriticalHigh);
        p.spo2Warn = prefs.getInt("spo2Warn", p.spo2Warn);
        p.spo2Critical = prefs.getInt("spo2Critical", p.spo2Critical);
        p.stepGoal = prefs.getInt("stepGoal", p.stepGoal);
        p.bpSysAlert = prefs.getInt("bpSysAlert", p.bpSysAlert);

        p.autoSms = prefs.getBoolean("autoSms", p.autoSms);
        p.autoCall = prefs.getBoolean("autoCall", p.autoCall);
        p.autoEmail = prefs.getBoolean("autoEmail", p.autoEmail);
        p.voiceAlert = prefs.getBoolean("voiceAlert", p.voiceAlert);
        p.sosCountdownSec = prefs.getInt("sosCountdownSec", p.sosCountdownSec);
        p.preferredCallSim = prefs.getInt("preferredCallSim", p.preferredCallSim);
        p.useBuiltInEmail = prefs.getBoolean("useBuiltInEmail", p.useBuiltInEmail);

        p.smtpHost = prefs.getString("smtpHost", p.smtpHost);
        p.smtpPort = prefs.getInt("smtpPort", p.smtpPort);
        p.smtpUser = prefs.getString("smtpUser", p.smtpUser);
        String stored = prefs.getString("smtpPass", "");
        // Never retain legacy plaintext secrets. Migrate only if AndroidKeyStore can protect them.
        if (stored != null && !stored.isEmpty() && !stored.startsWith("ENC_GCM:")) {
            String protectedSecret = encryptSecret(stored);
            prefs.edit().putString("smtpPass", protectedSecret).commit();
            stored = protectedSecret;
        }
        p.smtpPass = decryptSecret(stored);
        return p;
    }

    public void saveProfile(UserProfile p) {
        prefs.edit()
            .putString("fullName", p.fullName)
            .putInt("age", p.age)
            .putString("gender", p.gender)
            .putString("cccdNumber", p.cccdNumber)
            .putString("address", p.address)
            .putInt("heightCm", p.heightCm)
            .putFloat("weightKg", p.weightKg)
            .putBoolean("hasHypertension", p.hasHypertension)
            .putBoolean("hasDiabetes", p.hasDiabetes)
            .putBoolean("hasHeartDisease", p.hasHeartDisease)
            .putBoolean("hasCopdAsthma", p.hasCopdAsthma)
            .putBoolean("hasVestibular", p.hasVestibular)
            .putInt("hrMinAlert", p.hrMinAlert)
            .putInt("hrMaxAlert", p.hrMaxAlert)
            .putInt("hrCriticalHigh", p.hrCriticalHigh)
            .putInt("spo2Warn", p.spo2Warn)
            .putInt("spo2Critical", p.spo2Critical)
            .putInt("stepGoal", p.stepGoal)
            .putInt("bpSysAlert", p.bpSysAlert)
            .putBoolean("autoSms", p.autoSms)
            .putBoolean("autoCall", p.autoCall)
            .putBoolean("autoEmail", p.autoEmail)
            .putBoolean("voiceAlert", p.voiceAlert)
            .putInt("sosCountdownSec", p.sosCountdownSec)
            .putInt("preferredCallSim", p.preferredCallSim)
            .putBoolean("useBuiltInEmail", p.useBuiltInEmail)
            .putString("smtpHost", p.smtpHost)
            .putInt("smtpPort", p.smtpPort)
            .putString("smtpUser", p.smtpUser)
            .putString("smtpPass", encryptSecret(p.smtpPass))
            .apply();
    }

    private String encryptSecret(String plain) {
        if (plain == null || plain.isEmpty()) return "";
        if (Build.VERSION.SDK_INT < 23) return "";
        return SecretCryptoApi23.encrypt(plain);
    }

    private String decryptSecret(String stored) {
        if (stored == null || stored.isEmpty()) return "";
        if (!stored.startsWith("ENC_GCM:")) return "";
        if (Build.VERSION.SDK_INT < 23) return "";
        return SecretCryptoApi23.decrypt(stored);
    }

    // Watch connection state
    public String getSavedBleAddress() { return prefs.getString("bleAddress", ""); }
    public String getSavedBleName() { return prefs.getString("bleName", ""); }
    public void saveBleDevice(String address, String name) {
        prefs.edit().putString("bleAddress", address).putString("bleName", name).apply();
    }

    public boolean isMonitorServiceEnabled() { return prefs.getBoolean("monitorServiceEnabled", false); }
    public void setMonitorServiceEnabled(boolean enabled) {
        prefs.edit().putBoolean("monitorServiceEnabled", enabled).apply();
    }

    public long getLastAlertTimestamp() { return prefs.getLong("lastAlertTimestamp", 0L); }
    public void setLastAlertTimestamp(long ts) {
        synchronized (PrefsManager.class) {
            prefs.edit().putLong("lastAlertTimestamp", Math.max(ts, getLastAlertTimestamp())).commit();
        }
    }
    /** Reserve a single automatic incident across Activity and foreground service. */
    public boolean tryReserveAutomaticAlert(long now, long cooldownMs) {
        synchronized (PrefsManager.class) {
            long last = getLastAlertTimestamp();
            if (last > 0 && now >= last && now - last < cooldownMs) return false;
            return prefs.edit().putLong("lastAlertTimestamp", now).commit();
        }
    }

    public long getLastSyncTimestamp() { return prefs.getLong("lastSyncTimestamp", 0L); }
    public void setLastSyncTimestamp(long ts) {
        prefs.edit().putLong("lastSyncTimestamp", ts).apply();
    }

    // Daily water intake tracking (resets automatically by date)
    private String todayKey() {
        return "water_" + new SimpleDateFormat("yyyyMMdd", Locale.US).format(new Date());
    }

    public int getTodayWaterMl() {
        return prefs.getInt(todayKey(), 0);
    }

    public void addWaterMl(int deltaMl) {
        int current = Math.max(0, getTodayWaterMl() + deltaMl);
        prefs.edit().putInt(todayKey(), current).apply();
    }
}
