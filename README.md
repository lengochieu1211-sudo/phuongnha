# SysPulse Monitor 1.4.19 TEST — Compact update only

System tools stage: session-only power timer (relative or local time), warning before due, user cancel, normal Windows shutdown/restart only after explicit confirmation, no forced shutdown or persistent privileged task. App review ranks CPU and RAM independently; close/hung app actions require selection, confirmation, same owner/session, exact process start time and noncritical non-Windows executable; never a process tree/background or system process. Offline workload advice distinguishes BIOS release from manufacture, preliminary Windows requirements from verified compatibility. Eco background UI interval, 3s process/15s partition scans, minimized UI paint suppression, long uptime only with symptoms, sensor-process self-load advisory. Cloud AI provider/chat/control extensions are not yet implemented.

2027-01-01 candidate: HP CMI and Dell Command Monitor read-only RPM fallbacks (only documented numeric sensors; no EC/firmware writes); generic Windows fan presence inventory and model-aware vendor guidance for all PC/laptop families; GPU-vs-system fan distinction; unified first-stage temperature observation with one alert per episode and rearm after sustained recovery; critical health and conservative SMART matching; driver offers mapped only by unique hardware/compatible ID. Physical HP 87FE RPM is not yet verified. Sources: https://h20331.www2.hp.com/hpsub/downloads/cmi_whitepaper.pdf ; https://github.com/LibreHardwareMonitor/LibreHardwareMonitor ; https://github.com/Rem0o/FanControl.Releases ; https://www.almico.com/speedfan.php .

This update excludes the 137 MB R2 voice ZIP but includes its exact verified manifest and SHA, existing PawnIO bundle, all 1.4.15 fixes and standard-user UAC flow. It is not a fresh full installation. Use the current full setup for new installs before this update; use a full same-or-newer build if R2 is needed after update. No downgrade, no runtime download, no automatic voice selection or mute changes. Existing R1/Windows modes remain usable; existing R2 is verified before playback. If R2 is absent or corrupt, the compact update cannot reconstruct it. Existing voice files are never overwritten or deleted. The Setup requires the registered prior SysPulse TEST and updates that exact path; new-user startup/elevation remains OFF. Portable Compact is intended for existing settings/cache.

Build default compact: build.sh (build-time official asset checks still run). Full same-version source build: pass MSBuild -p:CompactVoiceUpdate=false and NSIS /DFULL_SETUP explicitly; not a compact package. Do not distribute a mislabeled full build.

# SysPulse Monitor (Native Windows 10 / 11 — Không dùng WebView)

Phần mềm giám sát phần cứng & cảm biến hệ thống thuần Native Win32 / .NET 8 (WinForms + GDI+), **hoàn toàn không sử dụng WebView / Electron / Chromium**, tương thích Windows 10 & Windows 11 (64-bit).

## Tính năng chính

- **Giao diện chính kết hợp CPU-Z & HWMonitor**:
  - **Tổng quan (Overview)**: Thẻ thông số trực quan & 4 biểu đồ thời gian thực (Nhiệt độ CPU, Tải CPU, Nhiệt độ GPU, Nhiệt độ ổ cứng HDD/SSD).
  - **CPU (CPU-Z)**: Tên, socket, số nhân/luồng, cache L2/L3, ảo hóa, nhiệt độ package, xung nhịp, công suất (W), điện áp lõi (Vcore) và bảng nhiệt độ/xung/tải từng nhân.
  - **Mainboard & RAM**: Bo mạch chủ, BIOS, hệ điều hành, uptime và chi tiết từng thanh RAM (Khe cắm, Hãng, DDR3/DDR4/DDR5, Bus MHz, Điện áp, Part Number).
  - **GPU & Ổ cứng (HDD / SSD / NVMe)**: Nhiệt độ GPU/Hotspot, tải, xung nhịp, VRAM, quạt, driver; danh sách ổ cứng kèm **nhiệt độ ổ cứng**, **sức khỏe SMART (%)**, TBW, tốc độ đọc/ghi (MB/s) và dung lượng phân vùng (`C:`, `D:`...).
  - **Pin & Độ chai pin (Battery Wear Diagnostics)**: Đọc trực tiếp qua Windows Kernel IOCTL (`IOCTL_BATTERY_QUERY_INFORMATION`) + `LibreHardwareMonitorLib` + WMI — hiển thị đồng hồ trực quan **Độ chai pin (%)**, **Sức khỏe pin (%)**, Dung lượng thiết kế vs Dung lượng sạc đầy thực tế (mWh), Số chu kỳ sạc (Cycle Count), Điện áp, Công suất sạc/xả (W) và đánh giá tình trạng pin.
  - **Tất cả cảm biến (HWMonitor)**: Bảng toàn bộ cảm biến (`Hiện tại | Min | Max`), tìm kiếm tức thì, nút Reset Min/Max và xuất báo cáo `.txt` / `.json`.
