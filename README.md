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
  - Chuyển đổi °C / °F, Tiếng Việt / English, ngưỡng cảnh báo nhiệt độ, khởi động cùng Windows qua Task Scheduler (quyền Admin không hiện hộp thoại UAC).

## TEST 1.4.10
- Pulse: Unicode multiline, IME composition guard, copy menu, aligned input/mic/send, exact language commands; responsive conversation and diagnostics.
- Recursively enumerate nested hardware sensors, preserve owner; legitimate zero RPM distinct from unavailable. Physical CPU/fan depends on driver and hardware.
- Taskbar reads shell accessibility bounds asynchronously, places metrics only in a verified gap, otherwise temporarily hides; no shell modification, no guessed icon area. Floating bar hides over the active main window.
- Native grids refresh explicit row/cell/template colors across light/dark Glass, navigation radius 6.
- Recheck sensor session when official PawnIO becomes available; no automatic driver installation or security bypass. GPU temperature labels and finite RPM checked.

- Native rounded input outlines, expandable/collapsible Settings section headers, simpler CPU label, visible unavailable fan state.
- On-demand driver inventory and Windows Update driver search, read-only licensing status for Windows and Office; no driver install or activation action. KMS is not proof of cracking.
- Optional local Vietnamese Piper/VAIS1000 voice pack: explicit one-time download; asset hashes verified, no text goes online. This does not bundle the voice model or engine. Windows voice remains available.


Nhánh thử nghiệm; thư mục cấu hình/nhắc nhở và log riêng SysPulseMonitor-TEST. Thoát bản đang chạy trước khi mở TEST (giữ mutex phần cứng chung). CI xuất Portable và bộ cài TEST, giữ dữ liệu riêng và không thay PROD. Bộ cài chạy quyền Admin nhưng không tự mở UI nâng quyền. Mở ứng dụng bình thường từ Start Menu; bấm trạng thái để xin quyền tiến trình đọc cảm biến riêng. Khởi động cùng Windows tùy chọn mặc định tắt; giọng Việt cục bộ tải riêng.

## File cài đặt & chạy trên Windows 10 / 11

Trong thư mục `dist/`:
1. **`SysPulseMonitor-Setup-1.4.10-win-x64.exe`** — Bộ cài đặt chuẩn cho Windows 10 / 11 (tự chứa toàn bộ runtime, không cần cài thêm .NET, có tùy chọn tạo shortcut Desktop, khởi động cùng Windows và trình gỡ cài đặt chuẩn).
2. **`SysPulseMonitor-Portable-1.4.10-win-x64.exe`** — Bản chạy ngay không cần cài đặt (1 file `.exe` duy nhất).

## Tự biên dịch lại

```bash
./build.sh
```
