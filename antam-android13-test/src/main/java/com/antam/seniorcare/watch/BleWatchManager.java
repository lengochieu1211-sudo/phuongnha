package com.antam.seniorcare.watch;

import android.Manifest;
import android.annotation.SuppressLint;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothGatt;
import android.bluetooth.BluetoothGattCallback;
import android.bluetooth.BluetoothGattCharacteristic;
import android.bluetooth.BluetoothGattDescriptor;
import android.bluetooth.BluetoothGattService;
import android.bluetooth.BluetoothManager;
import android.bluetooth.BluetoothProfile;
import android.bluetooth.le.BluetoothLeScanner;
import android.bluetooth.le.ScanCallback;
import android.bluetooth.le.ScanResult;
import android.bluetooth.le.ScanSettings;
import android.content.Context;
import android.content.pm.PackageManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.ParcelUuid;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Queue;
import java.util.UUID;
import java.util.Set;
import java.util.LinkedHashSet;
import java.util.Collections;
import android.os.SystemClock;

/**
 * Hardened Bluetooth Low Energy (BLE GATT) smartwatch & medical sensor connector for Android 5-15.
 * Improvements for Android 12-15 (incl. Android 13 Xiaomi/Samsung/Huawei):
 * - Explicit BLUETOOTH_SCAN & BLUETOOTH_CONNECT runtime checks with clear diagnostics
 * - Lists BOTH already-connected GATT devices, paired devices, AND live BLE scan devices (including unnamed HR/SpO2 sensors)
 * - Uses active direct GATT connection (autoConnect=false) with 400ms retry on GATT_ERROR 133 and TRANSPORT_AUTO fallback
 * - Reports discovered GATT services clearly (with Huawei Watch Fit 3/4 Heart Rate Broadcast guidance if proprietary)
 */
public class BleWatchManager {

    public static final UUID UUID_HR_SERVICE       = UUID.fromString("0000180d-0000-1000-8000-00805f9b34fb");
    public static final UUID UUID_HR_MEASUREMENT   = UUID.fromString("00002a37-0000-1000-8000-00805f9b34fb");

    public static final UUID UUID_PLX_SERVICE      = UUID.fromString("00001822-0000-1000-8000-00805f9b34fb");
    public static final UUID UUID_PLX_SPOT_CHECK   = UUID.fromString("00002a5e-0000-1000-8000-00805f9b34fb");
    public static final UUID UUID_PLX_CONTINUOUS   = UUID.fromString("00002a5f-0000-1000-8000-00805f9b34fb");

    public static final UUID UUID_BATTERY_SERVICE  = UUID.fromString("0000180f-0000-1000-8000-00805f9b34fb");
    public static final UUID UUID_BATTERY_LEVEL    = UUID.fromString("00002a19-0000-1000-8000-00805f9b34fb");

    public static final UUID UUID_CCCD             = UUID.fromString("00002902-0000-1000-8000-00805f9b34fb");

    public static class ScannedDevice {
        public final String name;
        public final String address;
        public final int rssi;
        public final String brandHint;
        public final long seenAt;
        public final boolean connectable, bonded, connected;
        public final Set<UUID> services;
        public boolean liveAdvertisement(){return seenAt>0;}
        public boolean hasHr(){return services.contains(UUID_HR_SERVICE);}
        public String diagnostics(){
            if(!liveAdvertisement())return (connected?"GATT đang nối":"Đã ghép đôi")+" • chưa thấy quảng bá mới • RSSI —";
            StringBuilder b=new StringBuilder("Quảng bá trong lượt quét • "+rssi+" dBm");
            if(!connectable)b.append(" • không nhận kết nối");
            if(bonded)b.append(" • đã ghép");
            if(services.isEmpty())b.append(" • không công bố UUID");
            else{b.append(" • UUID: ");int n=0;for(UUID u:services){if(n++>0)b.append(", ");if(n>5){b.append("…");break;}String v=u.toString();b.append(v.endsWith("-0000-1000-8000-00805f9b34fb")?"0x"+v.substring(v.startsWith("0000")?4:0,8).toUpperCase(java.util.Locale.ROOT):v);}}
            return b.toString();
        }

