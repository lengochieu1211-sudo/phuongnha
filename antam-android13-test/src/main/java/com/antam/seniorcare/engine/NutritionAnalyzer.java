package com.antam.seniorcare.engine;

import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.MealEntry;
import com.antam.seniorcare.model.UserProfile;

import java.util.ArrayList;
import java.util.List;

/**
 * Analyzes daily diet & hydration in conjunction with the senior's chronic conditions
 * and live smartwatch vitals (heart rate, SpO2, steps).
 */
public class NutritionAnalyzer {

    public static class NutritionReport {
        public int totalCalories;
        public double totalCarbsG;
        public double totalSugarG;
        public int totalSodiumMg;
        public double totalProteinG;
        public double totalFiberG;
        public boolean hadCaffeine;
        public int highGiMeals;
        public int waterMl;

        public int calorieTarget;
        public int sodiumLimitMg;
        public double sugarLimitG;
        public int waterTargetMl;

        public String summaryStatus;
        public List<String> warnings = new ArrayList<>();
        public List<String> positiveNotes = new ArrayList<>();
        public List<String> suggestedMenu = new ArrayList<>();
    }

    public static NutritionReport analyze(List<MealEntry> todayMeals, int waterMl,
                                          HealthReading latestVitals, UserProfile profile) {
        NutritionReport r = new NutritionReport();
        r.waterMl = waterMl;

        // Personalized targets for older adults
        int baseCal = Math.round(profile.weightKg * 26); // ~25-28 kcal/kg for seniors
        if (baseCal < 1300) baseCal = 1300;
        if (baseCal > 2100) baseCal = 2100;
        if (latestVitals != null && latestVitals.steps > profile.stepGoal) {
            baseCal += 150;
        }
        r.calorieTarget = baseCal;
        r.sodiumLimitMg = (profile.hasHypertension || profile.hasHeartDisease) ? 1500 : 2000;
        r.sugarLimitG = profile.hasDiabetes ? 20.0 : 30.0;
        r.waterTargetMl = 1600; // ~6-7 glasses/day

        if (todayMeals != null) {
            for (MealEntry m : todayMeals) {
                r.totalCalories += m.calories;
                r.totalCarbsG += m.carbsG;
                r.totalSugarG += m.sugarG;
                r.totalSodiumMg += m.sodiumMg;
                r.totalProteinG += m.proteinG;
                r.totalFiberG += m.fiberG;
                if (m.hasCaffeine) r.hadCaffeine = true;
                if (m.glycemicIndex >= 70) r.highGiMeals++;
            }
        }

        // 1. Sodium analysis (Hypertension & Heart Disease critical!)
        if (r.totalSodiumMg > r.sodiumLimitMg) {
            r.warnings.add("🔴 Lượng muối (Natri) hôm nay cao (" + r.totalSodiumMg + " mg / giới hạn " + r.sodiumLimitMg + " mg)." +
                    (profile.hasHypertension ? " Rất dễ làm tăng huyết áp! Bữa tiếp theo hãy ăn món luộc/hấp, không chấm nước mắm mặn." :
                            " Nên hạn chế món kho mặn, mì gói, dưa cà muối."));
        } else if (r.totalSodiumMg > r.sodiumLimitMg * 0.75) {
            r.warnings.add("🟠 Muối đã đạt " + Math.round(r.totalSodiumMg * 100.0 / r.sodiumLimitMg) +
                    "% mức cho phép (" + r.totalSodiumMg + " mg). Bữa tối nên nấu thật nhạt.");
        } else if (todayMeals != null && !todayMeals.isEmpty()) {
            r.positiveNotes.add("🟢 Kiểm soát muối tốt (" + r.totalSodiumMg + "/" + r.sodiumLimitMg + " mg).");
        }

        // 2. Sugar & Glycemic Index (Diabetes!)
        if (r.totalSugarG > r.sugarLimitG || (profile.hasDiabetes && r.highGiMeals >= 2)) {
            r.warnings.add("🔴 Đường / tinh bột hấp thu nhanh hơi cao (Đường: " + String.format("%.1f", r.totalSugarG) + "g" +
                    (r.highGiMeals > 0 ? ", " + r.highGiMeals + " món GI cao" : "") + "). " +
                    (profile.hasDiabetes ? "Bác bị tiểu đường nên ưu tiên gạo lứt, rau luộc trước khi ăn cơm và đi bộ nhẹ 15 phút sau ăn." :
                            "Nên giảm chè ngọt, bánh kẹo, cà phê sữa."));
        }

        // 3. Cross-check with LIVE WATCH VITALS!
        if (latestVitals != null) {
            if (r.hadCaffeine && (latestVitals.heartRate > 95 || profile.hasHypertension || profile.hasHeartDisease)) {
                r.warnings.add("🟠 Đồng hồ ghi nhận nhịp tim " + latestVitals.heartRate +
                        " bpm — hôm nay bác có uống trà đặc/cà phê chứa caffeine. Nên đổi sang nước ấm hoặc trà hoa cúc để tim đập êm và dễ ngủ.");
            }
            if (latestVitals.spo2 > 0 && latestVitals.spo2 < 94) {
                r.warnings.add("🟠 SpO2 đang ở mức " + latestVitals.spo2 +
                        "% — nên ăn bữa nhỏ, mềm, dễ tiêu (cháo cá, súp rau củ), tránh ăn quá no gây ép cơ hoành khó thở.");
            }
            if (latestVitals.steps < 2000 && r.totalCalories > r.calorieTarget * 0.9) {
                r.warnings.add("🟡 Hôm nay vận động ít (" + latestVitals.steps + " bước) nhưng năng lượng nạp đã đạt " +
                        r.totalCalories + " kcal. Nên giảm nửa chén cơm bữa tối và đi bộ nhẹ.");
            }
        }

        // 4. Fiber, Protein & Water
        if (todayMeals != null && !todayMeals.isEmpty()) {
            if (r.totalFiberG < 12) {
                r.warnings.add("🟡 Chất xơ còn thiếu (" + String.format("%.1f", r.totalFiberG) +
                        "g / mục tiêu 20g). Nên thêm 1 đĩa rau củ luộc hoặc 1 trái táo/ổi để tốt cho tiêu hóa và tim mạch.");
            } else {
                r.positiveNotes.add("🟢 Lượng chất xơ khá tốt (" + String.format("%.1f", r.totalFiberG) + "g).");
            }
            if (r.totalProteinG >= 45) {
                r.positiveNotes.add("🟢 Đủ đạm duy trì khối cơ cho người cao tuổi (" + String.format("%.1f", r.totalProteinG) + "g).");
            } else {
                r.warnings.add("🟡 Đạm hôm nay mới đạt " + String.format("%.1f", r.totalProteinG) +
                        "g (khuyến nghị 55–65g). Bổ sung cá hấp, trứng luộc, đậu phụ hoặc sữa ít đường.");
            }
        }

        if (waterMl < 1000) {
            r.warnings.add("💧 Mới uống " + waterMl + " ml nước (mục tiêu " + r.waterTargetMl +
                    " ml). Người lớn tuổi ít cảm giác khát nhưng cần uống từng ngụm nước ấm đều đặn tránh cô đặc máu.");
        } else {
            r.positiveNotes.add("💧 Uống nước tốt (" + waterMl + "/" + r.waterTargetMl + " ml).");
        }

        // Build personalized Vietnamese daily menu suggestion
        if (profile.hasDiabetes && profile.hasHypertension) {
            r.suggestedMenu.add("• Sáng: Cháo yến mạch thịt bằm nhạt + 1 ly nước ấm");
            r.suggestedMenu.add("• Trưa: 1 chén cơm gạo lứt + Cá hồi/cá thu hấp gừng + Rau củ luộc (không chấm mặn)");
            r.suggestedMenu.add("• Phụ chiều: 1 ly sữa dành cho người tiểu đường hoặc nửa trái bưởi/táo");
            r.suggestedMenu.add("• Tối: Canh bí đao nấu tôm (nấu nhạt) + Đậu phụ sốt cà chua + nửa chén cơm gạo lứt");
        } else if (profile.hasHypertension || profile.hasHeartDisease) {
            r.suggestedMenu.add("• Sáng: Cháo cá lóc rau đắng (nêm nhạt) hoặc khoai lang luộc + 1 quả trứng luộc");
            r.suggestedMenu.add("• Trưa: Cơm + Cá hấp gừng + Canh rau ngót + Bông cải xanh luộc (giàu Kali hạ huyết áp)");
            r.suggestedMenu.add("• Phụ chiều: 1 quả chuối chín hoặc 1 hộp sữa chua không đường");
            r.suggestedMenu.add("• Tối: Ức gà hấp lá chanh + Rau luộc + 1 chén cơm nhỏ (ăn trước 19h)");
        } else if (profile.hasDiabetes) {
            r.suggestedMenu.add("• Sáng: Cháo yến mạch + 1 quả trứng luộc (GI thấp, no lâu)");
            r.suggestedMenu.add("• Trưa: Ăn rau luộc trước -> Cá hấp/Tôm hấp -> 1 chén cơm gạo lứt");
            r.suggestedMenu.add("• Phụ chiều: 1 trái ổi hoặc 1 ly sữa Glucerna ít đường");
            r.suggestedMenu.add("• Tối: Canh chua cá (không đường) + Đậu phụ + nửa chén cơm, đi bộ 15 phút sau ăn");
        } else {
            r.suggestedMenu.add("• Sáng: Phở gà ít nước béo hoặc Cháo yến mạch thịt bằm + 1 ly nước ấm");
            r.suggestedMenu.add("• Trưa: 1.5 chén cơm + Cá hấp / Ức gà + Canh rau ngót + Trái cây (cam/táo)");
            r.suggestedMenu.add("• Phụ chiều: 1 ly sữa tươi tách béo không đường hoặc sữa chua");
            r.suggestedMenu.add("• Tối: Bữa nhẹ dễ tiêu (Canh bí đao tôm + Đậu phụ + Rau luộc), hạn chế ăn khuya");
        }

        if (todayMeals == null || todayMeals.isEmpty()) {
            r.summaryStatus = "Chưa ghi nhận bữa ăn hôm nay — hãy thêm món vừa ăn để phân tích!";
        } else if (r.warnings.isEmpty()) {
            r.summaryStatus = "Chế độ ăn hôm nay rất cân bằng và phù hợp sức khỏe!";
        } else {
            r.summaryStatus = "Có " + r.warnings.size() + " điểm dinh dưỡng cần lưu ý hôm nay";
        }

        return r;
    }
}
