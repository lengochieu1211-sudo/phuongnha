# MeetingAI — Phần mềm Windows 10/11 Ghi âm & Tóm tắt Cuộc họp AI

**MeetingAI** (`MeetingAI.exe`) là ứng dụng desktop chạy độc lập trên **Windows 10 / Windows 11 (64-bit)** giúp ghi âm các cuộc họp trực tuyến (**Microsoft Teams, Zoom, Google Meet, Cisco Webex, Discord, Skype...**), tự động chuyển giọng nói sang văn bản (**Speech-to-Text**) và tóm tắt biên bản cuộc họp bằng nhiều nền tảng AI khác nhau.

## Tính năng chính

1. **Ghi âm cuộc họp chuẩn Windows WASAPI (Không cần cài VB-Cable hay bot tham gia họp)**
   - Thu song song **Âm thanh cuộc họp (Loa / Tai nghe qua WASAPI Loopback)** và **Micro của bạn (WASAPI Capture)** cùng lúc, tự động trộn sang chuẩn `16kHz Mono WAV` tối ưu cho nhận diện giọng nói.
   - Hỗ trợ 3 chế độ thu: `Loa cuộc họp + Micro`, `Chỉ âm thanh cuộc họp (Loa)`, `Chỉ Micro`.
   - Hiển thị 2 thanh đo âm lượng thực tế (**VU Meter**) riêng cho Loa cuộc họp và Micro, điều chỉnh âm lượng độc lập, hỗ trợ **Tạm dừng / Tiếp tục**.
   - Tự động phát hiện ứng dụng họp đang mở (**Microsoft Teams, Zoom, Google Meet, Webex, Skype, Discord**).
   - Hỗ trợ **nhập file ghi âm có sẵn** (`.wav`, `.mp3`, `.m4a`, `.ogg`, `.flac`, `.webm`, `.mp4`, `.wma`) hoặc **dán văn bản transcript** trực tiếp.
   - Thu nhỏ xuống **khay hệ thống (System Tray)** khi đang ghi âm.

2. **Chuyển giọng nói sang văn bản (Speech-to-Text — hỗ trợ họp dài nhiều giờ)**
   - Tự động chia nhỏ (auto-chunking) file ghi âm dài 1–3 tiếng để không vượt giới hạn dung lượng API, giữ nguyên mốc thời gian chính xác.
   - Hỗ trợ đa động cơ STT:
     - **OpenAI Whisper / GPT-4o Transcribe** (`whisper-1`, `gpt-4o-mini-transcribe`, `gpt-4o-transcribe`)
     - **Groq Whisper** (`whisper-large-v3-turbo`, `whisper-large-v3` — tốc độ rất nhanh)
     - **Google Gemini Native Audio** (chỉ cần **1 API Key Gemini** cho cả chuyển tiếng sang text lẫn tóm tắt!)
     - **Whisper Offline trên máy (GGML / Whisper.net)** — miễn phí 100%, không cần Internet, hỗ trợ tải model trực tiếp trong app (`Tiny`, `Base`, `Small`, `Large-v3 Turbo Q5`, `Medium`) hoặc nạp file `.bin` có sẵn trên máy.
     - **Custom OpenAI-Compatible STT** (`faster-whisper-server`, Speaches, vLLM...).

