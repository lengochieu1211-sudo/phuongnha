namespace SysPulseMonitor.Services;

public sealed record LunarDate(
    int Day,
    int Month,
    int Year,
    bool IsLeapMonth,
    string YearCanChi,
    string MonthCanChi,
    string DayCanChi,
    string SolarTermVi,
    string SolarTermEn,
    string AuspiciousHoursVi,
    string AuspiciousHoursEn,
    string HolidayVi,
    string HolidayEn)
{
    public bool IsMung1 => Day == 1;
    public bool IsRam => Day == 15;
    public bool IsMung1OrRam => Day == 1 || Day == 15;

    public string ShortLabel(bool vi)
    {
        string leap = IsLeapMonth ? (vi ? "N" : "L") : "";
        return vi ? $"ÂL {Day}/{Month}{leap}" : $"Lun {Day}/{Month}{leap}";
    }

    public string FullLabel(bool vi)
    {
        string leap = IsLeapMonth ? (vi ? " (Nhuận)" : " (Leap)") : "";
        return vi
            ? $"Ngày {Day} tháng {Month}{leap} năm {YearCanChi} ({Year})"
            : $"Lunar {Day}/{Month}{leap}, {Year} ({YearCanChi})";
    }
}

/// <summary>
/// Exact Vietnamese Astronomical Lunar Calendar (UTC+7 / Hanoi timezone),
/// with Can Chi, 24 Solar Terms (Tiết khí), Auspicious Hours (Giờ Hoàng Đạo),
/// leap months, and Vietnamese holiday detection.
/// </summary>
public static class VietnameseLunarCalendar
{
    private const double Pi = Math.PI;
    private const double VietnamTimeZone = 7.0;

    private static readonly string[] Can = { "Giáp", "Ất", "Bính", "Đinh", "Mậu", "Kỷ", "Canh", "Tân", "Nhâm", "Quý" };
    private static readonly string[] Chi = { "Tý", "Sửu", "Dần", "Mão", "Thìn", "Tỵ", "Ngọ", "Mùi", "Thân", "Dậu", "Tuất", "Hợi" };

    // 24 Solar Terms starting at Vernal Equinox (0° = Xuân Phân, every 15° of ecliptic longitude)
    private static readonly (string Vi, string En)[] SolarTerms =
    {
        ("Xuân phân", "Vernal Equinox"),
        ("Thanh minh", "Pure Brightness"),
        ("Cốc vũ", "Grain Rain"),
        ("Lập hạ", "Start of Summer"),
        ("Tiểu mãn", "Grain Buds"),
        ("Mang chủng", "Grain in Ear"),
        ("Hạ chí", "Summer Solstice"),
        ("Tiểu thử", "Minor Heat"),
        ("Đại thử", "Major Heat"),
        ("Lập thu", "Start of Autumn"),
        ("Xử thử", "End of Heat"),
        ("Bạch lộ", "White Dew"),
        ("Thu phân", "Autumnal Equinox"),
        ("Hàn lộ", "Cold Dew"),
        ("Sương giáng", "Frost's Descent"),
        ("Lập đông", "Start of Winter"),
        ("Tiểu tuyết", "Minor Snow"),
        ("Đại tuyết", "Major Snow"),
        ("Đông chí", "Winter Solstice"),
        ("Tiểu hàn", "Minor Cold"),
        ("Đại hàn", "Major Cold"),
        ("Lập xuân", "Start of Spring"),
        ("Vũ thủy", "Rain Water"),
        ("Kinh trập", "Awakening of Insects")
    };

