package com.antam.seniorcare.engine;

import com.antam.seniorcare.model.HealthAnalysisResult;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.UserProfile;

import java.util.Calendar;

/**
 * Clinical rule engine tailored for older adults (người cao tuổi).
 * Evaluates Heart Rate, SpO2, Blood Pressure, Steps, Sleep, and Respiratory Rate
 * against the user's personalized thresholds and chronic conditions.
 */
public class HealthAnalyzer {

    public static HealthAnalysisResult analyze(HealthReading r, UserProfile profile) {
        HealthAnalysisResult res = new HealthAnalysisResult();
        if (r == null || (r.source != null && r.source.startsWith("Dữ liệu mẫu"))) {
            res.headline = "Chưa có dữ liệu từ đồng hồ";
            res.speechSummary = "Hiện chưa có dữ liệu đo sức khỏe. Bác hãy đồng bộ đồng hồ hoặc đo lại nhé.";
            res.findings.add("Chưa ghi nhận chỉ số sức khỏe mới.");
            res.recommendations.add("Hãy đeo Huawei Watch Fit 3/4 hoặc đồng hồ BLE vừa vặn cổ tay và bấm Đồng bộ.");
            res.wellnessScore = -1;
            return res;
        }

        boolean hc = r.source != null && r.source.startsWith("Health Connect");
        boolean hrValid = r.heartRate > 0 && r.heartRate <= 300 && (!hc || isRecent(r.heartRateMeasuredAt));
        boolean spoValid = r.spo2 > 0 && r.spo2 <= 100 && (!hc || isRecent(r.spo2MeasuredAt));
        boolean bpValid = r.systolicBp > 0 && r.diastolicBp > 0 && r.systolicBp >= r.diastolicBp && (!hc || isRecent(r.bloodPressureMeasuredAt));
        boolean current = r.timestamp > 0 && r.timestamp <= System.currentTimeMillis() + 60_000L
                && System.currentTimeMillis() - r.timestamp <= 15 * 60_000L;
        res.hasAcuteMeasurements = current && (hrValid || spoValid || bpValid);
        if (!current || !res.hasAcuteMeasurements) {
            res.headline = current ? "Chưa có chỉ số sức khỏe mới" : "Chỉ số đã cũ — cần đo lại";
            res.shortReason = res.headline;
            res.findings.add("Không đủ dữ liệu mới để đánh giá sức khỏe.");
            res.speechSummary = res.headline + ". Không dùng ứng dụng để loại trừ tình trạng khẩn cấp.";
            return res;
        }
        int score = 100;
        StringBuilder criticalReasons = new StringBuilder();
        StringBuilder warnReasons = new StringBuilder();

        // 1. SpO2 evaluation (highest acute priority)
        if (spoValid) {
            int criticalFloor = profile.spo2Critical;
            int warnFloor = profile.spo2Warn;

            if (r.spo2 < criticalFloor) {
                res.overallLevel = HealthAnalysisResult.Level.CRITICAL;
                score -= 45;
                String msg = "SpO2 thấp hơn ngưỡng cảnh báo (" + r.spo2 + "% < " + criticalFloor + "%)";
                res.findings.add("🔴 " + msg + " — cần kiểm tra lại bằng thiết bị phù hợp.");
                criticalReasons.append(msg).append("; ");
                res.recommendations.add("Liên hệ người thân hoặc nhân viên y tế; nếu khó thở nhiều, đau ngực, ngất, gọi cấp cứu 115 ngay.");
            } else if (r.spo2 < warnFloor) {
                escalate(res, HealthAnalysisResult.Level.WARNING);
                score -= 22;
                String msg = "SpO2 hơi thấp (" + r.spo2 + "%)";
                res.findings.add("🟠 " + msg + " — cần theo dõi sát.");
                warnReasons.append(msg).append("; ");
                res.recommendations.add("Đo lại bằng thiết bị phù hợp và liên hệ nhân viên y tế nếu chỉ số thấp hoặc có triệu chứng.");
            } else {
                res.findings.add("🟢 SpO2 tốt (" + r.spo2 + "%) — trong ngưỡng đã cấu hình.");
            }
        }

        // 2. Heart Rate evaluation
        if (hrValid) {
            if (r.heartRate < profile.hrMinAlert) {
                res.overallLevel = HealthAnalysisResult.Level.CRITICAL;
                score -= 35;
                String msg = "Nhịp tim quá chậm (" + r.heartRate + " bpm < " + profile.hrMinAlert + ")";
                res.findings.add("🔴 " + msg + " — cần kiểm tra lại.");
                criticalReasons.append(msg).append("; ");
                res.recommendations.add("Ngồi hoặc nằm nghỉ ngay, không đứng dậy đột ngột, liên hệ người thân kiểm tra.");
            } else if (r.heartRate >= profile.hrCriticalHigh) {
                res.overallLevel = HealthAnalysisResult.Level.CRITICAL;
                score -= 40;
                String msg = "Nhịp tim tăng rất cao (" + r.heartRate + " bpm ≥ " + profile.hrCriticalHigh + ")";
                res.findings.add("🔴 " + msg + " — tim đập nhanh bất thường.");
                criticalReasons.append(msg).append("; ");
                res.recommendations.add("Ngừng vận động và liên hệ người thân hoặc nhân viên y tế; nếu có triệu chứng nghiêm trọng, gọi 115.");
            } else if (r.heartRate > profile.hrMaxAlert || (profile.hasHeartDisease && r.heartRate > 100)) {
                escalate(res, HealthAnalysisResult.Level.WARNING);
                score -= 18;
                String msg = "Nhịp tim cao hơn mức nghỉ (" + r.heartRate + " bpm)";
                res.findings.add("🟠 " + msg + ".");
                warnReasons.append(msg).append("; ");
                res.recommendations.add("Nghỉ ngơi 10 phút, tránh cà phê/trà đặc, đo lại nhịp tim khi bình tĩnh.");
            } else {
                res.findings.add("🟢 Nhịp tim ổn định (" + r.heartRate + " bpm).");
            }
        }

        // 3. Blood Pressure (if recorded)
        if (bpValid) {
            if (r.systolicBp >= 180 || r.diastolicBp >= 115) {
                res.overallLevel = HealthAnalysisResult.Level.CRITICAL;
                score -= 40;
                String msg = "Huyết áp tăng kịch phát (" + r.systolicBp + "/" + r.diastolicBp + " mmHg)";
                res.findings.add("🔴 " + msg + ".");
                criticalReasons.append(msg).append("; ");
                res.recommendations.add("Kiểm tra lại bằng máy đo huyết áp phù hợp, liên hệ nhân viên y tế; nếu đau ngực, khó thở hoặc dấu hiệu đột quỵ, gọi 115 ngay. Không tự đổi liều thuốc.");
            } else if (r.systolicBp >= profile.bpSysAlert || r.diastolicBp >= 95) {
                escalate(res, HealthAnalysisResult.Level.WARNING);
                score -= 18;
                String msg = "Huyết áp cao (" + r.systolicBp + "/" + r.diastolicBp + " mmHg)";
                res.findings.add("🟠 " + msg + ".");
                warnReasons.append(msg).append("; ");
                res.recommendations.add("Giảm ăn mặn hôm nay, nghỉ ngơi và đo lại huyết áp sau 15 phút.");
            } else if (r.systolicBp < 90 || r.diastolicBp < 55) {
                escalate(res, HealthAnalysisResult.Level.WARNING);
                score -= 15;
                String msg = "Huyết áp hơi thấp (" + r.systolicBp + "/" + r.diastolicBp + " mmHg)";
                res.findings.add("🟠 " + msg + ".");
                warnReasons.append(msg).append("; ");
                res.recommendations.add("Nếu chóng mặt, ngồi hoặc nằm tránh ngã; liên hệ nhân viên y tế nếu có triệu chứng.");
            } else {
                res.findings.add("🟢 Huyết áp ổn định (" + r.systolicBp + "/" + r.diastolicBp + " mmHg).");
            }
        }

        // 4. Respiratory Rate
        if (r.respiratoryRate > 0) {
            if (r.respiratoryRate >= 26 || r.respiratoryRate <= 9) {
                escalate(res, HealthAnalysisResult.Level.WARNING);
                score -= 15;
                res.findings.add("🟠 Nhịp thở bất thường (" + r.respiratoryRate + " lần/phút).");
                res.recommendations.add("Đo lại và liên hệ nhân viên y tế nếu có triệu chứng.");
            }
        }

        // 5. Daily Steps & Activity
        int hourOfDay = Calendar.getInstance().get(Calendar.HOUR_OF_DAY);
        if (profile.stepGoal > 0) {
            double pct = (r.steps * 100.0) / profile.stepGoal;
            if (r.steps >= profile.stepGoal) {
                res.findings.add("🟢 Đã đạt mục tiêu vận động hôm nay (" + r.steps + "/" + profile.stepGoal + " bước) — rất tuyệt vời!");
            } else if (hourOfDay >= 15 && pct < 40) {
                score -= 10;
                res.findings.add("🟡 Vận động hôm nay còn ít (" + r.steps + "/" + profile.stepGoal + " bước).");
                res.recommendations.add("Chỉ vận động khi cảm thấy khỏe và phù hợp hướng dẫn của nhân viên y tế.");
            } else {
                res.findings.add("🔵 Bước chân hôm nay: " + r.steps + "/" + profile.stepGoal + " bước (" + Math.round(pct) + "%).");
            }
        }

        // 6. Sleep evaluation
        if (r.sleepHours > 0) {
            if (r.sleepHours < 5.5) {
                score -= 10;
                res.findings.add("🟡 Giấc ngủ đêm qua hơi ngắn (" + r.sleepHours + " giờ).");
                res.recommendations.add("Nên chợp mắt trưa 20–30 phút, buổi tối ngâm chân nước ấm và hạn chế trà/cà phê sau 15h.");
            } else if (r.sleepHours >= 6.5 && r.sleepHours <= 9.0) {
                res.findings.add("🟢 Giấc ngủ tốt (" + r.sleepHours + " giờ).");
            }
        }

        // Chronic condition proactive tip
        if (res.recommendations.isEmpty()) {
            if (profile.hasHypertension) {
                res.recommendations.add("Duy trì ăn nhạt (< 5g muối/ngày), uống thuốc huyết áp đúng giờ và đi bộ đều.");
            } else if (profile.hasDiabetes) {
                res.recommendations.add("Chia nhỏ bữa ăn, ưu tiên rau xanh trước khi ăn tinh bột và đi bộ nhẹ sau ăn 15 phút.");
            } else {
                res.recommendations.add("Tiếp tục theo dõi; điều chỉnh chế độ ăn, nước và vận động theo hướng dẫn của nhân viên y tế.");
            }
        }

        res.wellnessScore = hrValid && spoValid && bpValid ? Math.max(10, Math.min(100, score)) : -1;

        if (res.overallLevel == HealthAnalysisResult.Level.CRITICAL) {
            res.headline = "CẢNH BÁO NGUY HIỂM! Cần kiểm tra ngay";
            res.shortReason = cleanTrailing(criticalReasons.toString());
            res.speechSummary = "Cảnh báo khẩn cấp! " + res.shortReason +
                    ". Hãy liên hệ người thân hoặc y tế. Ứng dụng không thay thế cấp cứu.";
        } else if (res.overallLevel == HealthAnalysisResult.Level.WARNING) {
            res.headline = "Cần theo dõi thêm một số chỉ số";
            res.shortReason = cleanTrailing(warnReasons.toString());
            res.speechSummary = "Lưu ý sức khỏe: " + res.shortReason + ". " +
                    (res.recommendations.isEmpty() ? "" : res.recommendations.get(0));
        } else {
            res.headline = "Chỉ số đã đo trong ngưỡng cài đặt";
            res.shortReason = "Không vượt ngưỡng cài đặt; không xác nhận tình trạng sức khỏe.";
            res.speechSummary = "Xin chào " + profile.fullName + ". Hiện tại nhịp tim là " +
                    (r.heartRate > 0 ? r.heartRate + " nhịp mỗi phút" : "chưa đo") +
                    ", SpO2 là " + (r.spo2 > 0 ? r.spo2 + " phần trăm" : "chưa đo") +
                    ", bước chân hôm nay là " + r.steps + " bước. Đây chỉ là thông tin tham khảo, không phải kết luận y khoa.";
        }

        return res;
    }

    private static boolean isRecent(long ts) {
        long now = System.currentTimeMillis();
        return ts > 0 && ts <= now && now-ts <= 15 * 60_000L;
    }

    private static void escalate(HealthAnalysisResult res, HealthAnalysisResult.Level level) {
        if (level.ordinal() > res.overallLevel.ordinal()) {
            res.overallLevel = level;
        }
    }

    private static String cleanTrailing(String s) {
        s = s.trim();
        if (s.endsWith(";")) s = s.substring(0, s.length() - 1).trim();
        return s;
    }
}