- **Hiển thị nổi (Floating Always-on-Top Overlay)**:
  - Kéo thả tự do, hít cạnh màn hình, ghi nhớ vị trí.
  - Chọn bố cục **Thanh ngang gọn** hoặc **Thẻ dọc**, chỉnh độ trong suốt (30%–100%), cỡ chữ, khóa vị trí, chế độ xuyên chuột (Click-through), tự ẩn khi chơi game/xem phim toàn màn hình.
- **Hiển thị trên thanh Taskbar (Windows 10 & Windows 11)**:
  - Tự nhận diện vị trí thanh Taskbar (`Shell_TrayWnd` / `TrayNotifyWnd`), chọn neo cạnh khay hệ thống (phải) hoặc góc trái Taskbar (đẹp trên Win 11 căn giữa) hoặc chỉnh offset X.
  - Tự khớp giao diện Sáng / Tối của Taskbar Windows, chế độ 1 dòng hoặc 2 dòng gọn, tự ẩn khi mở ứng dụng toàn màn hình.
- **Biểu tượng số trực tiếp trên Khay hệ thống (System Tray)**:
  - Tùy chọn hiển thị icon số nhiệt độ CPU, GPU, HDD/SSD và Độ chai pin (%) trực tiếp trên khay hệ thống.
- **Tùy chọn hiển thị độc lập**:
  - Bật/tắt từng chỉ số riêng biệt cho Cửa sổ nổi và Taskbar: Nhiệt độ CPU, Tải CPU, Xung nhịp, Công suất, Nhiệt độ GPU, Tải GPU, RAM, Nhiệt độ HDD/SSD (hoặc liệt kê từng ổ), Pin %, Độ chai pin %, Tốc độ mạng (↓/↑), Quạt RPM.
  - Chuyển đổi °C / °F, Tiếng Việt / English, ngưỡng cảnh báo nhiệt độ, khởi động cùng Windows tùy chọn; UI mở ở quyền thường, đọc cảm biến nâng quyền riêng khi người dùng chọn.