    // Canonical Vietnamese Giờ Hoàng Đạo lookup indexed by Day Chi % 6:
    // 0: Tý/Ngọ, 1: Sửu/Mùi, 2: Dần/Thân, 3: Mão/Dậu, 4: Thìn/Tuất, 5: Tỵ/Hợi
    private static readonly int[][] HoangDaoIndices =
    {
        new[] { 0, 1, 3, 6, 8, 9 },    // Tý, Ngọ
        new[] { 2, 3, 5, 8, 10, 11 },  // Sửu, Mùi
        new[] { 0, 1, 4, 5, 7, 10 },   // Dần, Thân
        new[] { 0, 2, 3, 6, 7, 9 },    // Mão, Dậu
        new[] { 2, 4, 5, 8, 9, 11 },   // Thìn, Tuất
        new[] { 1, 4, 6, 7, 10, 11 }   // Tỵ, Hợi
    };

    private static readonly string[] ChiHourRanges =
    {
        "23-1", "1-3", "3-5", "5-7", "7-9", "9-11",
        "11-13", "13-15", "15-17", "17-19", "19-21", "21-23"
    };

    public static LunarDate FromSolar(DateTime solarDate) =>
        FromSolar(solarDate.Day, solarDate.Month, solarDate.Year);

    public static LunarDate FromSolar(int dd, int mm, int yy)
    {
        int dayNumber = JdFromDate(dd, mm, yy);
        int k = (int)Math.Floor((dayNumber - 2415021.076998695) / 29.530588853);
        int monthStart = GetNewMoonDay(k + 1, VietnamTimeZone);
        if (monthStart > dayNumber)
            monthStart = GetNewMoonDay(k, VietnamTimeZone);

        int a11 = GetLunarMonth11(yy, VietnamTimeZone);
        int b11 = a11;
        int lunarYear;
        if (a11 >= monthStart)
        {
            lunarYear = yy;
            a11 = GetLunarMonth11(yy - 1, VietnamTimeZone);
        }
        else
        {
            lunarYear = yy + 1;
            b11 = GetLunarMonth11(yy + 1, VietnamTimeZone);
        }

        int lunarDay = dayNumber - monthStart + 1;
        int diff = (int)Math.Floor((monthStart - a11) / 29.0);
        bool lunarLeap = false;
        int lunarMonth = diff + 11;

        if (b11 - a11 > 365)
        {
            int leapMonthDiff = GetLeapMonthOffset(a11, VietnamTimeZone);
            if (diff >= leapMonthDiff)
            {
                lunarMonth = diff + 10;
                if (diff == leapMonthDiff)
                    lunarLeap = true;
            }
        }

        if (lunarMonth > 12) lunarMonth -= 12;
        if (lunarMonth >= 11 && diff < 4) lunarYear -= 1;

        int dayChiIdx = (dayNumber + 1) % 12;
        string yearCanChi = $"{Can[(lunarYear + 6) % 10]} {Chi[(lunarYear + 8) % 12]}";
        string monthCanChi = $"{Can[(lunarYear * 12 + lunarMonth + 3) % 10]} {Chi[(lunarMonth + 1) % 12]}";
        string dayCanChi = $"{Can[(dayNumber + 9) % 10]} {Chi[dayChiIdx]}";

        // 24 Solar Terms from Sun ecliptic longitude at noon local time (UTC+7)
        double sunLongDeg = SunLongitude(dayNumber - VietnamTimeZone / 24.0) * 180.0 / Pi;
        int termIdx = ((int)Math.Floor(sunLongDeg / 15.0)) % 24;
        if (termIdx < 0) termIdx += 24;
        var (termVi, termEn) = SolarTerms[termIdx];

        // Giờ Hoàng Đạo
        var hd = HoangDaoIndices[dayChiIdx % 6];
        string hdVi = string.Join(", ", hd.Select(i => $"{Chi[i]} ({ChiHourRanges[i]}h)"));
        string hdEn = string.Join(", ", hd.Select(i => $"{Chi[i]} ({ChiHourRanges[i]}h)"));

        var (holVi, holEn) = GetHoliday(dd, mm, lunarDay, lunarMonth, lunarLeap);

        return new LunarDate(
            lunarDay,
            lunarMonth,
            lunarYear,
            lunarLeap,
            yearCanChi,
            monthCanChi,
            dayCanChi,
            termVi,
            termEn,
            hdVi,
            hdEn,
            holVi,
            holEn);
    }