3. **Tóm tắt cuộc họp & Hỏi đáp AI — Dùng ngay Nội bộ Offline (Không cần API) HOẶC đa nhà cung cấp AI + Load Model động**
   - **Tóm tắt & Hỏi đáp Nội bộ Offline (`OfflineBuiltIn`) — Mặc định sẵn sàng ngay khi mở app:**
     - **Hoạt động 100% cục bộ trên máy, KHÔNG cần API Key, KHÔNG cần Internet, KHÔNG tốn phí, dữ liệu không rời khỏi máy.**
     - Tự động phân tích tiếng Việt & tiếng Anh (TF-IDF + nhận diện mẫu câu quyết định/giao việc/rủi ro): trích xuất **Tóm tắt tổng quan**, **Chủ đề & Từ khóa nổi bật**, **Quyết định đã thống nhất**, **Bảng Action Items** (Đầu việc / Người phụ trách / Thời hạn / Mốc `[MM:SS]`), và **Rủi ro / Câu hỏi mở**.
     - Hỗ trợ **Hỏi đáp Nội bộ Offline** trực tiếp trên cuộc họp: tạo **Email Follow-up**, trích bảng **Đầu việc & Deadline**, liệt kê **Rủi ro / Blocker**, và tra cứu từ khóa kèm trích dẫn mốc thời gian `[MM:SS]`.
   - **Mở rộng sang AI Cloud / Local LLM bất cứ lúc nào** (nhập API Key, tùy chỉnh Base URL và bấm **"Load Model từ API"** để tải danh sách model mới nhất):
     - **OpenAI (ChatGPT)**, **Google Gemini**, **Anthropic Claude**, **Groq Cloud**, **DeepSeek**, **OpenRouter**, **Ollama (Local AI)**, **Custom OpenAI-Compatible (LM Studio, vLLM, proxy...)**.
   - API Key được mã hóa an toàn bằng **Windows DPAPI (`ProtectedData`, CurrentUser)** trước khi lưu vào `%LocalAppData%\MeetingAI\settings.json`.
   - 7 mẫu tóm tắt dựng sẵn: *Biên bản họp tiêu chuẩn (có bảng Action Items)*, *Tóm tắt nhanh cho Lãnh đạo*, *Daily Standup / Scrum*, *Họp Khách hàng / Sales*, *Họp Kỹ thuật / Review*, *Phỏng vấn ứng viên*, và *Prompt tuỳ chỉnh*.
   - **Giao diện Desktop Windows 11 Fluent hiện đại** (tối Obsidian / sáng Crisp), bộ icon SVG đồng bộ, **Phòng thu âm 2 cột kèm sóng âm thời gian thực 2 kênh (Loa + Micro)**, **thanh tiến trình 3 bước** (`Ghi âm / Text › Lời thoại › Biên bản`), nút **1-click Tóm tắt Nội bộ (Không API)** ngay trên thanh công cụ và hộp thoại dán văn bản.
   - **Nghe lại âm thanh theo mốc thời gian**: click vào `[MM:SS]` trong lời thoại để nhảy thẳng đến đúng câu nói đó.
   - **Xuất biên bản**: Markdown (`.md`), Microsoft Word (`.doc`), HTML in ấn (`.html`), Văn bản thuần (`.txt`), Phụ đề (`.srt`).

## Cách chạy trên Windows 10 / 11

1. Copy file `dist/win-x64/MeetingAI.exe` sang máy Windows 10/11 64-bit.
2. Chạy trực tiếp `MeetingAI.exe` — **không cần cài .NET Runtime hay Python**.
3. **Dùng ngay không cần API Key:**
   - Dán nội dung cuộc họp vào nút **Dán văn bản** rồi bấm **Tóm tắt Nội bộ (Không API)** — ra ngay biên bản có bảng Action Items.
   - Hoặc vào **Cài đặt › 2. Chuyển tiếng sang Text (STT & Whisper)** tải 1 model **Whisper Offline** (`Small` / `Large-v3 Turbo Q5`) để vừa ghi âm Teams/Zoom, vừa chuyển tiếng sang text, vừa tóm tắt 100% offline trên máy.
4. *(Tùy chọn nâng cao)* Vào **Cài đặt AI & API Key**, chọn ChatGPT / Gemini / Claude / Groq / DeepSeek / Ollama, dán API Key rồi bấm **Load Model từ API** để tóm tắt chuyên sâu bằng AI đám mây.
5. Mở cuộc họp trên **Microsoft Teams / Zoom / Google Meet**, vào **Phòng ghi âm cuộc họp** và bấm **Bắt đầu ghi âm**!

## Tự biên dịch từ mã nguồn

Yêu cầu: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (hoặc .NET 10 SDK).

- Trên **Windows**: chạy `build-windows.bat`
- Trên **Linux / macOS**: chạy `./build.sh`

## Cấu trúc mã nguồn

- `src/MeetingAI.Core/` — Thư viện logic lõi (LLM multi-provider + Load Models, STT + auto-chunking WAV + Whisper.net, lưu trữ cấu hình mã hóa DPAPI, lịch sử cuộc họp, xuất biên bản, embedded HTTP API server).
- `src/MeetingAI.App/` — Ứng dụng Windows Desktop `.exe` (NAudio WASAPI Loopback + Mic mixer, phát hiện ứng dụng Teams/Zoom/Meet, WinForms + Edge WebView2 + System Tray + giao diện tiếng Việt nhúng sẵn trong `wwwroot/`).
- `tests/MeetingAI.Core.Tests/` — Bộ kiểm thử tự động xUnit.