        public ScannedDevice(String name, String address, int rssi, String brandHint, long seenAt, boolean connectable, boolean bonded, boolean connected, Set<UUID> services) {
            this.name = name;
            this.address = address;
            this.rssi = rssi;
            this.brandHint = brandHint;
            this.seenAt=seenAt;this.connectable=connectable;this.bonded=bonded;this.connected=connected;
            this.services=Collections.unmodifiableSet(new LinkedHashSet<>(services));
        }
    }

    public interface Listener {
        void onScanResults(List<ScannedDevice> devices);
        void onConnectionStateChanged(boolean connected, String deviceName, String statusMessage);
        void onVitalUpdate(int heartRate, int spo2, int batteryPct, String deviceName);
    }

    private final Context context;
    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private BluetoothManager bluetoothManager;
    private BluetoothAdapter adapter;
    private BluetoothLeScanner scanner;
    private volatile BluetoothGatt gatt;
    private volatile int generation;
    private volatile boolean liveLink;
    private boolean receivedVitals;
    private Listener listener;

    private final Map<String, ScannedDevice> foundDevices = new LinkedHashMap<>();
    private final Queue<Runnable> gattOps = new ArrayDeque<>();
    private boolean gattBusy = false;
    private boolean scanning = false;
    private long scanStartedNs;
    private String connectedDeviceName = "";
    private String targetMac = "";
    private int connectAttempt = 0;

    private final Runnable vitalTimeout = () -> {
        if (isConnected()) {
            receivedVitals = false;
            notifyStatus(true, connectedDeviceName, "BLE vẫn nối nhưng chưa nhận phép đo mới; kiểm tra đồng hồ.");
        }
    };

    private final Runnable stopScanRunnable = () -> {
        if (scanning) {
            stopScan();
            int count=0, hr=0; for(ScannedDevice d:foundDevices.values())if(d.liveAdvertisement()){count++;if(d.hasHr()&&d.connectable)hr++;}
            notifyStatus(isConnected(), connectedDeviceName,
                    count > 0
                            ? "Quét xong: " + count + " thiết bị quảng bá mới, " + hr + " luồng nhịp tim 0x180D có thể kết nối. Ưu tiên dòng 0x180D; ghép đôi không chứng minh có số đo."
                            : "Không thấy thiết bị BLE mới. Hãy bật Bluetooth, bật 'Phát nhịp tim (Heart Rate Broadcast)' trên đồng hồ rồi quét lại.");
        }
    };

    private final Runnable connectTimeoutRunnable = () -> {
        if (gatt != null && connectAttempt == 1) {
            // Retry with TRANSPORT_AUTO if TRANSPORT_LE timed out (common on dual-mode watches on Android 13)
            connectInternal(targetMac, connectedDeviceName, 2);
        } else if (gatt != null && connectAttempt >= 2) {
            notifyStatus(false, connectedDeviceName,
                    "Kết nối BLE tới " + connectedDeviceName + " quá thời gian. " +
                    "Nếu đồng hồ là Huawei Watch Fit 3/4 đang nối với Huawei Health, hãy bật 'Phát nhịp tim (Heart Rate Broadcast)' trên đồng hồ hoặc thử lại.");
            disconnect();
        }
    };

    public BleWatchManager(Context context) {
        this.context = context.getApplicationContext();
        this.bluetoothManager = (BluetoothManager) this.context.getSystemService(Context.BLUETOOTH_SERVICE);
        if (bluetoothManager != null) {
            this.adapter = bluetoothManager.getAdapter();
        }
    }

    public void setListener(Listener listener) {
        this.listener = listener;
    }

    public boolean isBluetoothEnabled() {
        try { return adapter != null && adapter.isEnabled(); } catch (SecurityException e) { return false; }
    }

