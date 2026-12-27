import com.antam.seniorcare.alert.AlertDispatcher;
import com.antam.seniorcare.alert.SmtpEmailSender;
import com.antam.seniorcare.engine.HealthAnalyzer;
import com.antam.seniorcare.engine.NutritionAnalyzer;
import com.antam.seniorcare.model.HealthAnalysisResult;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.MealEntry;
import com.antam.seniorcare.model.UserProfile;
import com.antam.seniorcare.watch.BleWatchManager;
import com.antam.seniorcare.watch.HealthConnectReader;

import java.util.Arrays;
import java.util.Collections;

public class CoreLogicTests {
    private static int passed = 0;

    private static void assertTrue(String name, boolean cond) {
        if (!cond) throw new AssertionError("FAILED: " + name);
        passed++;
        System.out.println("  [PASS] " + name);
    }

    public static void main(String[] args) {
        System.out.println("Running An Tam Cao Tuoi unit tests...");

        // 1. HealthAnalyzer tests
        UserProfile p = new UserProfile();
        p.hasHypertension = true;
        p.hasDiabetes = true;

        HealthReading normal = new HealthReading(System.currentTimeMillis(), 74, 98, 5200, 7.2, 122, 78, 16, 1600, "Huawei Watch Fit 4");
        HealthAnalysisResult r1 = HealthAnalyzer.analyze(normal, p);
        assertTrue("Normal vitals -> NORMAL level", r1.overallLevel == HealthAnalysisResult.Level.NORMAL);
        assertTrue("Normal vitals -> high wellness score", r1.wellnessScore >= 90);

        HealthReading criticalSpo2 = new HealthReading(System.currentTimeMillis(), 108, 87, 1200, 6.0, 140, 88, 24, 1100, "Huawei Watch Fit 3");
        HealthAnalysisResult r2 = HealthAnalyzer.analyze(criticalSpo2, p);
        assertTrue("SpO2 87% -> CRITICAL level", r2.overallLevel == HealthAnalysisResult.Level.CRITICAL);
        assertTrue("SpO2 87% -> reason mentions SpO2", r2.shortReason.contains("SpO2"));

        HealthReading criticalHrHigh = new HealthReading(System.currentTimeMillis(), 138, 96, 2000, 6.0, 130, 82, 18, 1200, "BLE");
        HealthAnalysisResult r3 = HealthAnalyzer.analyze(criticalHrHigh, p);
        assertTrue("HR 138 bpm -> CRITICAL level", r3.overallLevel == HealthAnalysisResult.Level.CRITICAL);

        HealthReading criticalHrLow = new HealthReading(System.currentTimeMillis(), 44, 95, 1000, 6.0, 110, 70, 14, 1000, "BLE");
        HealthAnalysisResult r4 = HealthAnalyzer.analyze(criticalHrLow, p);
        assertTrue("HR 44 bpm -> CRITICAL level", r4.overallLevel == HealthAnalysisResult.Level.CRITICAL);

        // 2. NutritionAnalyzer cross-analysis tests
        MealEntry saltyCoffee = new MealEntry();
        saltyCoffee.foodName = "Mì gói + Cà phê sữa";
        saltyCoffee.calories = 560;
        saltyCoffee.sodiumMg = 1695;
        saltyCoffee.sugarG = 26.0;
        saltyCoffee.glycemicIndex = 76;
        saltyCoffee.hasCaffeine = true;

        HealthReading highHrReading = new HealthReading(System.currentTimeMillis(), 104, 92, 1200, 6.0, 140, 88, 18, 1100, "Watch");
        NutritionAnalyzer.NutritionReport nr = NutritionAnalyzer.analyze(Collections.singletonList(saltyCoffee), 500, highHrReading, p);
        assertTrue("Nutrition flags excessive sodium for hypertension", nr.warnings.stream().anyMatch(s -> s.contains("Natri")));
        assertTrue("Nutrition flags sugar/GI for diabetes", nr.warnings.stream().anyMatch(s -> s.contains("Đường")));
        assertTrue("Nutrition does not treat stored HR as live", nr.warnings.stream().noneMatch(s -> s.contains("caffeine")));
        assertTrue("Nutrition does not infer current SpO2 from a stored snapshot", nr.warnings.stream().noneMatch(s -> s.contains("SpO2")));

        // 3. BLE GATT Heart Rate & Pulse Oximeter IEEE-11073 SFLOAT decoding tests
        int hr8 = BleWatchManager.parseHeartRateMeasurement(new byte[]{0x00, 78});
        assertTrue("BLE GATT 8-bit HR decoding == 78", hr8 == 78);
        int hr16 = BleWatchManager.parseHeartRateMeasurement(new byte[]{0x01, (byte) 0x90, 0x00});
        assertTrue("BLE GATT 16-bit HR decoding == 144", hr16 == 144);

        // SFLOAT: mantissa=98 (0x0062), exp=0 -> bytes 0x62, 0x00; PR=72 (0x0048), exp=0 -> 0x48, 0x00
        int[] plx = BleWatchManager.parsePulseOximeter(new byte[]{0x00, 0x62, 0x00, 0x48, 0x00});
        assertTrue("BLE GATT PLX SpO2 == 98%", plx != null && plx[0] == 98);
        assertTrue("BLE GATT PLX Pulse Rate == 72 bpm", plx != null && plx[1] == 72);

        // SFLOAT negative exponent: mantissa=975 (0x3CF), exp=-1 (0xF) -> raw 0xF3CF -> 97.5% -> rounds to 98%
        double sfloatFrac = BleWatchManager.decodeSFloat((byte) 0xCF, (byte) 0xF3);
        assertTrue("IEEE-11073 SFLOAT fractional 97.5", Math.abs(sfloatFrac - 97.5) < 0.001);

        // 4. Watch brand detection & Health Connect origin friendly names
        assertTrue("Detect Huawei Watch Fit 4", BleWatchManager.identifyWatchBrand("HUAWEI WATCH FIT 4-8F2").contains("Watch Fit 4"));
        assertTrue("Detect Huawei Health package", HealthConnectReader.friendlySourceName("com.huawei.health").contains("Huawei Health"));

        // 5. SMTP MIME & Alert text formatting
        String mime = SmtpEmailSender.buildMimeMessage("sender@example.com", Arrays.asList("recipient@example.com"), "Cảnh báo khẩn", "SpO2 tụt 87%");
        assertTrue("SMTP MIME contains UTF-8 Base64 subject", mime.contains("Subject: =?UTF-8?B?"));
        assertTrue("SMTP MIME contains Content-Transfer-Encoding: base64", mime.contains("Content-Transfer-Encoding: base64"));
        assertTrue("SMTP MIME contains RFC 2822 Date & Message-ID headers", mime.contains("Date: ") && mime.contains("Message-ID: <antam-"));

        String alertTxt = AlertDispatcher.buildAlertText(p, "NGUY HIỂM", "SpO2 tụt 87%", criticalSpo2, "10:00", "https://maps.google.com/?q=0,0", false);
        assertTrue("Alert text includes GPS link & vitals", alertTxt.contains("maps.google.com") && alertTxt.contains("SpO2=87%"));

        String asciiSms = AlertDispatcher.stripVietnameseAccents("CẢNH BÁO ĐỘT NGỘT: Nhịp tim ≥ 135 bpm, Đường huyết");
        assertTrue("SMS Vietnamese accent stripping produces pure ASCII GSM-7",
                asciiSms.equals("CANH BAO DOT NGOT: Nhip tim >= 135 bpm, Duong huyet"));
        assertTrue("Phone sanitizer strips spaces and dashes",
                AlertDispatcher.sanitizePhone("+1 202-555 0100").equals("+12025550100"));

        String sampleVi = "Cảnh báo khẩn cấp An Tâm Cao Tuổi: Nhịp tim 138 bpm, SpO2 87%!";
        String customB64 = SmtpEmailSender.base64Encode(sampleVi.getBytes(java.nio.charset.StandardCharsets.UTF_8), false);
        String jdkB64 = java.util.Base64.getEncoder().encodeToString(sampleVi.getBytes(java.nio.charset.StandardCharsets.UTF_8));
        assertTrue("Pure-Java Base64 matches RFC 4648 JDK Base64 identically", customB64.equals(jdkB64));

        // 6. Vietnam Chip CCCD QR parser tests
        com.antam.seniorcare.data.CccdParser.CccdInfo c1 = com.antam.seniorcare.data.CccdParser.parse(
                "000000000000|000000000|NGƯỜI DÙNG TEST A|15051958|Nam|ĐỊA CHỈ GIẢ A|10052021");
        assertTrue("CCCD parses name, gender, address, DOB",
                c1 != null && c1.fullName.equals("NGƯỜI DÙNG TEST A") && c1.gender.equals("Nam")
                        && c1.dobFormatted.equals("15/05/1958") && c1.age >= 65 && c1.address.contains("ĐỊA CHỈ GIẢ A"));

        com.antam.seniorcare.data.CccdParser.CccdInfo c2 = com.antam.seniorcare.data.CccdParser.parse(
                "999999999999||NGƯỜI DÙNG TEST B|20101955|Nữ|ĐỊA CHỈ GIẢ B|01022022");
        assertTrue("CCCD handles empty old CMND (||) and female gender",
                c2 != null && c2.fullName.equals("NGƯỜI DÙNG TEST B") && c2.gender.equals("Nữ"));

        assertTrue("CCCD rejects non-CCCD QR string",
                com.antam.seniorcare.data.CccdParser.parse("https://example.com") == null);

        System.out.println("\nALL " + passed + " UNIT TESTS PASSED!");
    }
}
