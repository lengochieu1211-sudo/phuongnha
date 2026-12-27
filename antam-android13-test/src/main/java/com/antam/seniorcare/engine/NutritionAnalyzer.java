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
        waterMl = Math.max(0, waterMl);
        r.waterMl = waterMl;
        if (profile == null) profile = new UserProfile();

        // Personalized targets for older adults
        int baseCal = Math.round(profile.weightKg * 26); // ~25-28 kcal/kg for seniors
        if (baseCal < 1300) baseCal = 1300;
        if (baseCal > 2100) baseCal = 2100;
        r.calorieTarget = baseCal;
        r.sodiumLimitMg = (profile.hasHypertension || profile.hasHeartDisease) ? 1500 : 2000;
        r.sugarLimitG = profile.hasDiabetes ? 20.0 : 30.0;
        r.waterTargetMl = 1600; // ~6-7 glasses/day

        if (todayMeals != null) {
            for (MealEntry m : todayMeals) {
                if (m == null || m.calories < 0 || m.sodiumMg < 0
                        || !Double.isFinite(m.sugarG) || m.sugarG < 0
                        || !Double.isFinite(m.proteinG) || m.proteinG < 0
                        || !Double.isFinite(m.fiberG) || m.fiberG < 0
                        || !Double.isFinite(m.carbsG) || m.carbsG < 0) {
                    if (!r.warnings.contains("Có món chưa đủ dữ liệu hợp lệ; tổng chỉ tính phần đọc được."))
                        r.warnings.add("Có món chưa đủ dữ liệu hợp lệ; tổng chỉ tính phần đọc được.");
                    continue;
                }
                r.totalCalories = (int)Math.min(Integer.MAX_VALUE, (long)r.totalCalories + m.calories);
                r.totalCarbsG += m.carbsG;
                r.totalSugarG += m.sugarG;
                r.totalSodiumMg = (int)Math.min(Integer.MAX_VALUE, (long)r.totalSodiumMg + m.sodiumMg);
                r.totalProteinG += m.proteinG;
                r.totalFiberG += m.fiberG;
                if (m.hasCaffeine) r.hadCaffeine = true;
                if (m.glycemicIndex >= 70) r.highGiMeals++;
            }
        }

        // 1. Sodium analysis (Hypertension & Heart Disease critical!)
        if (r.totalSodiumMg > r.sodiumLimitMg) {
            r.warnings.add("🔴 Lượng muối (Natri) hôm nay cao (" + r.totalSodiumMg + " mg / giới hạn " + r.sodiumLimitMg + " mg)." +
                    (profile.hasHypertension ? " Có thể ảnh hưởng huyết áp. Bữa tiếp theo hãy ăn món luộc/hấp, không chấm nước mắm mặn." :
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

        // Stored daily snapshot has no persisted per-metric acquisition time. Do not
        // interpret historic/missing measurements as current or make diet changes from them.
        if (latestVitals != null) {
            r.positiveNotes.add("Chỉ số đồng hồ lưu trước đó không được dùng để suy ra tình trạng hiện tại.");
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
                    " ml). Người lớn tuổi ít cảm giác khát nhưng cần uống từng ngụm nước ấm đều đặn theo hướng dẫn của bác sĩ nếu có hạn chế dịch.");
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
            r.summaryStatus = "Các món đã ghi chưa xuất hiện lưu ý theo tiêu chí tham khảo.";
        } else {
            r.summaryStatus = "Có " + r.warnings.size() + " điểm dinh dưỡng cần lưu ý hôm nay";
        }

        return r;
    }
}
