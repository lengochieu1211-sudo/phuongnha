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
    public static boolean grantedReadScope(String uri, boolean approvedSpO2) {
        return "https://www.huawei.com/healthkit/heartrate.read".equals(uri)
                || "https://www.huawei.com/healthkit/step.read".equals(uri)
                || (approvedSpO2 && "https://www.huawei.com/healthkit/oxygensaturation.read".equals(uri));
    }
    /** Select only valid timestamps; reject conflicting same-time records. */
    public static final class Latest {
        private long time;
        private double value;
        private boolean ambiguous;
        public void offer(long time, long start, long end, double value, double max) {
            if (!validPoint(time, start, end, value, max)) return;
            if (time > this.time) { this.time = time; this.value = value; ambiguous = false; }
            else if (time == this.time && value != this.value) ambiguous = true;
        }
        public boolean hasValue() { return time > 0 && !ambiguous; }
        public long time() { return time; }
        public double value() { return value; }
    }
    public static boolean canReadSpO2(boolean approvedBuild, boolean granted) {
        return approvedBuild && granted;
    }
}
