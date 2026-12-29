MeetingAI Native Portable 2.0 TEST (Windows x64)
1. Giải nén toàn bộ vào thư mục có quyền ghi; chạy MeetingAI.Native.exe.
2. Không cần cài đặt WebView2 hoặc .NET riêng. Không cần quyền Administrator trong điều kiện mặc định.
3. Mặc định Data cạnh EXE; dữ liệu tách riêng khỏi bản WebView hiện tại. Tùy chọn --appdata dùng thư mục MeetingAI.Native.TEST trong LocalAppData.
4. Cài đặt -> STT & Whisper: tải/chọn model riêng. Khóa API bảo vệ bằng Windows DPAPI: khi chuyển sang máy/tài khoản Windows khác phải nhập lại khóa.
5. Chỉ di chuyển thư mục Data khi phần mềm đã đóng. Bản ghi đã lưu và model tải trong Data có đường dẫn tương đối. Checkpoint STT có thể cần xử lý lại khi đổi máy.
6. Kiểm tra âm thanh 20 giây. Giữ file nguồn; không sử dụng bản TEST cho cuộc họp duy nhất chưa có sao lưu. 
7. Xuất Word/Excel/SRT/Markdown/HTML/TXT. In PDF sử dụng hộp thoại in Windows, không gọi WebView.
8. Trợ lý Native hiện cảnh báo và hướng dẫn chữ; giọng nói, ảnh hướng dẫn từng bước và một số chi tiết nâng cao chưa đạt tương đương bản WebView. Chỉ dùng TEST, chưa thay thế 1.0.20.