## 1.0.1 TEST — kiểm tra bảo mật và độ bền (29/12/2026)

- Phiên trình duyệt/WebView2 chỉ mở từ nút ứng dụng; khóa phiên ngẫu nhiên không nằm trong URL query hoặc log. API ghi âm/cài đặt yêu cầu xác thực phiên; audio/export chỉ đọc có cookie giới hạn.
- Không gửi file âm thanh rỗng, tải dở hoặc không đọc được; dọn file tạm khi lỗi. Ghi âm trong cùng giây không ghi đè tên file.
- Cập nhật cài đặt theo bản sao, ghi thành công mới thay trạng thái. Lỗi mã hóa DPAPI trên Windows không lưu khóa API dạng rõ.
- Bản TEST chưa xác nhận WASAPI, microphone, WebView2 hoặc các nhà cung cấp AI thực trên máy người dùng. Không tự phát hành.

## 1.0.2 TEST — quy trình cuộc họp công trường
- Nhãn giọng dự kiến từ Gemini (đã chọn gửi âm thanh); Whisper cục bộ chưa tự phân biệt giọng. Gán/đổi tên một đoạn hoặc tất cả đoạn cùng nhãn. Không suy diễn danh tính giữa các phần ghi âm.
- Mốc nghe lại giữ nguyên đến mili giây; đánh dấu cần xác minh. Khi đổi nhãn, biên bản cũ không tự cập nhật: tạo lại bản tóm tắt nếu cần.
- Từ khóa gợi ý của STT có mẫu thuật ngữ xây dựng; mẫu biên bản An Phú và yêu cầu kiểm chứng số liệu, quy trách nhiệm.
- Whisper cục bộ chia khoảng 5 phút, lưu tiến độ theo hash âm thanh, model và cấu hình; chạy lại cùng thông số để tiếp tục. Không công bố transcript dở dang. Chưa nghiệm thu giọng thật nhiều giờ hoặc giọng trộn.
- Xuất DOCX/XLSX chuẩn OpenXML; danh sách công việc lấy bảng phân công từ dự thảo, không tạo dữ liệu giả. PDF từ WebView2 trên Windows nếu môi trường hỗ trợ. Các file xuất là dự thảo cần đối chiếu.

## 1.0.3 TEST – audit độ tin cậy
- Không tự gán người nói thành người phụ trách khi chỉ đang nhắc việc; câu phủ định/chưa thống nhất không là quyết định đã chốt. Đoạn chưa rõ hoặc giọng dự kiến cần xác minh.
- Khi thay đổi lời thoại/nhãn, giữ biên bản trước nhưng cảnh báo cần cập nhật, kể cả khi xuất; chặn sửa lời thoại/biên bản đồng thời với job AI.
- Bài smoke Windows chạy EXE thật, WebView2 thật, dữ liệu tổng hợp và API nội bộ; ảnh chứng cứ riêng. Không dùng API key hoặc dữ liệu cuộc họp thực.

## 1.0.4 TEST – Phan Vũ
Mẫu biên bản dự thảo Phan Vũ là mặc định cho cấu hình mới; giữ mẫu An Phú và các cài đặt cũ. Chưa có biểu mẫu nội bộ được duyệt nên không tự dựng logo, số hiệu biểu mẫu hay chữ ký. Có mục thông tin cuộc họp, kết luận, bảng phân công, vướng mắc và cuộc họp tiếp theo.

## 1.0.5 TEST – hướng dẫn sử dụng và ảnh thật
- Hướng dẫn trong ứng dụng: ghi âm, nhập audio, Whisper, chọn AI, kiểm tra lời thoại, mẫu Phan Vũ, xuất file, lỗi thường gặp.
- 8 ảnh giao diện được chụp từ WebView2 thật của bản TEST trên Windows với nội dung tổng hợp, không dùng ảnh mô phỏng. Workflow chụp trước, đóng gói lại EXE phát hành không có mã chạy tự động CI, sau đó đọc kiểm tra các ảnh đã nhúng.
- Thông tin build/commit được gắn vào metadata EXE lúc publish, hiển thị giờ máy trong Hướng dẫn; không giả định ngày giờ tạo phần mềm nếu không có chứng cứ. Mốc source gốc 28/12/2026.
