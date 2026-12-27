package com.antam.seniorcare.alert;

import android.Manifest;
import android.annotation.SuppressLint;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.location.Location;
import android.location.LocationManager;
import android.media.AudioAttributes;
import android.media.Ringtone;
import android.media.RingtoneManager;
import android.net.Uri;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.VibrationEffect;
import android.os.Vibrator;
import android.widget.Toast;

import com.antam.seniorcare.R;
import com.antam.seniorcare.data.DatabaseHelper;
import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.engine.VoiceAdvisor;
import com.antam.seniorcare.model.AlertLog;
import com.antam.seniorcare.model.EmergencyContact;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.model.UserProfile;
import com.antam.seniorcare.ui.MainActivity;

import java.text.Normalizer;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Dispatches multi-channel emergency alerts to family members cleanly:
 * - Phone Call: binds exact Dual-SIM PhoneAccountHandle via DirectSmsHelper.placeCallWithSim()
 *   so 2-SIM phones dial immediately without popping up a SIM chooser dialog.
 * - Silent SMS (+ GPS): runs immediately in parallel background thread.
 * - Email: uses the phone's already signed-in Mail/Gmail app by default (zero password setup!),
 *   with optional silent background SMTP mode if explicitly enabled by the user.
 */
public class AlertDispatcher {

    public static final String CHANNEL_EMERGENCY = "antam_emergency_channel";

    public static class DispatchReport {
        public String callStatus = "Chưa bật";
        public String smsStatus = "Chưa bật";
        public String emailStatus = "Chưa bật";
        public String primaryPhone = "";
        public String primaryName = "";
        public List<String> allPhones = new ArrayList<>();
        public List<String> allEmails = new ArrayList<>();
        public String smsBody = "";
        public String emailSubject = "";
        public String emailBody = "";
        public boolean emailSentAuto = false;
        public boolean emailSubmissionUncertain = false;
        public boolean smsSentAuto = false; // submission is not delivery confirmation
        public boolean smsSubmittedAuto = false;
        public boolean hasContacts = false;
        public boolean skipped = false;
    }

    public interface DispatchCallback {
        void onComplete(DispatchReport report);
    }

    private static final ExecutorService DISPATCH_EXECUTOR = Executors.newSingleThreadExecutor();
    private static final java.util.concurrent.atomic.AtomicBoolean IN_FLIGHT = new java.util.concurrent.atomic.AtomicBoolean();

    private final Context context;
    private final Handler mainHandler = new Handler(Looper.getMainLooper());

    public AlertDispatcher(Context context) {
        this.context = context.getApplicationContext();
    }

    public void dispatchEmergency(String severity, String reason, HealthReading reading,
                                  boolean allowUiFallback, VoiceAdvisor voiceAdvisor,
                                  DispatchCallback callback) {
        dispatchEmergency(severity, reason, reading, allowUiFallback, !allowUiFallback, voiceAdvisor, callback);
    }