    public boolean isConnected() {
        return gatt != null && liveLink;
    }

    public boolean hasScanAndConnectPermissions() {
        if (Build.VERSION.SDK_INT >= 31) {
            return context.checkSelfPermission(Manifest.permission.BLUETOOTH_SCAN) == PackageManager.PERMISSION_GRANTED
                    && context.checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED;
        }
        if (Build.VERSION.SDK_INT >= 23) {
            return context.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED;
        }
        return true;
    }

    public static String identifyWatchBrand(String name) {
        if (name == null) return "Thiết bị BLE";
        String n = name.toUpperCase();
        if (n.contains("WATCH FIT 4") || n.contains("FIT 4")) return "Huawei Watch Fit 4";
        if (n.contains("WATCH FIT 3") || n.contains("FIT 3")) return "Huawei Watch Fit 3";
        if (n.contains("HUAWEI") || n.contains("HONOR")) return "Đồng hồ Huawei / Honor";
        if (n.contains("GALAXY") || n.contains("SAMSUNG")) return "Samsung Galaxy Watch";
        if (n.contains("XIAOMI") || n.contains("REDMI") || n.contains("MI BAND")) return "Xiaomi / Redmi / Mi Band";
        if (n.contains("AMAZFIT") || n.contains("ZEPP")) return "Amazfit / Zepp";
        if (n.contains("GARMIN") || n.contains("FORERUNNER") || n.contains("VENU")) return "Garmin Watch";
        if (n.contains("POLAR") || n.contains("COROS") || n.contains("SUUNTO")) return "Đồng hồ / Đai nhịp tim thể thao";
        if (n.contains("OXI") || n.contains("SPO2") || n.contains("PULSE") || n.contains("BERRY") || n.contains("JUMPER")) {
            return "Máy đo SpO2 & Nhịp tim BLE";
        }
        return "Thiết bị Bluetooth BLE";
    }

    @SuppressLint("MissingPermission")
    public void startScan(long durationMs) {
        if (!isBluetoothEnabled()) {
            notifyStatus(false, "", "❌ Bluetooth đang tắt! Vui lòng bật Bluetooth trên điện thoại trước.");
            return;
        }
        if (!hasScanAndConnectPermissions()) {
            notifyStatus(false, "",
                    Build.VERSION.SDK_INT >= 31
                            ? "❌ Thiếu quyền 'Thiết bị ở gần' (BLUETOOTH_SCAN & BLUETOOTH_CONNECT) trên Android 12/13+. Hãy bấm Cấp quyền!"
                            : "❌ Android 6–11 cần cấp quyền Vị trí (GPS) để quét Bluetooth BLE.");
            return;
        }

        stopScan();
        foundDevices.clear();

        // 1. Include currently connected GATT devices (critical for watches already linked to companion apps!)
        try {
            if (bluetoothManager != null) {
                List<BluetoothDevice> connected = bluetoothManager.getConnectedDevices(BluetoothProfile.GATT);
                if (connected != null) {
                    for (BluetoothDevice d : connected) {
                        String name = d.getName();
                        if (name == null || name.trim().isEmpty()) name = "Thiết bị GATT đang nối";
                        foundDevices.put(d.getAddress(), new ScannedDevice(
                                name, d.getAddress(), Integer.MIN_VALUE, identifyWatchBrand(name), 0, false, d.getBondState()==BluetoothDevice.BOND_BONDED, true, Collections.emptySet()));
                    }
                }
            }
        } catch (SecurityException ignored) {}

        // 2. Include already paired Bluetooth devices
        try {
            if (adapter.getBondedDevices() != null) {
                for (BluetoothDevice d : adapter.getBondedDevices()) {
                    String name = d.getName();
                    if (name != null && !name.trim().isEmpty() && !foundDevices.containsKey(d.getAddress())) {
                        foundDevices.put(d.getAddress(), new ScannedDevice(
                                name, d.getAddress(), Integer.MIN_VALUE, identifyWatchBrand(name), 0, false, true, false, Collections.emptySet()));
                    }
                }
            }
        } catch (SecurityException ignored) {}
        emitScanResults();

        scanner = adapter.getBluetoothLeScanner();
        if (scanner == null) {
            notifyStatus(false, "", "Không thể khởi chạy bộ quét BLE (kiểm tra Bluetooth đã bật).");
            return;
        }

        try {
            ScanSettings settings = new ScanSettings.Builder()
                    .setScanMode(ScanSettings.SCAN_MODE_LOW_LATENCY)
                    .build();
            scanStartedNs=SystemClock.elapsedRealtimeNanos();
            scanning = true;
            notifyStatus(false, "", "🔍 Đang quét thiết bị Bluetooth BLE (12 giây)...");
            scanner.startScan(null, settings, scanCallback);
            mainHandler.postDelayed(stopScanRunnable, durationMs);
        } catch (SecurityException e) {
            scanning = false;
            notifyStatus(false, "", "❌ Chưa có quyền quét Bluetooth (Thiết bị ở gần).");
        } catch (Exception e) {
            scanning = false;
            notifyStatus(false, "", "❌ Lỗi khởi chạy quét BLE: " + e.getMessage());
        }
    }