    /// <summary>
    /// Scans the next N days to find upcoming Vietnamese holidays & Mùng 1/Rằm for countdown display.
    /// </summary>
    public static List<(DateTime SolarDate, LunarDate Lunar, int DaysRemaining, string Name)> GetUpcomingEvents(DateTime fromDate, int horizonDays, bool vi)
    {
        var list = new List<(DateTime, LunarDate, int, string)>();
        var baseDate = fromDate.Date;
        for (int i = 0; i <= horizonDays; i++)
        {
            var d = baseDate.AddDays(i);
            var l = FromSolar(d);
            string hol = vi ? l.HolidayVi : l.HolidayEn;
            if (!string.IsNullOrEmpty(hol))
                list.Add((d, l, i, hol));
        }
        return list;
    }

    private static (string Vi, string En) GetHoliday(int sDay, int sMonth, int lDay, int lMonth, bool lLeap)
    {
        if (!lLeap)
        {
            if (lMonth == 1 && lDay == 1) return ("Tết Nguyên Đán (Mùng 1)", "Lunar New Year (Tet Day 1)");
            if (lMonth == 1 && lDay == 2) return ("Mùng 2 Tết Nguyên Đán", "Tet Holiday (Day 2)");
            if (lMonth == 1 && lDay == 3) return ("Mùng 3 Tết Nguyên Đán", "Tet Holiday (Day 3)");
            if (lMonth == 1 && lDay == 15) return ("Tết Nguyên Tiêu (Rằm Tháng Giêng)", "Lantern Festival (Full Moon)");
            if (lMonth == 3 && lDay == 3) return ("Tết Hàn Thực", "Cold Food Festival");
            if (lMonth == 3 && lDay == 10) return ("Giỗ Tổ Hùng Vương", "Hung Kings' Commemoration Day");
            if (lMonth == 4 && lDay == 15) return ("Lễ Phật Đản", "Vesak / Buddha's Birthday");
            if (lMonth == 5 && lDay == 5) return ("Tết Đoan Ngọ", "Dragon Boat Festival");
            if (lMonth == 7 && lDay == 15) return ("Lễ Vu Lan (Rằm Tháng 7)", "Vu Lan Festival");
            if (lMonth == 8 && lDay == 15) return ("Tết Trung Thu", "Mid-Autumn Festival");
            if (lMonth == 10 && lDay == 10) return ("Tết Cơm Mới", "New Rice Festival");
            if (lMonth == 12 && lDay == 23) return ("Ông Công Ông Táo", "Kitchen Gods' Day");
        }

        if (sMonth == 1 && sDay == 1) return ("Tết Dương Lịch", "New Year's Day");
        if (sMonth == 4 && sDay == 30) return ("Ngày Giải phóng miền Nam 30/4", "Reunification Day");
        if (sMonth == 5 && sDay == 1) return ("Quốc tế Lao động 1/5", "International Workers' Day");
        if (sMonth == 9 && sDay == 2) return ("Quốc khánh Việt Nam 2/9", "Vietnam National Day");

        if (lDay == 1) return ("Ngày Mùng 1 Âm lịch", "Lunar 1st Day");
        if (lDay == 15) return ("Ngày Rằm (15 Âm lịch)", "Lunar Full Moon (15th)");

        return ("", "");
    }

    private static int JdFromDate(int dd, int mm, int yy)
    {
        int a = (14 - mm) / 12;
        int y = yy + 4800 - a;
        int m = mm + 12 * a - 3;
        int jd = dd + (153 * m + 2) / 5 + 365 * y + y / 4 - y / 100 + y / 400 - 32045;
        if (jd < 2299161)
            jd = dd + (153 * m + 2) / 5 + 365 * y + y / 4 - 32083;
        return jd;
    }