    public void dispatchEmergency(String severity, String reason, HealthReading reading,
                                  boolean allowUiFallback, boolean automatic,
                                  VoiceAdvisor voiceAdvisor, DispatchCallback callback) {
        PrefsManager prefs = new PrefsManager(context);
        UserProfile profile = prefs.loadProfile();
        DatabaseHelper db = DatabaseHelper.getInstance(context);
        List<EmergencyContact> contacts = db.getAllContacts();
        if (!IN_FLIGHT.compareAndSet(false, true)) {
            if (callback != null) {
                DispatchReport busy = new DispatchReport();
                busy.skipped = true;
                busy.callStatus = busy.smsStatus = busy.emailStatus = "Đang xử lý cảnh báo trước; chưa gửi lần mới.";
                mainHandler.post(() -> callback.onComplete(busy));
            }
            return;
        }
        try {
        // Persist the automatic cooldown reservation before starting background side effects.
        if (automatic && !prefs.tryReserveAutomaticAlert(System.currentTimeMillis(), 300_000L)) {
            IN_FLIGHT.set(false);
            if (callback != null) {
                DispatchReport cooldown = new DispatchReport();
                cooldown.skipped = true;
                cooldown.callStatus = cooldown.smsStatus = cooldown.emailStatus = "Trong thời gian chờ giữa các cảnh báo; chưa gửi lại.";
                mainHandler.post(() -> callback.onComplete(cooldown));
            }
            return;
        }
        if (!automatic) prefs.setLastAlertTimestamp(System.currentTimeMillis());

        // 1. Local alarm + vibration + Vietnamese voice alert immediately
        triggerLocalAlarm(profile.voiceAlert, voiceAdvisor,
                "Cảnh báo khẩn cấp! " + reason + ". Hãy kiểm tra tình trạng và cách liên hệ người thân.");

        String locationLink = getBestLocationLink();
        String timeStr = new SimpleDateFormat("HH:mm dd/MM/yyyy", Locale.getDefault()).format(new Date());

        DispatchReport report = new DispatchReport();
        report.smsBody = stripVietnameseAccents(buildAlertText(profile, severity, reason, reading, timeStr, locationLink, true));
        report.emailSubject = "[KHẨN CẤP - AN TÂM CAO TUỔI] " + profile.fullName + ": " + reason;
        report.emailBody = buildAlertText(profile, severity, reason, reading, timeStr, locationLink, false);

        EmergencyContact primaryTarget = findPrimaryPhoneContact(contacts);

        if (contacts.isEmpty()) {
            report.hasContacts = false;
            report.callStatus = "Chưa có SĐT người thân";
            report.smsStatus = "Chưa có SĐT người thân";
            report.emailStatus = "Chưa có Email người thân";
            postEmergencyNotification(severity, reason, null, null, null, null, null, null);
            IN_FLIGHT.set(false);
            db.insertAlertLog(new AlertLog(System.currentTimeMillis(), severity, reason, "Chưa có người thân"));
            if (callback != null) mainHandler.post(() -> callback.onComplete(report));
            return;
        }

        report.hasContacts = true;
        for (EmergencyContact c : contacts) {
            String cleanPhone = sanitizePhone(c.phone);
            if (!cleanPhone.isEmpty() && !report.allPhones.contains(cleanPhone)) report.allPhones.add(cleanPhone);
            if (SmtpEmailSender.isValidAddress(c.email) && !report.allEmails.contains(c.email.trim())) report.allEmails.add(c.email.trim());
        }
        report.hasContacts = !report.allPhones.isEmpty() || !report.allEmails.isEmpty();
        if (primaryTarget != null) {
            report.primaryPhone = sanitizePhone(primaryTarget.phone);
            report.primaryName = primaryTarget.name;
        }

        postEmergencyNotification(severity, reason, profile.autoCall ? primaryTarget : null, profile.autoEmail && profile.useBuiltInEmail ? report.allEmails : null, report.emailSubject, report.emailBody,
                profile.autoSms && !DirectSmsHelper.isDirectTelephonyEnabled() ? report.allPhones : null, report.smsBody);

        // Automatic background activity launches are restricted; offer notification actions instead.
        final boolean willPlaceCall = allowUiFallback && DirectSmsHelper.isDirectTelephonyEnabled()
                && profile.autoCall && !report.primaryPhone.isEmpty();
        if (profile.autoCall) {
            report.callStatus = report.primaryPhone.isEmpty() ? "Người thân chưa có số điện thoại" :
                    "Bấm Gọi trong thông báo hoặc ứng dụng.";
        }
        DISPATCH_EXECUTOR.execute(() -> {
          try {
            List<String> channels = new ArrayList<>();
            if (willPlaceCall) {
                java.util.concurrent.FutureTask<Boolean> call = null;
                try {
                    // Wait for actual request result rather than claiming success before the main thread runs.
                    call = new java.util.concurrent.FutureTask<>(
                            () -> DirectSmsHelper.placeCallWithSim(context, report.primaryPhone, profile.preferredCallSim));
                    mainHandler.post(call);
                    boolean requested = call.get(10, java.util.concurrent.TimeUnit.SECONDS);
                    report.callStatus = requested ? "Đã yêu cầu gọi; chưa xác nhận kết nối." :
                            "Không xác nhận gọi tự động. Kiểm tra màn hình gọi hoặc bấm Gọi.";
                } catch (Exception e) {
                    if (call != null) { mainHandler.removeCallbacks(call); call.cancel(false); }
                    report.callStatus = "Chưa xác nhận yêu cầu gọi.";
                }
                channels.add(report.callStatus);
            }

            // Silent SMS (Full build)
            if (profile.autoSms) {
                if (report.allPhones.isEmpty()) {
                    report.smsStatus = "Chưa có SĐT người thân";
                } else {
                    int smsCount = DirectSmsHelper.sendSilentSms(context, report.allPhones, report.smsBody);
                    if (smsCount > 0) {
                        report.smsSubmittedAuto = true;
                        report.smsStatus = "Đã chuyển yêu cầu SMS cho Android (" + smsCount + "/" + report.allPhones.size() + "); chưa xác nhận gửi/nhận.";
                        channels.add("SMS yêu cầu (" + smsCount + ") — chưa xác nhận");
                    } else if (DirectSmsHelper.isDirectTelephonyEnabled()) {
                        report.smsStatus = smsCount == -1 ? "Chưa cấp quyền gửi SMS; có thể mở Tin nhắn để gửi thủ công." : "Không chuyển được yêu cầu SMS; kiểm tra SIM và kết nối.";
                        channels.add("SMS chưa gửi");
                    } else {
                        report.smsStatus = "Bản Safe: bấm nút Mở Tin nhắn SMS bên dưới (đã điền sẵn nội dung; vị trí nếu có)";
                        channels.add("SMS sẵn sàng 1 chạm");
                    }
                }
            }

            // Email: default uses phone's built-in Mail/Gmail app (no SMTP password required)
            if (profile.autoEmail) {
                if (report.allEmails.isEmpty()) {
                    report.emailStatus = "Người thân chưa có địa chỉ Email";
                } else if (!profile.useBuiltInEmail
                        && profile.smtpUser != null && !profile.smtpUser.trim().isEmpty()
                        && profile.smtpPass != null && !profile.smtpPass.trim().isEmpty()) {
                    // Optional silent background SMTP mode
                    SmtpEmailSender.SendResult res = SmtpEmailSender.sendEmail(
                            profile.smtpHost, profile.smtpPort, profile.smtpUser, profile.smtpPass,
                            report.allEmails, report.emailSubject, report.emailBody);
                    if (res.success) {
                        report.emailSentAuto = true;
                        report.emailStatus = "Máy chủ SMTP đã nhận yêu cầu cho " + report.allEmails.size() + " địa chỉ; chưa xác nhận phát tới hộp thư.";
                        channels.add("Email SMTP (" + report.allEmails.size() + ")");
                    } else {
                        report.emailSubmissionUncertain = res.uncertain;
                        report.emailStatus = res.message + " — Kiểm tra trước khi gửi lại";
                        channels.add("Email lỗi SMTP");
                    }
                } else {
                    // Email drafts always require the user to review and send in a mail app.
                    report.emailStatus = "Bấm Mở Mail để kiểm tra nội dung và gửi; chưa gửi email.";
                    channels.add("Mail có sẵn (chờ gửi)");
                }
            }

            String summary = channels.isEmpty() ? "Chỉ báo động tại chỗ" : joinStrings(" • ", channels);
            db.insertAlertLog(new AlertLog(System.currentTimeMillis(), severity, reason, summary));

          } catch (RuntimeException e) {
            report.emailStatus = "Không xác nhận hoàn tất; kiểm tra nhật ký và ứng dụng.";
          } finally {
            IN_FLIGHT.set(false);
            if (callback != null) mainHandler.post(() -> callback.onComplete(report));
          }
        });
        } catch (RuntimeException e) {
            IN_FLIGHT.set(false);
            DispatchReport failure = new DispatchReport();
            failure.skipped = true;
            failure.callStatus = failure.smsStatus = failure.emailStatus = "Không xác nhận xử lý cảnh báo; kiểm tra ứng dụng.";
            if (callback != null) mainHandler.post(() -> callback.onComplete(failure));
        }
    }

