package com.antam.seniorcare.service;

import android.app.AlarmManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.os.Build;

import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.model.ReminderItem;

import java.util.Calendar;
import java.util.List;

public class ReminderScheduler {

    public static void scheduleAll(Context context) {
        List<ReminderItem> list = DatabaseHelper.getInstance(context).getAllReminders();
        for (ReminderItem item : list) {
            if (item.enabled) {
                schedule(context, item);
            } else {
                cancel(context, item.id);
            }
        }
    }

    public static void schedule(Context context, ReminderItem item) {
        if (!item.enabled) { cancel(context, item.id); return; }
        if (item.hour < 0 || item.hour > 23 || item.minute < 0 || item.minute > 59 || item.id <= 0) return;
        AlarmManager am = (AlarmManager) context.getSystemService(Context.ALARM_SERVICE);
        if (am == null) return;

        Calendar cal = Calendar.getInstance();
        cal.set(Calendar.HOUR_OF_DAY, item.hour);
        cal.set(Calendar.MINUTE, item.minute);
        cal.set(Calendar.SECOND, 0);
        cal.set(Calendar.MILLISECOND, 0);
        if (cal.getTimeInMillis() <= System.currentTimeMillis()) {
            cal.add(Calendar.DAY_OF_YEAR, 1);
        }

        Intent intent = new Intent(context, ReminderReceiver.class);
        intent.setAction("com.antam.seniorcare.ACTION_REMINDER");
        intent.putExtra("id", item.id);
        intent.putExtra("title", item.title);
        intent.putExtra("category", item.category);
        intent.putExtra("message", item.message);
        intent.putExtra("hour", item.hour);
        intent.putExtra("minute", item.minute);

        int flags = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0);
        PendingIntent pi = PendingIntent.getBroadcast(
                context,
                (int) (item.id + 10000),
                intent,
                flags);

        try {
            if (Build.VERSION.SDK_INT >= 31 && !am.canScheduleExactAlarms()) {
                am.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, cal.getTimeInMillis(), pi);
            } else if (Build.VERSION.SDK_INT >= 23) {
                am.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, cal.getTimeInMillis(), pi);
            } else {
                am.setExact(AlarmManager.RTC_WAKEUP, cal.getTimeInMillis(), pi);
            }
        } catch (SecurityException e) {
            am.set(AlarmManager.RTC_WAKEUP, cal.getTimeInMillis(), pi);
        }
    }

    public static void cancel(Context context, long id) {
        AlarmManager am = (AlarmManager) context.getSystemService(Context.ALARM_SERVICE);
        if (am == null) return;
        Intent intent = new Intent(context, ReminderReceiver.class);
        intent.setAction("com.antam.seniorcare.ACTION_REMINDER");
        int flags = PendingIntent.FLAG_NO_CREATE | (Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0);
        PendingIntent pi = PendingIntent.getBroadcast(
                context,
                (int) (id + 10000),
                intent,
                flags);
        if (pi != null) {
            am.cancel(pi);
            pi.cancel();
        }
    }
}