    private static double NewMoon(int k)
    {
        double T = k / 1236.85;
        double T2 = T * T;
        double T3 = T2 * T;
        double dr = Pi / 180.0;
        double jd1 = 2415020.75933 + 29.53058868 * k + 0.0001178 * T2 - 0.000000155 * T3;
        jd1 += 0.00033 * Math.Sin((166.56 + 132.87 * T - 0.009173 * T2) * dr);
        double M = 359.2242 + 29.10535608 * k - 0.0000333 * T2 - 0.00000347 * T3;
        double Mpr = 306.0253 + 385.81691806 * k + 0.0107306 * T2 + 0.00001236 * T3;
        double F = 21.2964 + 390.67050646 * k - 0.0016528 * T2 - 0.00000239 * T3;
        double C1 = (0.1734 - 0.000393 * T) * Math.Sin(M * dr) + 0.0021 * Math.Sin(2 * dr * M);
        C1 = C1 - 0.4068 * Math.Sin(Mpr * dr) + 0.0161 * Math.Sin(dr * 2 * Mpr);
        C1 -= 0.0004 * Math.Sin(dr * 3 * Mpr);
        C1 = C1 + 0.0104 * Math.Sin(dr * 2 * F) - 0.0051 * Math.Sin(dr * (M + Mpr));
        C1 = C1 - 0.0074 * Math.Sin(dr * (M - Mpr)) + 0.0004 * Math.Sin(dr * (2 * F + M));
        C1 = C1 - 0.0004 * Math.Sin(dr * (2 * F - M)) - 0.0006 * Math.Sin(dr * (2 * F + Mpr));
        C1 = C1 + 0.0010 * Math.Sin(dr * (2 * F - Mpr)) + 0.0005 * Math.Sin(dr * (2 * Mpr + M));
        double deltat = T < -11
            ? 0.001 + 0.000839 * T + 0.0002261 * T2 - 0.00000845 * T3 - 0.000000081 * T * T3
            : -0.000278 + 0.000265 * T + 0.000262 * T2;
        return jd1 + C1 - deltat;
    }

    private static int GetNewMoonDay(int k, double timeZone) =>
        (int)Math.Floor(NewMoon(k) + 0.5 + timeZone / 24.0);

    private static double SunLongitude(double jdn)
    {
        double T = (jdn - 2451545.0) / 36525.0;
        double T2 = T * T;
        double dr = Pi / 180.0;
        double M = 357.52910 + 35999.05030 * T - 0.0001559 * T2 - 0.00000048 * T * T2;
        double L0 = 280.46645 + 36000.76983 * T + 0.0003032 * T2;
        double DL = (1.914600 - 0.004817 * T - 0.000014 * T2) * Math.Sin(dr * M);
        DL += (0.019993 - 0.000101 * T) * Math.Sin(dr * 2 * M) + 0.000290 * Math.Sin(dr * 3 * M);
        double L = (L0 + DL) * dr;
        L -= Pi * 2 * Math.Floor(L / (Pi * 2));
        return L;
    }

    private static int GetSunLongitudeSector(int dayNumber, double timeZone) =>
        (int)Math.Floor(SunLongitude(dayNumber - 0.5 - timeZone / 24.0) / Pi * 6.0);

    private static int GetLunarMonth11(int yy, double timeZone)
    {
        int off = JdFromDate(31, 12, yy) - 2415021;
        int k = (int)Math.Floor(off / 29.530588853);
        int nm = GetNewMoonDay(k, timeZone);
        int sunLong = GetSunLongitudeSector(nm, timeZone);
        if (sunLong >= 9)
            nm = GetNewMoonDay(k - 1, timeZone);
        return nm;
    }

    private static int GetLeapMonthOffset(int a11, double timeZone)
    {
        int k = (int)Math.Floor((a11 - 2415021.076998695) / 29.530588853 + 0.5);
        int last = 0;
        int i = 1;
        int arc = GetSunLongitudeSector(GetNewMoonDay(k + i, timeZone), timeZone);
        do
        {
            last = arc;
            i++;
            arc = GetSunLongitudeSector(GetNewMoonDay(k + i, timeZone), timeZone);
        } while (arc != last && i < 14);
        return i - 1;
    }
}
