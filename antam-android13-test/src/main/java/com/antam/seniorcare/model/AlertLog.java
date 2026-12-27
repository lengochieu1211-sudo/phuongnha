package com.antam.seniorcare.model;

public class AlertLog {
    public long id;
    public long timestamp;
    public String severity;     // "NGUY HIỂM", "CẢNH BÁO", "SOS THỦ CÔNG"
    public String reason;
    public String channelsSent; // e.g. "SMS (2), Gọi điện, Email (1)"

    public AlertLog() {
        this.timestamp = System.currentTimeMillis();
    }

    public AlertLog(long timestamp, String severity, String reason, String channelsSent) {
        this.timestamp = timestamp;
        this.severity = severity;
        this.reason = reason;
        this.channelsSent = channelsSent;
    }
}