    @SuppressLint("MissingPermission")
    public void stopScan() {
        mainHandler.removeCallbacks(stopScanRunnable);
        if (scanning && scanner != null) {
            try {
                scanner.stopScan(scanCallback);
            } catch (Exception ignored) {}
        }
        scanning = false;
    }

    private final ScanCallback scanCallback = new ScanCallback() {
        @SuppressLint("MissingPermission")
        @Override
        public void onScanResult(int callbackType, ScanResult result) {
            if (!scanning || result == null || result.getDevice() == null || result.getTimestampNanos()<scanStartedNs) return;
            BluetoothDevice dev = result.getDevice();
            String name = null;
            try { name = dev.getName(); } catch (SecurityException ignored) {}
            Set<UUID> observed = new LinkedHashSet<>();
            if (result.getScanRecord() != null) {
                if (result.getScanRecord().getDeviceName()!=null && !result.getScanRecord().getDeviceName().isEmpty()) name=result.getScanRecord().getDeviceName();
                observed.addAll(BleAdvertisement.decode(result.getScanRecord().getBytes()));
                List<ParcelUuid> uuids = result.getScanRecord().getServiceUuids();
                if (uuids != null) {
                    for (ParcelUuid pu : uuids) {
                        UUID u = pu.getUuid();
                        observed.add(u);
                    }
                }
            }
            String addr = dev.getAddress();
            ScannedDevice previous=foundDevices.get(addr);
            // UUIDs from any packet received during this scan, never from a bonded cache.
            if(previous!=null&&previous.liveAdvertisement())observed.addAll(previous.services);
            boolean hasHr=observed.contains(UUID_HR_SERVICE),hasPlx=observed.contains(UUID_PLX_SERVICE);
            if(name==null||name.trim().isEmpty()) {
                if(!hasHr&&!hasPlx)return;
                name=hasHr?"Cảm biến nhịp tim BLE":"Cảm biến SpO2 BLE";
            }
            String hint=hasHr?"Quảng bá nhịp tim 0x180D":hasPlx?"Quảng bá SpO2 0x1822":identifyWatchBrand(name);
            boolean canConnect=Build.VERSION.SDK_INT<26||result.isConnectable();
            boolean bonded=previous!=null&&previous.bonded;
            try {bonded|=dev.getBondState()==BluetoothDevice.BOND_BONDED;}catch(SecurityException ignored){}
            foundDevices.put(addr,new ScannedDevice(name,addr,result.getRssi(),hint,Math.max(1,result.getTimestampNanos()/1000000),canConnect,bonded,previous!=null&&previous.connected,observed));
            emitScanResults();
        }

        @Override
        public void onScanFailed(int errorCode) {
            scanning = false;
            mainHandler.removeCallbacks(stopScanRunnable);
            notifyStatus(false, "", "❌ Quét BLE thất bại (mã lỗi " + errorCode + "). Hãy tắt/bật lại Bluetooth rồi thử lại.");
        }
    };

