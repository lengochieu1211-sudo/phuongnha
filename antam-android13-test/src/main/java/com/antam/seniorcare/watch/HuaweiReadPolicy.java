package com.antam.seniorcare.watch;

/** Pure input checks; no SDK or persistence dependency in standard build. */
public final class HuaweiReadPolicy {
    private HuaweiReadPolicy() {}
    public static final long WINDOW_MS = 24L * 60 * 60 * 1000;
    public static boolean validPoint(long time, long queryStart, long queryEnd,
                                     double value, double max) {
        return time > 0 && time >= queryStart && time <= queryEnd
                && Double.isFinite(value) && value > 0 && value <= max;
    }
    public static boolean validSteps(long end, long dayStart, long queryEnd, int steps) {
        return end > 0 && end >= dayStart && end <= queryEnd && steps >= 0;
    }
    public static boolean canReadSpO2(boolean approvedBuild, boolean granted) {
        return approvedBuild && granted;
    }
}
