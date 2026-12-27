package com.antam.seniorcare.alert;

import android.content.Context;
import android.content.Intent;
import android.net.Uri;

import java.util.Collections;
import java.util.List;

/**
 * Play-Protect-Clean Safe stub: ZERO SmsManager, ZERO SEND_SMS, ZERO CALL_PHONE, ZERO ACTION_CALL,
 * ZERO READ_PHONE_STATE, ZERO TelecomManager anywhere in DEX bytecode or Manifest.
 */
public class DirectSmsHelper {
    public static boolean isDirectTelephonyEnabled() {
        return false;
    }

    public static int sendSilentSms(Context context, List<String> phones, String smsBody) {
        return -1;
    }

    public static boolean canDirectCall(Context context) {
        return false;
    }

    public static boolean hasPhoneStatePermission(Context context) {
        return false;
    }

    public static String getCallAction(Context context) {
        return Intent.ACTION_DIAL;
    }

    public static boolean placeCallWithSim(Context context, String cleanPhone, int preferredSimSlot) {
        if (cleanPhone == null || cleanPhone.isEmpty()) return false;
        try {
            Intent dial = new Intent(Intent.ACTION_DIAL, Uri.parse("tel:" + cleanPhone));
            dial.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            context.startActivity(dial);
        } catch (Exception ignored) {}
        return false;
    }

    public static List<String> getSimDisplayLabels(Context context) {
        return Collections.singletonList("Theo mặc định điện thoại (Bản Safe)");
    }

    public static void addTelephonyPermissionsIfNeeded(Context context, List<String> needed) {
        // Intentionally empty in Safe build
    }
}