    private boolean scanResultsPending;
    private final Runnable emitScanResultsRunnable=()-> {
        scanResultsPending=false;
        if (listener == null) return;
        List<ScannedDevice> copy = new ArrayList<>(foundDevices.values());
        Collections.sort(copy,(a,b)->{
            int p=Integer.compare(BleAdvertisement.priority(b.liveAdvertisement(),b.connectable,b.services),BleAdvertisement.priority(a.liveAdvertisement(),a.connectable,a.services));
            return p!=0?p:Integer.compare(b.rssi,a.rssi);
        });
        if (listener != null) listener.onScanResults(copy);
    };
    private void emitScanResults() {
        if(!scanResultsPending){scanResultsPending=true;mainHandler.postDelayed(emitScanResultsRunnable,250L);}
    }

    @SuppressLint("MissingPermission")
    public void connect(String macAddress, String fallbackName) {
        if (!isBluetoothEnabled()) {
            notifyStatus(false, "", "❌ Bluetooth chưa bật.");
            return;
        }
        if (!hasScanAndConnectPermissions()) {
            notifyStatus(false, "", "❌ Chưa có quyền kết nối Bluetooth (Thiết bị ở gần).");
            return;
        }
        stopScan();
        disconnect();
        targetMac = macAddress;
        int attemptGeneration = generation;
        // Wait 250ms after stopScan before connectGatt to prevent Android 13 GATT_ERROR 133!
        mainHandler.postDelayed(() -> { if (generation == attemptGeneration) connectInternal(macAddress, fallbackName, 1); }, 250L);
    }

    @SuppressLint("MissingPermission")
    private void connectInternal(String macAddress, String fallbackName, int attempt) {
        disconnect();
        targetMac = macAddress;
        connectAttempt = attempt;
        try {
            BluetoothDevice device = adapter.getRemoteDevice(macAddress);
            String name = null;
            try { name = device.getName(); } catch (SecurityException ignored) {}
            connectedDeviceName = (name != null && !name.isEmpty()) ? name : fallbackName;
            notifyStatus(false, connectedDeviceName,
                    attempt == 1
                            ? "⏳ Đang kết nối BLE trực tiếp tới " + connectedDeviceName + "..."
                            : "⏳ Đang thử lại kết nối chế độ tương thích tới " + connectedDeviceName + "...");
            mainHandler.postDelayed(connectTimeoutRunnable, 10000L);

            // CRITICAL FIX: autoConnect = false for fast active connection on Android 12/13/14!
            if (Build.VERSION.SDK_INT >= 23 && attempt == 1) {
                gatt = device.connectGatt(context, false, gattCallback, BluetoothDevice.TRANSPORT_LE);
            } else {
                gatt = device.connectGatt(context, false, gattCallback);
            }
        } catch (Exception e) {
            disconnect();
            mainHandler.removeCallbacks(connectTimeoutRunnable);
            notifyStatus(false, "", "❌ Lỗi kết nối BLE: " + e.getMessage());
        }
    }

    @SuppressLint("MissingPermission")
    public void disconnect() {
        generation++; liveLink = false; receivedVitals = false; connectAttempt = 0;
        mainHandler.removeCallbacks(vitalTimeout);
        stopScan();
        mainHandler.removeCallbacks(gattWatchdog);
        mainHandler.removeCallbacks(connectTimeoutRunnable);
        synchronized (gattOps) {
            gattOps.clear();
            gattBusy = false;
        }
        BluetoothGatt old = gatt;
        gatt = null;
        if (old != null) {
            try { old.disconnect(); } catch (Exception ignored) {}
            try { old.close(); } catch (Exception ignored) {}
        }
        connectedDeviceName = "";
    }

    private final Runnable gattWatchdog = this::opComplete;

