package com.antam.seniorcare.model;

public class ReminderItem {
    public long id;
    public String title;
    public String category;   // "Thuốc", "Uống nước", "Đo chỉ số", "Vận động", "Ăn uống"
    public int hour;          // 0..23
    public int minute;        // 0..59
    public boolean enabled;
    public String message;

    public ReminderItem() {}

    public ReminderItem(long id, String title, String category, int hour, int minute, boolean enabled, String message) {
        this.id = id;
        this.title = title;
        this.category = category;
        this.hour = hour;
        this.minute = minute;
        this.enabled = enabled;
        this.message = message;
    }

    public String getFormattedTime() {
        return String.format("%02d:%02d", hour, minute);
    }
}