## TEST 1.4.19
- Pulse audit: only exact explicit commands trigger actions; question/negation never auto-executes. Fixed on/off, target theme, CSV start/stop. Driver status, missing and stale telemetry are honest; fan status distinguishes no exposed fan, exposed-but-no-RPM, and measured RPM (including zero). Recheck newly available PawnIO even if CPU temperature already reads but fan RPM is absent. Mic requires matching offline Windows recognizer; recognized text is placed in the composer for review, never automatically sent. Voice R2 included in the full build; compact update reuses existing packs; existing voice selections/caches remain unchanged.
- Pulse: Unicode multiline, IME composition guard, copy menu, aligned input/mic/send, exact language commands; responsive conversation and diagnostics.
- Recursively enumerate nested hardware sensors, preserve owner; legitimate zero RPM distinct from unavailable. Physical CPU/fan depends on driver and hardware.
- Taskbar reads shell accessibility bounds asynchronously, places metrics only in a verified gap, otherwise temporarily hides; no shell modification, no guessed icon area. Floating bar hides over the active main window.
- Native grids refresh explicit row/cell/template colors across light/dark Glass, navigation radius 6.
- Recheck sensor session when official PawnIO becomes available; no automatic driver installation or security bypass. GPU temperature labels and finite RPM checked.
- Cả Setup và Portable tích hợp nguyên bộ cài **PawnIO 2.2.0** (không cần tải riêng khi dùng). Trong SysPulse, chọn **CPU → Driver PawnIO - Cài ngoại tuyến**. Mặc định không cài; chỉ chạy khi người dùng xác nhận và chấp thuận Windows UAC. Giữ nguyên PawnIO dùng chung đã có, không gỡ khi gỡ SysPulse, không cài bản unrestricted. Nếu yêu cầu restart, lưu công việc và tự khởi động lại. Không đảm bảo mọi CPU/quạt đều xuất dữ liệu.
- Nguồn: [PawnIO official](https://pawnio.eu/), [upstream release 2.2.0](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0). Bản gốc `PawnIO_setup.exe` phân phối nguyên trạng theo tuyên bố trong bộ cài “This installer can be redistributed unmodified.” SHA-256 `1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032` (3,410,960 bytes); script fetch-pawnio.py tải và kiểm tra khi build, Windows CI yêu cầu Authenticode Valid, app kiểm tra hash nhúng và hash file trước khi chạy. Không tải lúc sử dụng. CI không cài driver.

- Native rounded input outlines, expandable/collapsible Settings section headers, simpler CPU label, visible unavailable fan state.
- On-demand driver inventory and Windows Update driver search, read-only licensing status for Windows and Office; no driver install or activation action. KMS is not proof of cracking.
- Bundled Voice R2: offline Vietnamese Piper 1.9.3 / retrained VAIS1000, included only in full Setup/Portable resources; the compact update retains manifest verification without the ZIP. New settings default to R2; explicit existing Windows/R1 settings remain unchanged. No microphone or automatic speaking preference changes. Select Pulse → Vietnamese speech engine → Bundled R2 to use it. No runtime download; prepare local files automatically when selected. Existing R1 data not overwritten. Voice pack increases EXE size.


Nhánh thử nghiệm; thư mục cấu hình/nhắc nhở và log riêng SysPulseMonitor-TEST. Thoát bản đang chạy trước khi mở TEST (giữ mutex phần cứng chung). CI xuất Portable và bộ cài TEST, giữ dữ liệu riêng và không thay PROD. Bộ cài chạy quyền Admin nhưng không tự mở UI nâng quyền. Mở ứng dụng bình thường từ Start Menu; bấm trạng thái để xin quyền tiến trình đọc cảm biến riêng. Khởi động cùng Windows tùy chọn mặc định tắt; giọng Việt cục bộ tải riêng. PawnIO có sẵn trong gói nhưng chỉ cài từ trang CPU sau xác nhận của người dùng.

## File cài đặt & chạy trên Windows 10 / 11

Trong thư mục `dist/`:
1. **`SysPulseMonitor-Setup-1.4.19-win-x64.exe`** — Bộ cài đặt chuẩn cho Windows 10 / 11 (tự chứa toàn bộ runtime, không cần cài thêm .NET, có tùy chọn tạo shortcut Desktop, khởi động cùng Windows và trình gỡ cài đặt chuẩn).
2. **`SysPulseMonitor-Portable-1.4.19-win-x64.exe`** — Bản chạy ngay không cần cài đặt (1 file `.exe` duy nhất).

## Tự biên dịch lại

```bash
./build.sh
```


### Integrated Vietnamese voice R2 provenance
Piper 1.9.3 GPL-3.0 separate process; official wheel from PyPI, source https://github.com/OHF-Voice/piper1-gpl/tree/1b1c60ceee4f1c861f1159aaae03d05050c2999c. Retrained VAIS1000 medium from official model repo revision e929968c3761f1c281875787685a745863db838d (MIT; CC BY4.0 VAIS1000 and Hi-Fi TTS datasets). App-local Python runtime and pinned dependency wheels; retained notices and upstream lock in the extracted voice directory. Source build retrieves verified originals; runtime does not fetch anything. Existing voice mode remains explicit. No real-device microphone/audio or sensor verification in CI.

### Battery power / charge-limit guidance
AC charging, AC not charging, on battery, unknown status are distinguished using Windows power flags (or valid battery IOCTL status). A configured SysPulse target is an advisory only; no hardware charge control, forced unplug or BIOS/EC write. If supported by the machine, enable OEM Smart Charging or battery conservation settings using official documentation. 0 W or AC not charging does not prove a configured limit.

### Remembered sensor access
Default OFF. When enabled, the next launch of this installed Program Files app may request sensor worker access once, only while its main window is foreground and initialization has completed. Windows UAC still requires a user's explicit confirmation. No automatic retry on cancellation/disconnect; click status to retry. Portable/custom install paths require manual elevation. Startup is current-user Run only; the installer retires the exact prior SysPulse elevated startup task, and only a previously saved user startup opt-in is migrated. No creation of persistent elevated tasks or services.

Full Setup variant (not this compact update) first normal foreground launch prepares included R2 offline in background regardless of prior voice choice; does not switch voice, enable speech, or play sound. Existing R1 remains untouched. Portable prepares only when R2 is selected. Settings exposes preparation/verification status. Installed and portable selftest runs the same preparation function without playback.

OEM references: Dell Command Monitor DCIM_NumericSensor (https://www.dell.com/support/manuals/en-us/command-monitor/dcm_rg_10.9/dcimnumericsensor?guid=guid-73240455-4440-463b-a011-b1c2e450053d&lang=en-us); Lenovo support fan diagnostics (https://pcsupport.lenovo.com/us/en/solutions/ht077046); ASUS Fan Xpert (https://www.asus.com/global/support/faq/1050426/); Acer NitroSense (https://community.acer.com/en/en/kb/articles/16481). These OEM tools do not imply a public live RPM API for every model. No automatic OEM driver/service installation.

### Pulse AI nâng cao (1.4.19 TEST)
Pulse vẫn mặc định xử lý cục bộ. Nút **AI** trên đầu bảng chat mở cuộc trò chuyện AI đám mây riêng, không gửi dữ liệu phần cứng/ảnh/chương trình tự động. Chọn OpenAI, Gemini, Claude hoặc Groq; nhập khóa của đúng nhà cung cấp; bấm **Tải model** (danh mục theo khóa, phân trang; Gemini lọc generateContent); chọn model hỗ trợ chat; bấm **Lưu API** nếu muốn giữ khóa bằng DPAPI theo Windows user. Mỗi lần gửi có xác nhận nội dung và số lượt ngữ cảnh, API có thể tính phí. Không có tự chuyển provider, chạy lệnh hay gửi telemetry. Nút Dừng hủy yêu cầu phía máy khách, không bảo đảm hủy phí của provider. Model hiện trong danh mục không đồng nghĩa tài khoản có quyền gọi mọi API. Không lưu lịch sử chat lên đĩa.
Tài liệu API: https://developers.openai.com/api/reference/resources/models/methods/list ; https://ai.google.dev/api/models ; https://platform.claude.com/docs/en/api/models/list ; https://console.groq.com/docs/api-reference .

### Pulse — thông số và thao tác cục bộ (1.4.20 TEST)
Nút Thêm thông số máy chỉ xem trước và chèn số liệu đo mới (không tên máy, serial, địa chỉ mạng, đường dẫn, ứng dụng) vào bản nháp khi người dùng đồng ý. Vẫn phải xác nhận Gửi AI riêng. Nút Thao tác cục bộ mở công cụ đã duyệt qua lệnh đúng (mở CPU, mở cảm biến, mở kiểm tra máy, mở tùy chọn, mở tác vụ, mở tư vấn cấu hình, mở hẹn giờ), hoặc chọn từ danh sách; xem trước và xác nhận. Chỉ mở màn hình, không thực thi đầu ra AI, không tự tắt máy, dừng tiến trình, cài driver, đổi cài đặt hay điều khiển chuột/phím. Hành động thật tiếp tục yêu cầu xác nhận ở công cụ tương ứng. Chat cloud hiện tại đóng khi mở công cụ và không lưu lịch sử, được thông báo trước.

### SysPulse Connect — 1.4.21 TEST
Cài đặt chung → SysPulse Connect · LAN. Bên nhận chọn địa chỉ IPv4 mạng riêng và bắt đầu nhận; sao chép mã ghép phiên dùng một lần qua kênh tin cậy tới bên gửi. Bên gửi dán mã, chọn một file tối đa 2 GiB, xác nhận. Bên nhận xem tên/dung lượng, xác nhận và tự chọn đường dẫn lưu; không ghi đè. Ghép phiên 5 phút, TLS 1.2/1.3 và SHA-256 chứng chỉ tự tạo tạm thời xác minh đúng fingerprint từ mã, token 128-bit ngẫu nhiên chỉ trong TLS, xác minh toàn bộ file trước khi đổi tên. Không mở listener lúc khởi động, không relay, không tự sửa firewall, không chạy file nhận. Hủy/xóa temp chưa hoàn tất. Chính sách mạng Windows có thể cần cho phép mạng riêng. Không có tự nhận diện/QR/APK/web ở bản này; protocol cố định để phát triển tiếp. CI kiểm thử TLS trên loopback, chưa thử hai máy qua Wi-Fi.

Windows Schannel session compatibility: the self-signed certificate is generated per receive session; Windows imports its password-protected PFX into a non-persistent current-user key container without adding it to trust stores. Dispose on session end. No private-key file is exported by the app; operating-system-managed temporary key storage may be used. See https://github.com/dotnet/docs/blob/main/docs/core/extensions/sslstream-troubleshooting.md and https://github.com/dotnet/runtime/issues/103101.

### SysPulse Connect 1.4.22 TEST — khám phá và QR
Bên nhận mở phiên nhận; multicast 239.255.42.99:49682 chỉ hoạt động khi phiên nhận còn mở. Bên gửi chọn IPv4 mạng riêng, bấm Tìm thiết bị; truy vấn nonce một lần, tối đa 2.5 giây, giới hạn cùng subnet và 64 kết quả. Phản hồi gồm port và fingerprint, KHÔNG token hoặc tên máy; danh sách chưa xác minh, vẫn nhập mã SP1 từ người nhận trực tiếp hoặc quét QR, kiểm tra toàn bộ mã khớp nếu đã chọn thiết bị. Không dùng scan toàn dải, không tự kết nối, không tự gửi file. QR hiển thị bằng QRCoder 1.10.0 (MIT); không truyền lên cloud, mã đóng khi phiên nhận kết thúc. Không có APK tại phiên bản này; QR sẵn sàng cho ứng dụng quét tiếp theo. Không mở web server HTTP không xác thực.
Tham khảo: https://github.com/localsend/protocol ; https://github.com/localsend/localsend/security/advisories/GHSA-424h-5f6m-x63f (không tin discovery để xác thực); https://github.com/schlagmichdoch/PairDrop/blob/master/docs/technical-documentation.md (browser/WebRTC cần signaling và có thể relay, không chọn relay mặc định); https://github.com/KDE/kdeconnect-kde (tách giao thức chức năng và ghép thiết bị). Không sao chép mã nguồn của các dự án này.

### Ghép PC-PC không dùng camera (1.4.23 TEST)
Bên nhận bắt đầu nhận, màn hình hiện mã ngắn PC gồm 12 ký tự hex đầu fingerprint chứng chỉ và PIN ngẫu nhiên 8 chữ số (AAAA-BBBB-CCCC-12345678, ~20 ký tự không tính dấu gạch). Bên gửi tìm/chọn thiết bị, đọc mã trực tiếp từ đúng máy nhận và nhập, chọn file rồi xác nhận. Fingerprint ngắn được đối chiếu với fingerprint đầy đủ discovery trước khi kết nối và TLS vẫn pin chính xác toàn bộ chứng chỉ; PIN chỉ gửi trong kênh mã hóa, một lần thử mỗi phiên. Không quảng bá PIN hoặc token. Với dữ liệu nhạy cảm, dùng mã SP1 đầy đủ hoặc QR thay vì mã ngắn. Không tự tin vào tên thiết bị hoặc UDP. Receiver vẫn xác nhận file trước khi nhận. Không chấp nhận mã chỉ có PIN hoặc dùng mã ngắn với thiết bị chưa chọn.

### Chiếu màn hình / TV (1.4.24 TEST)
SysPulse Connect → Chiếu màn hình / TV. Tích hợp lối mở Cài đặt màn hình và Nhận chiếu trên PC bằng URI chính thức Windows; người dùng chọn TV qua Win+K, đổi chế độ bằng Win+P và tự ngắt qua Win+K. Phải có Miracast tương thích; không tự bật quyền chuột/phím, không quét hay kết nối nền, không tự cài Wireless Display, không báo đã kết nối khi chỉ mở Settings. Không hỗ trợ mọi TV. CI kiểm tra giao diện và adapter giả lập; cần PC/TV thật để nghiệm thu.
Tài liệu: https://support.microsoft.com/vi-vn/windows/hardware/display-graphics/screen-mirroring-and-projecting-to-your-pc-or-wireless-display ; https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings-app .

### Hỗ trợ từ xa Windows (1.4.25 TEST)
SysPulse Connect → Hỗ trợ từ xa: hai hướng riêng. LAN: dùng Windows Remote Assistance, lời mời do chính người nhận tạo và truyền bằng SysPulse LAN; mật khẩu chia sẻ riêng; cả hai máy phải tin cậy và cùng LAN. Windows có thể cần người dùng tự kiểm tra cấu hình/quyền đã được tổ chức cho phép; SysPulse không bật Remote Assistance, Remote Desktop, tường lửa, dịch vụ, quyền điều khiển hay tự mở file. Chưa nghiệm thu MSRA giữa hai máy khi ngắt Internet, nên không cam kết đường truyền LAN độc lập.
Internet: Quick Assist, do Microsoft quản lý kết nối, có thể cần tài khoản Microsoft và ứng dụng Store; bấm mở hoặc Ctrl+Win+Q. Chỉ chia sẻ mã với người tin cậy; người nhận xác nhận xem/điều khiển riêng và dừng từ Windows. Không tự mở phiên, cài ứng dụng, truyền thông tin đăng nhập hay chuyển phương án. CI chỉ kiểm tra UI và adapter giả lập, chưa có hai máy thật. Không triển khai điều khiển riêng bằng lệnh hoặc input injection.
Nguồn: https://support.microsoft.com/vi-vn/windows/apps/solve-pc-problems-remotely-with-remote-assistance ; https://support.microsoft.com/vi-vn/windows/apps/solve-pc-problems-remotely-using-quick-assist ; https://learn.microsoft.com/windows/client-management/client-tools/quick-assist ; https://learn.microsoft.com/openspecs/windows_protocols/ms-rai/ac87f4ab-859e-4eb9-a05e-7bbf7f1bc868 .

### 1.4.26 TEST — nhắc lịch độc lập và dữ liệu cảm biến mới
- Nhắc lịch chạy riêng mỗi 5 giây, không đợi UAC hoặc đọc cảm biến.
- Không ghi CSV/phát cảnh báo phần cứng với mẫu quá hạn; mẫu trùng không đánh giá lại. Thanh trạng thái ghi rõ dữ liệu cũ.

### 1.4.27 TEST — đồng bộ giao diện
- Nút chính, nút cảnh báo và trạng thái hover/nhấn có tương phản chữ trắng được kiểm tra.
- Hai cửa sổ Connect chia thẻ nội dung, nút cùng chiều cao, trạng thái riêng; thông báo LAN dài xuống dòng thay vì bị cắt.
- Giữ nguyên giao thức, quyền truy cập và cơ chế mở công cụ Windows.

### 1.4.28 TEST — hộp xổ và Pulse API
- Hộp xổ native dùng chung bảng màu và một bộ vẽ, không mất chức năng nhập model.
- Đổi model không gửi lịch sử cũ; hủy/lỗi giữ nguyên chat. Đổi key/nhà cung cấp tách ngữ cảnh, vẫn giữ lịch sử để xem.
- Vùng trạng thái AI tự xuống dòng; giữ cơ chế xác nhận trước khi gửi.

### 1.4.29 TEST — bố cục hẹp và ngưỡng nhiệt
- Thanh tiêu đề giữ một dòng; ngày âm compact vẫn có đầy đủ trong tooltip.
- Báo trước thành dòng riêng, ẩn khi lịch hàng ngày/định kỳ không áp dụng.
- Nhãn/ngưỡng nhiệt đi cùng nhau; thay đổi ràng buộc CPU chỉ lưu một lần.

### 1.4.37 TEST — mốc phần cứng và cảnh báo thay đổi có xác minh

- Tự quét nền sau khi người dùng chủ động lưu mốc; kiểm tra khi khởi động và định kỳ 15 phút. Cảnh báo sau hai lần quét độc lập cách ít nhất 10 giây. Không tự cập nhật mốc.
- CPU, bo mạch, RAM, GPU và ổ cứng đã xác minh; ổ USB/removable mặc định loại trừ. Nhóm chưa đọc đủ không suy ra mất thiết bị. GPU có thể đổi theo dock/driver.
- Mốc cục bộ lưu mã băm serial khi có, không công bố serial/hash trong bảng thay đổi; hiển thị cấu hình cũ/mới, thời gian, nhóm thiếu dữ liệu. Có đánh dấu đã xem và cập nhật mốc với xác nhận.
- Pulse trả lời đọc-only về khác biệt. Không kết luận mất cắp, không tự thay đổi phần cứng. TEST.

### 1.4.36 TEST — biểu đồ xu hướng nhiệt gọn nhẹ

- Chọn CPU/GPU/ổ nóng nhất, 15 phút / 1 giờ / 24 giờ; điểm theo trung bình phút thực đo, thanh thấp/cao, ngưỡng vàng/đỏ theo cấu hình. Khoảng không đo, mẫu thưa hoặc gián đoạn không nối đường.
- Tóm tắt một lượt qua bộ đệm; giữ mảng điểm 10 giây, chỉ cập nhật thẻ đang mở mỗi 3 giây. Không giả số liệu hoặc kết luận cải thiện tốc độ khi chưa đo.
- UI gọn: trạng thái ba thành phần, biểu đồ và chi tiết thành phần đang chọn; đo lại WinForms cả hai ngôn ngữ và bốn giao diện. TEST, không PROD.

### 1.4.35 TEST — đánh giá bảo trì RAM, bo mạch, ổ cứng, pin và quạt

- Dữ liệu SMART trạng thái từ truy vấn nền đọc lại theo chu kỳ; bỏ giá trị cache quá 90 giây và xác minh định danh duy nhất. Không báo Healthy khi WMI trả null.
- Đánh giá RAM dựa trên tải đo liên tục, không suy ra lỗi thanh RAM; bo mạch/điện áp và quạt theo cảm biến thật, không áp ngưỡng CPU cho bo mạch.
- Đề xuất bảo trì theo dữ liệu đo, cảnh báo SMART có chống lặp; Pulse dùng cùng dữ liệu và không tự tắt máy/sửa phần cứng. TEST, không PROD.

### 1.4.34 TEST — xu hướng nhiệt và khuyến nghị bảo trì theo bằng chứng

- CPU/GPU/ổ đang có nhiệt cao nhất: lịch sử phiên hiện tại theo phút (15 phút, 1 giờ, 24 giờ), số mẫu, khoảng đã quan sát, gián đoạn, thấp/trung bình/cao, thời gian nóng và tương quan tải. Khi đổi nguồn/ổ đĩa, bắt đầu chuỗi riêng; không nội suy qua lúc ngủ hoặc thiếu số đo.
- Phân biệt đỉnh nhiệt ngắn, nhiệt kéo dài, nhiệt lặp lại, tải thấp đã xác minh, tải cao và hạ nhiệt. Cảnh báo có chống lặp; không kết luận hỏng hay dự báo tuổi thọ. Khuyến nghị giảm tải, làm thoáng, sao lưu ổ và kiểm tra theo hãng.
- Thẻ Xu hướng nhiệt và bảo trì trong Kiểm tra máy, 3 khoảng quan sát, 2 ngôn ngữ, 4 giao diện. Không tự thay đổi phần cứng, không giả số RPM.
- RAM, bo mạch, SMART, thay thế linh kiện: phát triển ở bước TEST sau, không gộp với kiểm thử nhiệt.

### 1.4.33 TEST — rà soát từ ngữ tiếng Việt/tiếng Anh

- Đồng bộ tiêu đề, nút bật/tắt, thanh tác vụ, menu khay hệ thống, cài đặt, thông báo, trợ lý Pulse và nhãn hỗ trợ tiếp cận theo ngôn ngữ đã chọn.
- Tìm cảm biến theo cả loại hiển thị tiếng Việt và tên gốc; không dịch hoặc sửa định danh thiết bị/model/API.
- Báo cáo phần cứng và chẩn đoán TXT theo ngôn ngữ giao diện; JSON/CSV giữ nguyên lược đồ máy đọc. Không suy đoán tình trạng ổ cứng/pin khi thiếu dữ liệu.
- Kiểm thử WinForms hai ngôn ngữ và bốn giao diện, lưu ảnh cùng báo cáo mẫu từ ứng dụng thực. TEST, không cập nhật PROD.

### 1.4.32 TEST — thống nhất mẫu cảm biến và xuất báo cáo

- Mỗi giá trị cảm biến chỉ đọc một lần trong kỳ cập nhật; bỏ NaN/Infinity trước khi dùng cho tổng quan và danh sách.
- CSV giữ ô trống cho RAM chưa đo được và số không hữu hạn; số 0 đo được vẫn là 0. JSON báo cáo dùng null hợp chuẩn, không lỗi xuất do NaN/Infinity.
- Chưa đọc cảm biến: footer báo đang chờ dữ liệu; xuất báo cáo chờ lần đo đầu tiên. Mẫu cũ cần xác nhận trước khi xuất, TXT ghi riêng giờ tạo và giờ lấy mẫu.
- TEST: không thay đổi PROD, không can thiệp driver/phần cứng hoặc giả lập RPM trên máy thật.

### 1.4.30 TEST — bảo toàn bản nháp và lịch đã báo
- Đổi ngôn ngữ giữ bản nháp và trạng thái chỉnh sửa.
- Sửa nội dung giữ lần nhắc đã báo, chu kỳ và hoãn; đổi lịch thực sự mới đặt lại trạng thái.
- Tiêu đề thanh chính canh giữa theo chiều dọc, nút ngày thu đúng nội dung; tiêu đề tạo/sửa nhắc ngắn gọn.


### TEST 1.4.38 – Hardware upgrade advice
Read-only guidance uses Windows WMI memory module and SMBIOS array evidence. MaxCapacityEx is reported in KiB and does not establish the verified OEM maximum. Storage bus is only labeled verified on a matching serial in MSFT_PhysicalDisk. Physical slots, key, link generation/lane count and OEM maximum remain unverified. No external querying or automatic system changes.
Sources: [Win32_PhysicalMemory](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-physicalmemory), [Win32_PhysicalMemoryArray](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-physicalmemoryarray), [Kingston memory compatibility](https://www.kingston.com/en/support/technical/products/desktop-notebook-memory), [Samsung compatible PCIe Gen5 SSD example](https://download.semiconductor.samsung.com/resources/data-sheet/Samsung_NVMe_SSD_9100_PRO_Datasheet_Rev.1.0_10149294090633.pdf).

### TEST 1.4.39 – Hardware baseline readability
Selected rows show complete previous/current model, slot and capacity in a compact scrollable read-only detail. No raw serial or digest is displayed. Grid height is bounded by row count; existing explicit save/acknowledgement remains required.

### TEST 1.4.40 – Language and telemetry consistency
Localized Cloud AI errors, voice status, LAN wording, persistent power window, diagnostic network/Windows event results and hardware labels in Vietnamese and English. Cached diagnostics survive language switch. Unknown RAM is not 0%; the hottest drive's actual type determines its overlay label. Test fixtures do not send requests, change Windows settings, or perform a power action.

### TEST 1.4.41 – Verified app inventory and update reads
Read-only WinGet queries require successful completion and recognized output. Empty/failed/cancelled/partial/unrecognized scans remain unverified. Explicit successful no-applicable-upgrade is not a claim that all installed apps are current. New queries invalidate prior selectable rows; late completions cannot change newer action mode. CLI log details retained separately from localized status. See [Microsoft WinGet return codes](https://github.com/microsoft/winget-cli/blob/master/doc/windows/package-manager/winget/returnCodes.md). No network or package changes in automated fixture tests.

### TEST 1.4.42 – Hardware comparison freshness
A failed or older-than-30-minute scan is explicitly historical/unverified in Pulse and diagnostics; future timestamps are rejected. Failed confirmation interrupts the two-scan sequence and blocks saving a prior sample. Old/new hardware labels are bilingual; cooling guidance no longer prescribes replacing thermal paste based solely on elapsed months. Native simulated stale evidence does not modify hardware.

### TEST 1.4.43 – Finish bilingual display
Shortened the Vietnamese Driver/activation navigation label to fit the existing layout, retaining the full accessible label. Historical hardware comparison column and detail use Last scan; Current is reserved for fresh evidence. Native width and label assertions follow the actual text.

### TEST 1.4.44 – Consistent action rows
Shared native spacing for common wrapped action toolbars (8 logical px horizontally, 6 px vertically), adaptive mode/inventory/baseline height, consistent action height and measured text fit, aligned inputs and preserved catalog filter. Rounded corners remain 5/6 DIP. Native geometry across four themes, both languages and desktop/minimum widths; scaled-control fixtures at 96/120/144 equivalent coordinates do not assert physical display-DPI switching.