    private void enqueueOp(Runnable op) {
        synchronized (gattOps) {
            gattOps.add(op);
            if (!gattBusy) {
                runNextOp();
            }
        }
    }

    private void opComplete() {
        mainHandler.removeCallbacks(gattWatchdog);
        synchronized (gattOps) {
            gattBusy = false;
            runNextOp();
        }
    }

    private void runNextOp() {
        Runnable next = gattOps.poll();
        if (next != null) {
            gattBusy = true;
            mainHandler.postDelayed(gattWatchdog, 3000L);
            try {
                next.run();
            } catch (Exception e) {
                opComplete();
            }
        }
    }

    private final BluetoothGattCallback gattCallback = new BluetoothGattCallback() {
        @SuppressLint("MissingPermission")
        @Override
        public void onConnectionStateChange(BluetoothGatt g, int status, int newState) {
            if (g != gatt) return;
            mainHandler.removeCallbacks(connectTimeoutRunnable);
            if (status != BluetoothGatt.GATT_SUCCESS && newState == BluetoothProfile.STATE_DISCONNECTED) {
                // Classic Android 13 GATT_ERROR (133) -> retry once automatically after 400ms with TRANSPORT_AUTO
                if (connectAttempt == 1 && !targetMac.isEmpty()) {
                    final String mac = targetMac;
                    final String name = connectedDeviceName;
                    disconnect();
                    int retryGeneration = generation;
                    mainHandler.postDelayed(() -> { if (generation == retryGeneration) connectInternal(mac, name, 2); }, 450L);
                    return;
                }
                notifyStatus(false, connectedDeviceName,
                        "❌ Không thể kết nối GATT tới " + connectedDeviceName + " (mã " + status + "). " +
                        "Với Huawei Watch Fit 3/4, đồng hồ cần bật 'Phát nhịp tim (Heart Rate Broadcast)' nếu menu Cài đặt của đồng hồ hỗ trợ.");
                disconnect();
                return;
            }

            if (newState == BluetoothProfile.STATE_CONNECTED && status == BluetoothGatt.GATT_SUCCESS) {
                liveLink = true;
                connectAttempt = 0;
                notifyStatus(true, connectedDeviceName, "✅ Đã kết nối BLE: " + connectedDeviceName + ". Đang đọc cảm biến nhịp tim / SpO2...");
                mainHandler.postDelayed(() -> {
                    if (g != gatt) return;
                    try { if (!g.discoverServices()) notifyStatus(true, connectedDeviceName, "BLE đã nối nhưng chưa đọc được dịch vụ."); } catch (Exception e) { notifyStatus(true, connectedDeviceName, "Không đọc được dịch vụ BLE."); }
                }, 300L);
            } else if (newState == BluetoothProfile.STATE_DISCONNECTED) {
                notifyStatus(false, connectedDeviceName, "Đã ngắt kết nối BLE (" + connectedDeviceName + ").");
                disconnect();
            }
        }

        @SuppressLint("MissingPermission")
        @Override
        public void onServicesDiscovered(BluetoothGatt g, int status) {
            if (g != gatt) return;
            if (status != BluetoothGatt.GATT_SUCCESS) {
                notifyStatus(true, connectedDeviceName, "Kết nối BLE thành công nhưng không đọc được dịch vụ GATT (mã " + status + ").");
                return;
            }
            boolean hasHr = false;
            boolean hasPlx = false;

            BluetoothGattService hrSvc = g.getService(UUID_HR_SERVICE);
            if (hrSvc != null) {
                BluetoothGattCharacteristic hrChar = hrSvc.getCharacteristic(UUID_HR_MEASUREMENT);
                if (hrChar != null) {
                    hasHr = true;
                    enqueueOp(() -> enableNotify(g, hrChar, false));
                }
            }

            BluetoothGattService plxSvc = g.getService(UUID_PLX_SERVICE);
            if (plxSvc != null) {
                BluetoothGattCharacteristic plxCont = plxSvc.getCharacteristic(UUID_PLX_CONTINUOUS);
                if (plxCont != null) {
                    hasPlx = true;
                    enqueueOp(() -> enableNotify(g, plxCont, false));
                }
                BluetoothGattCharacteristic plxSpot = plxSvc.getCharacteristic(UUID_PLX_SPOT_CHECK);
                if (plxSpot != null) {
                    hasPlx = true;
                    enqueueOp(() -> enableNotify(g, plxSpot, true));
                }
            }

            BluetoothGattService batSvc = g.getService(UUID_BATTERY_SERVICE);
            if (batSvc != null) {
                BluetoothGattCharacteristic batChar = batSvc.getCharacteristic(UUID_BATTERY_LEVEL);
                if (batChar != null) {
                    enqueueOp(() -> {
                        if (!g.readCharacteristic(batChar)) {
                            opComplete();
                        }
                    });
                }
            }

            if (hasHr || hasPlx) {
                String found = (hasHr ? "Nhịp tim (0x180D) " : "") + (hasPlx ? "SpO2 (0x1822)" : "");
                notifyStatus(true, connectedDeviceName, "Đã tìm thấy dịch vụ trên " + connectedDeviceName + ": " + found.trim() + ". Đang chờ phép đo.");
                mainHandler.removeCallbacks(vitalTimeout);
                mainHandler.postDelayed(vitalTimeout, 120_000L);
            } else {
                int svcCount = g.getServices() != null ? g.getServices().size() : 0;
                notifyStatus(true, connectedDeviceName,
                        "⚠️ Đã kết nối " + connectedDeviceName + " (" + svcCount + " dịch vụ GATT), chưa tìm thấy dịch vụ Nhịp tim BLE (0x180D).\n" +
                        "👉 Với Huawei Watch Fit 3/4: bật Cài đặt → Phát dữ liệu nhịp tim nếu có. Ngắt kết nối trong An Tâm rồi quét mới và chọn dòng quảng bá 0x180D. Nếu vẫn không thấy, cần Huawei Health Kit được cấp quyền hoặc nguồn Health Connect thực sự chia sẻ dữ liệu.");
            }
        }

        @Override
        public void onDescriptorWrite(BluetoothGatt g, BluetoothGattDescriptor descriptor, int status) {
            if (g != gatt) return;
            opComplete();
        }

        @Override
        public void onCharacteristicRead(BluetoothGatt g, BluetoothGattCharacteristic c, int status) {
            if (g != gatt) return;
            if (status == BluetoothGatt.GATT_SUCCESS && c.getValue() != null) {
                handleCharacteristicData(c.getUuid(), c.getValue());
            }
            opComplete();
        }

        @Override
        public void onCharacteristicRead(BluetoothGatt g, BluetoothGattCharacteristic c, byte[] value, int status) {
            if (g != gatt) return;
            if (status == BluetoothGatt.GATT_SUCCESS && value != null) {
                handleCharacteristicData(c.getUuid(), value);
            }
            opComplete();
        }

        @Override
        public void onCharacteristicChanged(BluetoothGatt g, BluetoothGattCharacteristic c) {
            if (g != gatt) return;
            if (c.getValue() != null) {
                handleCharacteristicData(c.getUuid(), c.getValue());
            }
        }

        @Override
        public void onCharacteristicChanged(BluetoothGatt g, BluetoothGattCharacteristic c, byte[] value) {
            if (g != gatt) return;
            if (value != null) {
                handleCharacteristicData(c.getUuid(), value);
            }
        }
    };

