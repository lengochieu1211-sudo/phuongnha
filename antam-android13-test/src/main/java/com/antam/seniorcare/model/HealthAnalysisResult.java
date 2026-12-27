package com.antam.seniorcare.model;

import java.util.ArrayList;
import java.util.List;

public class HealthAnalysisResult {
    public enum Level {
        NORMAL,      // An toàn / Ổn định
        WARNING,     // Cần theo dõi / Nhắc nhở
        CRITICAL     // Nguy hiểm - kích hoạt cảnh báo người thân
    }

    public Level overallLevel = Level.NORMAL;
    public String headline = "Chưa đủ dữ liệu";
    public String shortReason = "";
    public String speechSummary = "";
    public List<String> findings = new ArrayList<>();
    public List<String> recommendations = new ArrayList<>();
    public int wellnessScore = -1; // -1 = unavailable; illustrative score only
    public boolean hasAcuteMeasurements;
}
