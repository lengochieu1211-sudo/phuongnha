package com.antam.seniorcare.model;

public class UserProfile {
    public String fullName = "";
    public int age = 0;
    public String gender = "Nam";
    public String cccdNumber = "";
    public String address = "";
    public int heightCm = 0;
    public float weightKg = 0f;

    // Chronic conditions for personalized clinical & nutrition advice
    public boolean hasHypertension = false;     // Cao huyết áp
    public boolean hasDiabetes = false;        // Tiểu đường
    public boolean hasHeartDisease = false;    // Bệnh tim mạch
    public boolean hasCopdAsthma = false;      // Hen suyễn / COPD
    public boolean hasVestibular = false;      // Rối loạn tiền đình / hay chóng mặt

    // Configurable alert thresholds
    public int hrMinAlert = 50;                // bpm
    public int hrMaxAlert = 115;               // bpm
    public int hrCriticalHigh = 130;           // bpm
    public int spo2Warn = 93;                  // %
    public int spo2Critical = 90;              // %
    public int stepGoal = 5000;                // steps/day
    public int bpSysAlert = 160;               // mmHg

    // Alert channels
    public boolean autoSms = false;
    public boolean autoCall = false;
    public boolean autoEmail = false;
    public boolean voiceAlert = true;
    public int sosCountdownSec = 15;
    public int preferredCallSim = 0;           // 1/2 = SIM slot, 0 = system default
    public boolean useBuiltInEmail = true;     // true = use phone's built-in Mail/Gmail app (no password needed)

    // Optional advanced SMTP configuration for silent background email
    public String smtpHost = "smtp.gmail.com";
    public int smtpPort = 465;
    public String smtpUser = "";
    public String smtpPass = "";

    public double getBmi() {
        if (heightCm <= 0 || weightKg <= 0) return 0;
        double m = heightCm / 100.0;
        return weightKg / (m * m);
    }

    public String getConditionsSummary() {
        StringBuilder sb = new StringBuilder();
        if (hasHypertension) sb.append("Cao huyết áp, ");
        if (hasDiabetes) sb.append("Tiểu đường, ");
        if (hasHeartDisease) sb.append("Tim mạch, ");
        if (hasCopdAsthma) sb.append("Hô hấp/COPD, ");
        if (hasVestibular) sb.append("Tiền đình, ");
        if (sb.length() == 0) return "Không có bệnh nền khai báo";
        return sb.substring(0, sb.length() - 2);
    }
}