    @SuppressLint("MissingPermission")
    private void enableNotify(BluetoothGatt g, BluetoothGattCharacteristic ch, boolean indication) {
        if (g != gatt || !g.setCharacteristicNotification(ch, true)) { opComplete(); return; }
        BluetoothGattDescriptor desc = ch.getDescriptor(UUID_CCCD);
        if (desc == null) {
            opComplete();
            return;
        }
        byte[] val = indication ? BluetoothGattDescriptor.ENABLE_INDICATION_VALUE
                                : BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE;
        if (Build.VERSION.SDK_INT >= 33) {
            int res = g.writeDescriptor(desc, val);
            if (res != android.bluetooth.BluetoothStatusCodes.SUCCESS) {
                opComplete();
            }
        } else {
            desc.setValue(val);
            if (!g.writeDescriptor(desc)) {
                opComplete();
            }
        }
    }

    private void handleCharacteristicData(UUID uuid, byte[] data) {
        if (data == null || data.length == 0) return;

        if (UUID_HR_MEASUREMENT.equals(uuid)) {
            int hr = parseHeartRateMeasurement(data);
            if (hr > 20 && hr < 240) {
                emitVital(hr, 0, -1);
            }
        } else if (UUID_PLX_CONTINUOUS.equals(uuid) || UUID_PLX_SPOT_CHECK.equals(uuid)) {
            int[] plx = parsePulseOximeter(data);
            if (plx != null && (plx[0] > 50 || plx[1] > 20)) {
                emitVital(plx[1], plx[0], -1);
            }
        } else if (UUID_BATTERY_LEVEL.equals(uuid)) {
            int bat = data[0] & 0xFF;
            if (bat >= 0 && bat <= 100) {
                emitVital(0, 0, bat);
            }
        }
    }

