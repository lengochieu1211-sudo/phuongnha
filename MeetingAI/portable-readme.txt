MeetingAI Native Portable 2.0.0 PROD (Windows x64)
PHIÊN BẢN NATIVE ĐỘC LẬP: không ghi đè bản WebView 1.0.20 hoặc bản TEST.
1. Giải nén toàn bộ vào thư mục mới có quyền ghi; chạy MeetingAI.Native.exe. Không cần cài đặt WebView2 hoặc .NET riêng, không cần Administrator trong điều kiện mặc định.
2. Data mặc định cạnh EXE. --appdata dùng %LOCALAPPDATA%\MeetingAI.Native (tách khỏi MeetingAI.Native.TEST). Không có tự động di chuyển/xóa dữ liệu bản cũ. Đóng mọi phiên bản trước khi sao lưu; muốn chuyển từ TEST Native thì sao lưu rồi sao chép (không di chuyển) Data vào thư mục mới, đối chiếu bản ghi và cấu hình. Không chép trực tiếp dữ liệu WebView.
3. Cài đặt → STT & Whisper: tải/chọn model; Whisper Offline nhận diện trên máy. Chọn Nội bộ Offline để cả STT và tóm tắt chạy cục bộ. Tóm tắt nội bộ là tóm tắt trích xuất, không thay thế đánh giá của người dùng.
4. Khóa API bảo vệ bằng Windows DPAPI; đổi máy/tài khoản Windows phải nhập lại. Chỉ cho phép gửi âm thanh/lời thoại Cloud sau khi xác nhận; không gửi bản ghi bí mật nếu chưa có phép.
5. Kiểm tra âm thanh Loa + Micro 20 giây trước họp, giữ bản ghi gốc và bản sao. Không dùng phiên bản mới cho cuộc họp quan trọng duy nhất trước khi tự thử đúng thiết bị. File dài được tách/khôi phục xử lý; có Dừng phân tích, tiến độ và thời gian chạy.
6. Xuất Word/Excel/SRT/Markdown/HTML/TXT; PDF qua hộp thoại in Windows. Kiểm tra bản nháp, tên người, ngày/số liệu trước khi xuất.
7. Giữ bản WebView cũ song song; Native có các màn ghi âm, lịch sử, lời thoại, biên bản, trợ lý, cài đặt/hướng dẫn và cửa sổ Windows. Không khẳng định giống từng điểm ảnh/đủ mọi tính năng WebView. Kiểm thử Windows CI và mẫu Whisper thật không thay thế nghiệm thu micro/loa vật lý, Teams/Zoom, dữ liệu Gemini thật, in thực tế và ghi âm dài trên máy người dùng.
8. SHA256SUMS.txt chứa mã kiểm tra EXE. Phiên bản và commit có trong UI. Không tải/sửa EXE từ nguồn khác.