    public void placePhoneCall(String phone) {
        int preferredSim = new PrefsManager(context).loadProfile().preferredCallSim;
        placePhoneCall(phone, preferredSim);
    }

    public void placePhoneCall(String phone, int preferredSimSlot) {
        String clean = sanitizePhone(phone);
        if (clean.isEmpty()) {
            Toast.makeText(context, "Số điện thoại không hợp lệ.", Toast.LENGTH_LONG).show();
            return;
        }
        boolean requested = DirectSmsHelper.placeCallWithSim(context, clean, preferredSimSlot);
        if (!requested) Toast.makeText(context, "Kiểm tra ứng dụng Gọi điện; chưa xác nhận cuộc gọi.", Toast.LENGTH_LONG).show();
    }

    public void openSmsComposer(List<String> phones, String body) {
        if (phones == null || phones.isEmpty()) return;
        mainHandler.post(() -> {
            try {
                String recipients = joinStrings(";", phones);
                Intent i = new Intent(Intent.ACTION_SENDTO);
                i.setData(Uri.parse("smsto:" + recipients));
                i.putExtra("sms_body", body);
                i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
                context.startActivity(i);
            } catch (Exception ignored) { Toast.makeText(context, "Không mở được ứng dụng Tin nhắn.", Toast.LENGTH_LONG).show(); }
        });
    }