    private void emitVital(int hr, int spo2, int bat) {
        if (listener == null) return;
        final String name = connectedDeviceName;
        final int sampleGeneration = generation;
        mainHandler.post(() -> {
            if (listener != null && generation == sampleGeneration && isConnected()) {
                if (hr > 0 || spo2 > 0) {
                    if (!receivedVitals) listener.onConnectionStateChanged(true, name, "Đã nhận phép đo BLE từ " + name);
                    receivedVitals = true;
                    mainHandler.removeCallbacks(vitalTimeout);
                    mainHandler.postDelayed(vitalTimeout, 120_000L);
                }
                listener.onVitalUpdate(hr, spo2, bat, name);
            }
        });
    }

    private void notifyStatus(boolean connected, String name, String msg) {
        if (listener == null) return;
        mainHandler.post(() -> {
            if (listener != null) listener.onConnectionStateChanged(connected, name, msg);
        });
    }

    // ==================== STANDARD GATT BINARY PARSERS (UNIT-TESTED) ====================

    public static int parseHeartRateMeasurement(byte[] data) {
        if (data == null || data.length < 2) return 0;
        int flags = data[0] & 0xFF;
        boolean is16Bit = (flags & 0x01) != 0;
        if (is16Bit) {
            if (data.length < 3) return 0;
            return (data[1] & 0xFF) | ((data[2] & 0xFF) << 8);
        } else {
            return data[1] & 0xFF;
        }
    }

    public static int[] parsePulseOximeter(byte[] data) {
        if (data == null || data.length < 5) return null;
        double spo2 = decodeSFloat(data[1], data[2]);
        double pr = decodeSFloat(data[3], data[4]);
        int spo2Int = (Double.isNaN(spo2) || spo2 < 50 || spo2 > 100) ? 0 : (int) Math.round(spo2);
        int prInt = (Double.isNaN(pr) || pr < 25 || pr > 240) ? 0 : (int) Math.round(pr);
        return new int[]{spo2Int, prInt};
    }

    public static double decodeSFloat(byte b0, byte b1) {
        int raw = (b0 & 0xFF) | ((b1 & 0xFF) << 8);
        int mantissa = raw & 0x0FFF;
        if (mantissa == 0x07FF || mantissa == 0x0800 || mantissa == 0x07FE || mantissa == 0x0801 || mantissa == 0x0802) {
            return Double.NaN;
        }
        if ((mantissa & 0x0800) != 0) {
            mantissa = mantissa - 0x1000;
        }
        int exponent = (raw >> 12) & 0x0F;
        if ((exponent & 0x08) != 0) {
            exponent = exponent - 0x10;
        }
        return mantissa * Math.pow(10, exponent);
    }
}
