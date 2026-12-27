package com.antam.seniorcare.data;

import java.util.Calendar;

/**
 * Parses the official Vietnam Chip Citizen ID (CCCD gắn chip) QR code format:
 *   CCCD_12_digits|Old_CMND|Full_Name|DDMMYYYY|Gender|Permanent_Address|Issue_Date
 * Example:
 *   000000000000|000000000|NGƯỜI DÙNG TEST A|15051958|Nam|ĐỊA CHỈ GIẢ A|10052021
 */
public class CccdParser {

    public static class CccdInfo {
        public String cccdNumber = "";
        public String fullName = "";
        public String dobFormatted = ""; // DD/MM/YYYY
        public int age = 0;
        public String gender = "Nam";
        public String address = "";
    }

    public static boolean looksLikeCccdQr(String raw) {
        if (raw == null) return false;
        String s = raw.trim();
        String[] parts = s.split("\\|", -1);
        return parts.length >= 6 && parts[0].trim().matches("\\d{9,12}") && parts[3].trim().matches("\\d{8}");
    }

    public static CccdInfo parse(String raw) {
        if (!looksLikeCccdQr(raw)) return null;
        String[] parts = raw.trim().split("\\|", -1);
        CccdInfo info = new CccdInfo();
        info.cccdNumber = parts[0].trim();
        info.fullName = parts[2].trim();

        String dob = parts[3].trim(); // DDMMYYYY
        int day = safeInt(dob.substring(0, 2));
        int month = safeInt(dob.substring(2, 4));
        int year = safeInt(dob.substring(4, 8));
        if (day < 1 || day > 31 || month < 1 || month > 12 || year < 1900 || year > Calendar.getInstance().get(Calendar.YEAR)) {
            return null;
        }
        Calendar dobCal = Calendar.getInstance();
        dobCal.clear();
        dobCal.setLenient(false);
        dobCal.set(year, month - 1, day);
        try {
            if (dobCal.getTimeInMillis() > System.currentTimeMillis()) return null;
        } catch (IllegalArgumentException e) { return null; }
        if (info.fullName.isEmpty() || parts[5].trim().isEmpty()) return null;
        info.dobFormatted = String.format("%02d/%02d/%04d", day, month, year);
        info.age = computeAge(day, month, year);

        String g = parts[4].trim();
        info.gender = g.toLowerCase().contains("nữ") || g.toLowerCase().contains("nu") ? "Nữ" : "Nam";
        info.address = parts[5].trim();
        return info;
    }

    private static int computeAge(int day, int month, int year) {
        Calendar now = Calendar.getInstance();
        int curYear = now.get(Calendar.YEAR);
        int curMonth = now.get(Calendar.MONTH) + 1;
        int curDay = now.get(Calendar.DAY_OF_MONTH);
        int age = curYear - year;
        if (curMonth < month || (curMonth == month && curDay < day)) {
            age--;
        }
        return Math.max(0, Math.min(125, age));
    }

    private static int safeInt(String s) {
        try { return Integer.parseInt(s); } catch (Exception e) { return 0; }
    }
}
