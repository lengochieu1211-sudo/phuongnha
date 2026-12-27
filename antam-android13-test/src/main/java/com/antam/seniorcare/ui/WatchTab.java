package com.antam.seniorcare.ui;

import android.graphics.Color;
import android.graphics.Typeface;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;

import com.antam.seniorcare.data.PrefsManager;
import com.antam.seniorcare.model.HealthReading;
import com.antam.seniorcare.watch.BleWatchManager;
import com.antam.seniorcare.watch.HealthConnectReader;

import java.util.List;

public class WatchTab {

    public static View build(MainActivity activity) {
        ScrollView scroll = new ScrollView(activity);
        scroll.setBackgroundColor(UiHelper.COLOR_BG);

        LinearLayout root = new LinearLayout(activity);
        root.setOrientation(LinearLayout.VERTICAL);
        int p = UiHelper.dp(activity, 14);
        root.setPadding(p, p, p, UiHelper.dp(activity, 24));

        PrefsManager prefs = new PrefsManager(activity);
        HealthConnectReader hc = activity.getHealthConnectReader();

        // 1. 24/7 Background Monitoring Status Card (Top prominence)
        boolean monOn = prefs.isMonitorServiceEnabled();
        LinearLayout svcCard = UiHelper.createCard(activity,
                monOn ? UiHelper.COLOR_MINT_BG : UiHelper.COLOR_CARD,
                monOn ? UiHelper.COLOR_PRIMARY : UiHelper.COLOR_BORDER);

        LinearLayout svcTop = UiHelper.createHorizontalRow(activity);
        LinearLayout svcTitleCol = new LinearLayout(activity);
        svcTitleCol.setOrientation(LinearLayout.VERTICAL);
        svcTitleCol.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView svcTitle = UiHelper.createBodyText(activity, "Giám sát nền tự động 24/7", 17, UiHelper.COLOR_TEXT);
        svcTitle.setTypeface(null, Typeface.BOLD);
        svcTitleCol.addView(svcTitle);

        LinearLayout svcPillRow = new LinearLayout(activity);
        svcPillRow.setOrientation(LinearLayout.HORIZONTAL);
        svcPillRow.setPadding(0, UiHelper.dp(activity, 4), 0, 0);
        svcPillRow.addView(UiHelper.createBadge(activity,
                monOn ? "Đã bật cài đặt" : "Đã tắt",
                monOn ? UiHelper.COLOR_SUCCESS_SOFT : UiHelper.COLOR_SURFACE_SUB,
                monOn ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_SUBTLE));
        svcTitleCol.addView(svcPillRow);
        svcTop.addView(svcTitleCol);

        Switch swMonitor = new Switch(activity);
        swMonitor.setChecked(monOn);
        swMonitor.setOnCheckedChangeListener((b, checked) -> activity.toggleMonitorService(checked));
        svcTop.addView(swMonitor);
        svcCard.addView(svcTop);

        TextView svcDesc = UiHelper.createBodyText(activity,
                "Thử đồng bộ mỗi 3 phút khi hệ thống cho phép. Cần quyền, đồng hồ tương thích và dữ liệu mới; không thay thế dịch vụ cấp cứu.",
                13, UiHelper.COLOR_MUTED);
        svcDesc.setPadding(0, UiHelper.dp(activity, 8), 0, 0);
        svcCard.addView(svcDesc);
        root.addView(svcCard);

        // 2. Direct Bluetooth BLE GATT Scanner & Connector
        LinearLayout bleCard = UiHelper.createCard(activity);
        String bleStatus = activity.getLastBleStatus();
        boolean bleConnected = bleStatus != null && (bleStatus.startsWith("Đã nhận phép đo BLE"));
        bleCard.addView(UiHelper.createCardHeader(activity,
                "Kết nối trực tiếp Bluetooth BLE",
                bleConnected ? "Đã nhận số đo" : "Chưa xác nhận số đo",
                bleConnected ? UiHelper.COLOR_SUCCESS_SOFT : UiHelper.COLOR_BLUE_SOFT,
                bleConnected ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_BLUE));

        bleCard.addView(UiHelper.createBodyText(activity,
                "Đọc nhịp tim, SpO2 và pin nếu thiết bị công bố dịch vụ BLE chuẩn. Tùy hãng/model; kết nối BLE không đảm bảo có đủ chỉ số.",
                13, UiHelper.COLOR_MUTED));

        bleCard.addView(UiHelper.createCalloutBox(activity,
                "Trạng thái kết nối",
                bleStatus,
                bleConnected ? UiHelper.COLOR_SUCCESS_SOFT : UiHelper.COLOR_SURFACE_SUB,
                bleConnected ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_PRIMARY));

        Button scanBtn = UiHelper.createPrimaryButton(activity, "Quét thiết bị BLE", "#0F766E");
        scanBtn.setOnClickListener(v -> activity.startBleScan());

        Button disconnBtn = UiHelper.createOutlineButton(activity, "Ngắt kết nối", UiHelper.COLOR_DANGER);
        disconnBtn.setOnClickListener(v -> activity.disconnectBle());

        bleCard.addView(UiHelper.createTwoColRow(activity, scanBtn, disconnBtn));

        List<BleWatchManager.ScannedDevice> devices = activity.getScannedBleDevices();
        if (!devices.isEmpty()) {
            bleCard.addView(UiHelper.createDivider(activity));
            TextView foundTitle = UiHelper.createFieldLabel(activity,
                    "Thiết bị tìm thấy (" + devices.size() + ") — chạm để kết nối");
            bleCard.addView(foundTitle);

            for (BleWatchManager.ScannedDevice dev : devices) {
                LinearLayout row = new LinearLayout(activity);
                row.setOrientation(LinearLayout.HORIZONTAL);
                row.setGravity(Gravity.CENTER_VERTICAL);
                row.setBackground(UiHelper.rippleRect(
                        UiHelper.COLOR_SURFACE_SUB,
                        Color.parseColor("#220F766E"),
                        UiHelper.dp(activity, 12),
                        UiHelper.COLOR_BORDER,
                        UiHelper.dp(activity, 1)));
                int rp = UiHelper.dp(activity, 12);
                row.setPadding(rp, rp, rp, rp);
                LinearLayout.LayoutParams rlp = new LinearLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
                rlp.topMargin = UiHelper.dp(activity, 4);
                rlp.bottomMargin = UiHelper.dp(activity, 4);
                row.setLayoutParams(rlp);

                LinearLayout infoCol = new LinearLayout(activity);
                infoCol.setOrientation(LinearLayout.VERTICAL);
                infoCol.setLayoutParams(new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

                TextView dn = UiHelper.createBodyText(activity, dev.name, 15, UiHelper.COLOR_TEXT);
                dn.setTypeface(null, Typeface.BOLD);
                infoCol.addView(dn);
                infoCol.addView(UiHelper.createBodyText(activity,
                        dev.brandHint + " • " + dev.address + "\n" + dev.diagnostics(), 12, UiHelper.COLOR_SUBTLE));
                row.addView(infoCol);

                String sigLabel;
                int sigBg, sigColor;
                if (!dev.liveAdvertisement()) {
                    sigLabel = "Chưa thấy";sigBg=UiHelper.COLOR_SURFACE_SUB;sigColor=UiHelper.COLOR_MUTED;
                } else if(dev.hasHr()&&dev.connectable){
                    sigLabel="0x180D";sigBg=UiHelper.COLOR_SUCCESS_SOFT;sigColor=UiHelper.COLOR_SUCCESS;
                } else if(!dev.connectable){
                    sigLabel="Không nối";sigBg=UiHelper.COLOR_SURFACE_SUB;sigColor=UiHelper.COLOR_MUTED;
                } else if (dev.rssi >= -65) {
                    sigLabel = "Rất mạnh";
                    sigBg = UiHelper.COLOR_SUCCESS_SOFT;
                    sigColor = UiHelper.COLOR_SUCCESS;
                } else if (dev.rssi >= -82) {
                    sigLabel = "Tốt";
                    sigBg = UiHelper.COLOR_BLUE_SOFT;
                    sigColor = UiHelper.COLOR_BLUE;
                } else {
                    sigLabel = "Yếu";
                    sigBg = UiHelper.COLOR_WARN_SOFT;
                    sigColor = UiHelper.COLOR_WARN;
                }
                row.addView(UiHelper.createBadge(activity, sigLabel, sigBg, sigColor));

                row.setOnClickListener(v -> {
                    if(dev.liveAdvertisement()&&!dev.connectable){
                        android.widget.Toast.makeText(activity,"Luồng quảng bá này không nhận kết nối.",android.widget.Toast.LENGTH_LONG).show();
                    }else if(!dev.liveAdvertisement()||!dev.hasHr()&&!dev.services.contains(BleWatchManager.UUID_PLX_SERVICE)){
                        new android.app.AlertDialog.Builder(activity).setTitle("Chưa xác nhận dịch vụ đo")
                            .setMessage("Danh sách ghép đôi hoặc tên đồng hồ không chứng minh có 0x180D/0x1822. Ưu tiên dòng quảng bá chuẩn; vẫn thử kết nối thiết bị này?")
                            .setNegativeButton("Hủy",null).setPositiveButton("Thử kết nối",(d,w)->activity.connectBleDevice(dev)).show();
                    }else activity.connectBleDevice(dev);
                });
                bleCard.addView(row);
            }
        }
        root.addView(bleCard);

        // Optional official HMS integration; standard apk never bundles HMS SDK.
        LinearLayout huaweiCard = UiHelper.createCard(activity);
        android.content.Intent kitIntent = new android.content.Intent().setClassName(activity,
                "com.antam.seniorcare.watch.HuaweiHealthKitActivity");
        boolean kitPresent = kitIntent.resolveActivity(activity.getPackageManager()) != null;
        huaweiCard.addView(UiHelper.createCardHeader(activity, "Huawei Health Kit",
                kitPresent ? "TEST" : "Chưa tích hợp vào bản này",
                UiHelper.COLOR_SURFACE_SUB, UiHelper.COLOR_SUBTLE));
        huaweiCard.addView(UiHelper.createBodyText(activity,
                "Đọc qua SDK Huawei chính thức sau khi ứng dụng được Huawei phê duyệt và bạn cấp quyền. Không cần Health Sync; không phải kết nối Bluetooth trực tiếp.",
                13, UiHelper.COLOR_MUTED));
        Button kitButton = UiHelper.createPrimaryButton(activity, kitPresent ? "Mở Huawei Health Kit" : "Xem yêu cầu kết nối", "#0F766E");
        kitButton.setOnClickListener(v -> {
            if (kitPresent) {
                try { activity.startActivity(kitIntent); }
                catch (android.content.ActivityNotFoundException ignored) {
                    Toast.makeText(activity, "Bản này chưa có Huawei Health Kit.", Toast.LENGTH_LONG).show();
                }
            } else new android.app.AlertDialog.Builder(activity)
                    .setTitle("Huawei Health Kit")
                    .setMessage("Cần bản TEST được tích hợp SDK chính thức, tài khoản Huawei, ứng dụng Huawei Health và quyền đã được Huawei phê duyệt cho mã ứng dụng/chữ ký số chính xác.")
                    .setPositiveButton("Đóng", null).show();
        });
        huaweiCard.addView(kitButton);
        root.addView(huaweiCard);

        // 3. Huawei Watch Fit 3 / 4 & Android Health Connect Card
        LinearLayout hcCard = UiHelper.createCard(activity);
        boolean hcSupported = HealthConnectReader.isSupported();
        hcCard.addView(UiHelper.createCardHeader(activity,
                "Health Connect",
                hcSupported ? (android.os.Build.VERSION.SDK_INT >= 34 ? "Android 14+" : "Android 9–13") : "Android " + android.os.Build.VERSION.RELEASE,
                hcSupported ? UiHelper.COLOR_SUCCESS_SOFT : UiHelper.COLOR_SURFACE_SUB,
                hcSupported ? UiHelper.COLOR_SUCCESS : UiHelper.COLOR_SUBTLE));

        String hcStatus = hc.providerStatusMessage();
        if (hc.isHuaweiHealthInstalled()) hcStatus += " Có Huawei Health, nhưng phải có dữ liệu được chia sẻ vào Health Connect.";
        hcCard.addView(UiHelper.createBodyText(activity, hcStatus, 13, UiHelper.COLOR_MUTED));

        hcCard.addView(UiHelper.createCalloutBox(activity,
                "Hướng dẫn nhanh cho Huawei Watch Fit",
                "1. Ghép đôi đồng hồ với ứng dụng Huawei Health và bật đo Nhịp tim & SpO2 liên tục.\n" +
                "2. Android 9+: kiểm tra ứng dụng đồng hồ có hỗ trợ Health Connect và cho phép chia sẻ các chỉ số mong muốn; chỉ đồng bộ được dữ liệu thực sự xuất hiện.\n" +
                "3. Nếu đồng hồ có chế độ phát nhịp tim BLE, bật rồi quét và ưu tiên dòng 0x180D. Không thấy 0x180D không có nghĩa chắc chắn thiết bị không hỗ trợ.\n" +
                "4. Kết quả đồng bộ liệt kê từng chỉ số và ứng dụng nguồn. Huawei Health có thể chỉ ghi một số loại dữ liệu; không suy ra nhịp tim/SpO₂ từ số bước, giấc ngủ hoặc năng lượng.\n" +
                "5. Nếu thiếu dữ liệu, xem mục Huawei Health Kit riêng phía trên.",
                UiHelper.COLOR_BLUE_SOFT, UiHelper.COLOR_BLUE));

        Button grantHcBtn = UiHelper.createPrimaryButton(activity, hc.isProviderAvailable() ? "Cấp quyền Health Connect" : "Cài / cập nhật Health Connect", "#0F766E");
        grantHcBtn.setOnClickListener(v -> {
            if (HealthConnectReader.isSupported()) {
                hc.openPermissionsScreen(activity);
            } else {
                Toast.makeText(activity, "Health Connect không hỗ trợ phiên bản Android này.", Toast.LENGTH_LONG).show();
            }
        });

        Button syncNowBtn = UiHelper.createOutlineButton(activity, "Đồng bộ / kiểm tra", UiHelper.COLOR_BLUE);
        syncNowBtn.setOnClickListener(v -> activity.syncHealthConnectNow());
        syncNowBtn.setEnabled(hcSupported); // Missing provider is diagnosed on tap, not a silent disabled button.
        grantHcBtn.setEnabled(hcSupported);

        hcCard.addView(UiHelper.createTwoColRow(activity, grantHcBtn, syncNowBtn));

        if (hc.isHuaweiHealthInstalled()) {
            Button openHuaweiBtn = UiHelper.createOutlineButton(activity, "Mở ứng dụng Huawei Health", UiHelper.COLOR_PRIMARY);
            openHuaweiBtn.setOnClickListener(v -> {
                try {
                    android.content.Intent launch = activity.getPackageManager().getLaunchIntentForPackage("com.huawei.health");
                    if (launch != null) activity.startActivity(launch);
                    else Toast.makeText(activity, "Không tìm thấy màn hình mở Huawei Health.", Toast.LENGTH_LONG).show();
                } catch (Exception ignored) { Toast.makeText(activity, "Không mở được Huawei Health.", Toast.LENGTH_LONG).show(); }
            });
            hcCard.addView(openHuaweiBtn);
        }
        root.addView(hcCard);

        // 4. Simulation / Alert Testing Card (Clean 2x2 grid)
        LinearLayout simCard = UiHelper.createCard(activity, UiHelper.COLOR_WARN_SOFT, UiHelper.COLOR_WARN_LINE);
        simCard.addView(UiHelper.createCardHeader(activity,
                "Mô phỏng kiểm thử cảnh báo",
                "Thử nghiệm",
                Color.parseColor("#FEF3C7"), UiHelper.COLOR_WARN));
        simCard.addView(UiHelper.createBodyText(activity,
                "Kiểm tra phân tích bằng dữ liệu giả. Không lưu dữ liệu, không gửi cảnh báo thật.",
                13, UiHelper.COLOR_MUTED));
        simCard.addView(UiHelper.createSpacer(activity, 6));

        Button simNormal = UiHelper.createOutlineButton(activity, "Ổn định\nHR 72 • SpO2 98%", UiHelper.COLOR_SUCCESS);
        simNormal.setTextSize(13);
        simNormal.setOnClickListener(v -> {
            HealthReading r = new HealthReading(System.currentTimeMillis(), 72, 98, 5200, 7.2, 124, 78, 16, 1650, "Mô phỏng (Huawei Watch Fit 4)");
            r.batteryPercent = 85;
            activity.showSimulation(r);
        });

        Button simHighHr = UiHelper.createOutlineButton(activity, "Tim nhanh đột ngột\n138 bpm • HA 165", UiHelper.COLOR_DANGER);
        simHighHr.setTextSize(13);
        simHighHr.setOnClickListener(v -> {
            HealthReading r = new HealthReading(System.currentTimeMillis(), 138, 95, 2400, 5.2, 165, 98, 24, 1300, "Mô phỏng (Huawei Watch Fit 4)");
            r.batteryPercent = 79;
            activity.showSimulation(r);
        });

        Button simLowSpo2 = UiHelper.createOutlineButton(activity, "Tụt oxy máu SpO2\n87% • HR 112", UiHelper.COLOR_DANGER);
        simLowSpo2.setTextSize(13);
        simLowSpo2.setOnClickListener(v -> {
            HealthReading r = new HealthReading(System.currentTimeMillis(), 112, 87, 1800, 5.0, 148, 92, 26, 1180, "Mô phỏng (Huawei Watch Fit 3)");
            r.batteryPercent = 74;
            activity.showSimulation(r);
        });

        Button simLowHr = UiHelper.createOutlineButton(activity, "Nhịp tim quá chậm\n44 bpm • HA 95", UiHelper.COLOR_DANGER);
        simLowHr.setTextSize(13);
        simLowHr.setOnClickListener(v -> {
            HealthReading r = new HealthReading(System.currentTimeMillis(), 44, 94, 1500, 6.0, 95, 58, 14, 1050, "Mô phỏng (BLE Watch)");
            r.batteryPercent = 80;
            activity.showSimulation(r);
        });

        simCard.addView(UiHelper.createTwoColRow(activity, simNormal, simHighHr));
        simCard.addView(UiHelper.createTwoColRow(activity, simLowSpo2, simLowHr));
        root.addView(simCard);

        scroll.addView(root);
        return scroll;
    }
}