    public Intent buildBuiltInEmailIntent(List<String> emails, String subject, String body) {
        Intent sendTo = new Intent(Intent.ACTION_SENDTO);
        String recipients = joinStrings(",", emails);
        sendTo.setData(Uri.parse("mailto:" + Uri.encode(recipients, "@,") +
                "?subject=" + Uri.encode(subject == null ? "" : subject) +
                "&body=" + Uri.encode(body == null ? "" : body)));
        sendTo.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        return sendTo;
    }

    public void openEmailChooser(List<String> emails, String subject, String body) {
        if (emails == null || emails.isEmpty()) return;
        mainHandler.post(() -> {
            try {
                context.startActivity(buildBuiltInEmailIntent(emails, subject, body));
            } catch (Exception e) {
                Toast.makeText(context, "Không tìm thấy ứng dụng Gmail/Email trên điện thoại!", Toast.LENGTH_LONG).show();
            }
        });
    }

    private static String joinStrings(String sep, List<String> items) {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < items.size(); i++) {
            if (i > 0) sb.append(sep);
            sb.append(items.get(i));
        }
        return sb.toString();
    }

    private void postEmergencyNotification(String severity, String reason, EmergencyContact callTarget,
                                           List<String> emails, String emailSubject, String emailBody, List<String> phones, String smsBody) {
        try {
            NotificationManager nm = (NotificationManager) context.getSystemService(Context.NOTIFICATION_SERVICE);
            if (nm == null) return;
            if (Build.VERSION.SDK_INT >= 26) {
                NotificationChannel ch = new NotificationChannel(
                        CHANNEL_EMERGENCY,
                        "Cảnh báo khẩn cấp SOS",
                        NotificationManager.IMPORTANCE_HIGH);
                ch.setDescription("Cảnh báo khi phát hiện nhịp tim hoặc SpO2 nguy hiểm");
                ch.enableVibration(true);
                nm.createNotificationChannel(ch);
            }

            int piFlags = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 23 ? PendingIntent.FLAG_IMMUTABLE : 0);
            Intent openApp = new Intent(context, MainActivity.class);
            openApp.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
            PendingIntent openPi = PendingIntent.getActivity(context, 9001, openApp, piFlags);

            Notification.Builder b = (Build.VERSION.SDK_INT >= 26)
                    ? new Notification.Builder(context, CHANNEL_EMERGENCY)
                    : new Notification.Builder(context);

            b.setSmallIcon(R.drawable.ic_notification)
             .setContentTitle(severity)
             .setContentText(reason)
             .setStyle(new Notification.BigTextStyle().bigText(reason))
             .setCategory(Notification.CATEGORY_ALARM)
             .setVisibility(Notification.VISIBILITY_PRIVATE)
             .setPriority(Notification.PRIORITY_HIGH)
             .setAutoCancel(true)
             .setContentIntent(openPi);

            if (callTarget != null && !sanitizePhone(callTarget.phone).isEmpty()) {
                Intent callIntent = new Intent(Intent.ACTION_DIAL);
                callIntent.setData(Uri.parse("tel:" + sanitizePhone(callTarget.phone)));
                PendingIntent callPi = PendingIntent.getActivity(context, 9002, callIntent, piFlags);
                b.addAction(new Notification.Action.Builder(0, "GỌI " + callTarget.name, callPi).build());
            }

            if (emails != null && !emails.isEmpty() && emailSubject != null) {
                Intent mailIntent = buildBuiltInEmailIntent(emails, emailSubject, emailBody);
                PendingIntent mailPi = PendingIntent.getActivity(context, 9003, mailIntent, piFlags);
                b.addAction(new Notification.Action.Builder(0, "GỬI EMAIL", mailPi).build());
            }

            if (phones != null && !phones.isEmpty()) {
                Intent smsIntent = new Intent(Intent.ACTION_SENDTO, Uri.parse("smsto:" + joinStrings(";", phones)));
                smsIntent.putExtra("sms_body", smsBody);
                PendingIntent smsPi = PendingIntent.getActivity(context, 9004, smsIntent, piFlags);
                b.addAction(new Notification.Action.Builder(0, "MỞ TIN NHẮN", smsPi).build());
            }
            nm.notify(9000, b.build());
        } catch (Exception ignored) {}
    }

    public static String sanitizePhone(String phone) {
        if (phone == null) return "";
        String clean = phone.trim().replaceAll("[\\s().-]", "");
        return clean.matches("\\+?[0-9]{7,15}") ? clean : "";
    }

    public static String stripVietnameseAccents(String input) {
        if (input == null) return "";
        String replaced = input.replace('đ', 'd').replace('Đ', 'D')
                .replace("≥", ">=").replace("≤", "<=").replace("—", "-").replace("•", "-");
        String normalized = Normalizer.normalize(replaced, Normalizer.Form.NFD);
        return normalized.replaceAll("\\p{InCombiningDiacriticalMarks}+", "");
    }

    private EmergencyContact findPrimaryPhoneContact(List<EmergencyContact> contacts) {
        for (EmergencyContact c : contacts) {
            if (c.isPrimary && !sanitizePhone(c.phone).isEmpty()) return c;
        }
        for (EmergencyContact c : contacts) {
            if (!sanitizePhone(c.phone).isEmpty()) return c;
        }
        return null;
    }

    private void triggerLocalAlarm(boolean speak, VoiceAdvisor voiceAdvisor, String speech) {
        mainHandler.post(() -> {
            try {
                Vibrator v = (Vibrator) context.getSystemService(Context.VIBRATOR_SERVICE);
                if (v != null) {
                    long[] pattern = {0, 600, 300, 600, 300, 800};
                    if (Build.VERSION.SDK_INT >= 26) {
                        v.vibrate(VibrationEffect.createWaveform(pattern, -1));
                    } else {
                        v.vibrate(pattern, -1);
                    }
                }
            } catch (Exception ignored) {}

            try {
                Uri alarmUri = RingtoneManager.getDefaultUri(RingtoneManager.TYPE_ALARM);
                if (alarmUri == null) alarmUri = RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION);
                Ringtone ring = RingtoneManager.getRingtone(context, alarmUri);
                if (ring != null) {
                    ring.setAudioAttributes(new AudioAttributes.Builder()
                            .setUsage(AudioAttributes.USAGE_ALARM)
                            .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                            .build());
                    ring.play();
                    mainHandler.postDelayed(ring::stop, 4500);
                }
            } catch (Exception ignored) {}

            if (speak && voiceAdvisor != null) {
                voiceAdvisor.speak(speech);
            }
        });
    }

    @SuppressLint("MissingPermission")
    private String getBestLocationLink() {
        if (!hasPermission(Manifest.permission.ACCESS_FINE_LOCATION)
                && !hasPermission(Manifest.permission.ACCESS_COARSE_LOCATION)) {
            return "";
        }
        try {
            LocationManager lm = (LocationManager) context.getSystemService(Context.LOCATION_SERVICE);
            if (lm == null) return "";
            Location best = null;
            for (String provider : lm.getProviders(true)) {
                Location l = lm.getLastKnownLocation(provider);
                if (l != null && (best == null || l.getTime() > best.getTime())) {
                    best = l;
                }
            }
            if (best != null && System.currentTimeMillis() - best.getTime() >= 0
                    && System.currentTimeMillis() - best.getTime() <= 5 * 60_000L) {
                return String.format(Locale.US, "https://maps.google.com/?q=%.6f,%.6f",
                        best.getLatitude(), best.getLongitude());
            }
        } catch (Exception ignored) {}
        return "";
    }

    private boolean hasPermission(String perm) {
        if (Build.VERSION.SDK_INT < 23) return true;
        return context.checkSelfPermission(perm) == PackageManager.PERMISSION_GRANTED;
    }

    public static String buildAlertText(UserProfile p, String severity, String reason,
                                        HealthReading r, String timeStr, String locationLink, boolean compact) {
        StringBuilder sb = new StringBuilder();
        sb.append("[CẢNH BÁO ").append(severity).append("] ").append(p.fullName)
          .append(" (").append(p.age).append(" tuổi)\n");
        sb.append("Lý do: ").append(reason).append("\n");
        if (r != null) {
            sb.append("Chỉ số: HR=").append(r.heartRate > 0 ? r.heartRate + " bpm" : "--")
              .append(", SpO2=").append(r.spo2 > 0 ? r.spo2 + "%" : "--")
              .append(", Bước=").append(r.steps);
            if (r.systolicBp > 0) sb.append(", HA=").append(r.systolicBp).append("/").append(r.diastolicBp);
            sb.append("\n");
            if (!compact) {
                sb.append("Nguồn dữ liệu: ").append(r.source).append("\n");
            }
        }
        if (!compact) {
            // Do not include CCCD-derived address or medical history in automated messages.
        }
        sb.append("Thời gian: ").append(timeStr);
        if (locationLink != null && !locationLink.isEmpty()) {
            sb.append("\nVị trí: ").append(locationLink);
        }
        if (!compact) {
            sb.append("\n\nVui lòng liên hệ kiểm tra tình trạng của người thân ngay lập tức!\n-- Ứng dụng An Tâm Cao Tuổi --");
        }
        return sb.toString();
    }
}
