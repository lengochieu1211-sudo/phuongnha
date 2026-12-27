package com.antam.seniorcare.service;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.os.Build;
import android.os.VibrationEffect;
import android.os.Vibrator;

import com.antam.seniorcare.R;
import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.model.ReminderItem;
import com.antam.seniorcare.ui.MainActivity;

public class ReminderReceiver extends BroadcastReceiver {
    public static final String CHANNEL_REMINDERS = "antam_reminders_channel";

    @Override
    public void onReceive(Context context, Intent intent) {
        if (intent == null) return;
        String action = intent.getAction();
        if (Intent.ACTION_BOOT_COMPLETED.equals(action)) {
            ReminderScheduler.scheduleAll(context);
            // Automatically resume 24/7 watch monitoring after phone reboot
            if (new PrefsManager(context).isMonitorServiceEnabled()) {
                try {
                    Intent svc = new Intent(context, HealthMonitorService.class);
                    if (Build.VERSION.SDK_INT >= 26) context.startForegroundService(svc);
                    else context.startService(svc);
                } catch (Exception ignored) {}
            }
            return;
        }

        if (!"com.antam.seniorcare.ACTION_REMINDER".equals(action)) return;
        long id = intent.getLongExtra("id", -1);
        ReminderItem next = null;
        for (ReminderItem item : DatabaseHelper.getInstance(context).getAllReminders()) {
            if (item.id == id && item.enabled) { next = item; break; }
        }
        if (next == null) return; // disabled/deleted alarms must never re-arm
        if (intent.getIntExtra("hour", -1) != next.hour || intent.getIntExtra("minute", -1) != next.minute) {
            ReminderScheduler.schedule(context, next);
            return; // an old alarm must not notify using the newly saved schedule
        }
        String title = next.title;
        String category = next.category;
        String message = next.message;
        if (title == null) title = "Nhắc nhở sức khỏe";
        if (message == null || message.isEmpty()) message = "Đã đến giờ " + title;

        showReminderNotification(context, (int) id, "[" + (category != null ? category : "Nhắc nhở") + "] " + title, message);

        // Gentle vibration pulse for elderly user
        try {
            Vibrator v = (Vibrator) context.getSystemService(Context.VIBRATOR_SERVICE);
            if (v != null) {
                long[] pattern = new long[]{0, 350, 200, 350};
                if (Build.VERSION.SDK_INT >= 26) {
                    v.vibrate(VibrationEffect.createWaveform(pattern, -1));
                } else {
                    v.vibrate(pattern, -1);
                }
            }
        } catch (Exception ignored) {}

        // Reschedule for tomorrow

        ReminderScheduler.schedule(context, next);
    }

    private void showReminderNotification(Context ctx, int notifId, String title, String msg) {
        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm == null) return;

        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel ch = new NotificationChannel(
                    CHANNEL_REMINDERS,
                    "Nhắc nhở uống thuốc & sức khỏe",
                    NotificationManager.IMPORTANCE_HIGH);
            ch.setDescription("Nhắc nhở định kỳ dành cho người lớn tuổi");
            ch.enableVibration(true);
            nm.createNotificationChannel(ch);
        }

        Intent openIntent = new Intent(ctx, MainActivity.class);
        openIntent.putExtra("speak_text", msg);
        openIntent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        int piFlags = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0);
        PendingIntent pi = PendingIntent.getActivity(ctx, notifId, openIntent, piFlags);

        Notification.Builder builder = (Build.VERSION.SDK_INT >= 26)
                ? new Notification.Builder(ctx, CHANNEL_REMINDERS)
                : new Notification.Builder(ctx);

        Notification notif = builder
                .setSmallIcon(R.drawable.ic_notification)
                .setContentTitle(title)
                .setContentText(msg)
                .setStyle(new Notification.BigTextStyle().bigText(msg))
                .setPriority(Notification.PRIORITY_HIGH)
                .setVisibility(Notification.VISIBILITY_PRIVATE)
                .setAutoCancel(true)
                .setContentIntent(pi)
                .build();

        try { nm.notify(2000 + notifId, notif); } catch (SecurityException ignored) {}
    }
}
