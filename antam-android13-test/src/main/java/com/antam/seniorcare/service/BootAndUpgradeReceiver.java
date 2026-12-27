package com.antam.seniorcare.service;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.os.Build;

import com.antam.seniorcare.data.PrefsManager;

/**
 * Dedicated exported receiver for device reboot and APK upgrade events so daily reminders
 * and 24/7 health monitoring resume reliably across all OEM Android ROMs (Huawei, Xiaomi, Oppo, Samsung).
 */
public class BootAndUpgradeReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context context, Intent intent) {
        if (intent == null || intent.getAction() == null) return;
        String action = intent.getAction();
        if (Intent.ACTION_TIME_CHANGED.equals(action) || Intent.ACTION_TIMEZONE_CHANGED.equals(action)) {
            ReminderScheduler.scheduleAll(context);
            return;
        }
        if (Intent.ACTION_BOOT_COMPLETED.equals(action)
                || Intent.ACTION_MY_PACKAGE_REPLACED.equals(action)
                || "android.intent.action.QUICKBOOT_POWERON".equals(action)) {
            ReminderScheduler.scheduleAll(context);
            if (new PrefsManager(context).isMonitorServiceEnabled()) {
                try {
                    Intent svc = new Intent(context, HealthMonitorService.class);
                    if (Build.VERSION.SDK_INT >= 26) context.startForegroundService(svc);
                    else context.startService(svc);
                } catch (Exception ignored) {}
            }
        }
    }
}
