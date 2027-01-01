using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace SysPulseMonitor.Services;

public sealed record SoftwarePackage(
    string Id,
    string Name,
    string CategoryKey,
    string DescriptionVi,
    string DescriptionEn,
    bool RecommendedOffice = false,
    bool RecommendedFreshWin = false,
    bool RecommendedTech = false,
    bool RecommendedDev = false);

public sealed record WingetSearchItem(string Name, string Id, string Version, string AvailableVersion = "");

public static class SoftwareCatalogService
{
    public static IReadOnlyList<(string Key, string LabelVi, string LabelEn)> Categories { get; } = new[]
    {
        ("all", "Tất cả (85 phần mềm)", "All (85 Apps)"),
        ("browser", "Trình duyệt mạng", "Web Browsers"),
        ("office", "Tiếng Việt & Văn phòng", "Vietnamese & Office"),
        ("chat", "Nhắn tin & Họp trực tuyến", "Messaging & Meetings"),
        ("utility", "Nén tệp & Tiện ích Windows", "Compression & Utilities"),
        ("media", "Đa phương tiện & Quay màn hình", "Media & Streaming"),
        ("design", "Đồ họa, Ảnh & Dựng phim", "Graphics & Video Editing"),
        ("remote", "Điều khiển từ xa & Đám mây", "Remote Desktop & Cloud"),
        ("gaming", "Trò chơi & Tối ưu GPU", "Gaming & GPU Tools"),
        ("tech", "Thư viện hệ thống & Kỹ thuật máy tính", "Runtimes & PC Tech Tools"),
        ("dev", "Lập trình & Công cụ lập trình", "Developer Tools"),
    };

    public static IReadOnlyList<SoftwarePackage> Catalog { get; } = new SoftwarePackage[]
    {
        // 1. Web Browsers (6)
        new("Google.Chrome", "Google Chrome", "browser", "Trình duyệt phổ biến nhất của Google", "Fast & popular web browser by Google", RecommendedOffice: true, RecommendedFreshWin: true),
        new("Mozilla.Firefox", "Mozilla Firefox", "browser", "Trình duyệt mã nguồn mở, bảo vệ quyền riêng tư", "Open-source privacy-focused browser"),
        new("Brave.Brave", "Brave Browser", "browser", "Trình duyệt chặn quảng cáo tích hợp sẵn", "Built-in ad-blocking Chromium browser"),
        new("CocCoc.CocCoc", "Cốc Cốc", "browser", "Trình duyệt Việt hỗ trợ tải nhanh & từ điển", "Vietnamese browser with fast downloads"),
        new("Opera.Opera", "Opera Browser", "browser", "Trình duyệt tích hợp VPN miễn phí & thanh bên", "Browser with built-in VPN & sidebar"),
        new("Vivaldi.Vivaldi", "Vivaldi", "browser", "Trình duyệt tùy biến cao cho người dùng nâng cao", "Highly customizable power-user browser"),

        // 2. Vietnamese & Office (10)
        new("UniKey.UniKey", "UniKey", "office", "Bộ gõ tiếng Việt kinh điển, siêu nhẹ", "Classic lightweight Vietnamese IME", RecommendedOffice: true, RecommendedFreshWin: true),
        new("lamquangminh.EVKey", "EVKey", "office", "Bộ gõ tiếng Việt hiện đại, sửa lỗi gợi ý trình duyệt", "Modern Vietnamese IME fixing browser auto-suggest", RecommendedFreshWin: true),
        new("TheDocumentFoundation.LibreOffice", "LibreOffice", "office", "Bộ Word / Excel / PowerPoint miễn phí mã nguồn mở", "Free open-source Office suite"),
        new("ONLYOFFICE.DesktopEditors", "ONLYOFFICE Desktop", "office", "Bộ văn phòng tương thích giao diện & tệp MS Office", "MS Office-compatible document editors"),
        new("Kingsoft.WPSOffice", "WPS Office", "office", "Bộ soạn thảo văn phòng & PDF phổ biến", "Popular lightweight Office & PDF suite"),
        new("Foxit.FoxitReader", "Foxit PDF Reader", "office", "Đọc, ghi chú và ký tệp PDF chuyên nghiệp", "Full-featured PDF viewer & annotator", RecommendedOffice: true),
        new("SumatraPDF.SumatraPDF", "SumatraPDF", "office", "Đọc PDF / EPUB / CBZ mở tức thì, cực nhẹ", "Ultra-fast minimal PDF/eBook reader", RecommendedFreshWin: true),
        new("Notepad++.Notepad++", "Notepad++", "office", "Trình soạn thảo văn bản & mã nguồn siêu nhanh", "Fast text & source code editor", RecommendedFreshWin: true, RecommendedTech: true, RecommendedDev: true),
        new("Obsidian.Obsidian", "Obsidian", "office", "Ghi chú Markdown & quản lý tri thức cá nhân", "Local-first Markdown knowledge base"),
        new("Notion.Notion", "Notion", "office", "Không gian ghi chú & quản lý công việc nhóm", "All-in-one workspace & notes app"),

        // 3. Messaging & Meetings (8)
        new("VNGCorp.Zalo", "Zalo PC", "chat", "Ứng dụng nhắn tin & gọi điện phổ biến tại Việt Nam", "Popular Vietnamese messaging & calls", RecommendedOffice: true, RecommendedFreshWin: true),
        new("Telegram.TelegramDesktop", "Telegram Desktop", "chat", "Nhắn tin tốc độ cao, gửi tệp lớn tới 2GB", "Fast cloud messaging & 2GB file sharing", RecommendedOffice: true),
        new("Discord.Discord", "Discord", "chat", "Trò chuyện bằng giọng nói, cộng đồng trò chơi & làm việc nhóm", "Voice, video & community chat"),
        new("Zoom.Zoom", "Zoom Workplace", "chat", "Họp trực tuyến & học trực tuyến ổn định", "Video conferencing & online meetings", RecommendedOffice: true),
        new("Microsoft.Teams", "Microsoft Teams", "chat", "Họp trực tuyến & cộng tác doanh nghiệp", "Enterprise chat & meetings"),
        new("SlackTechnologies.Slack", "Slack", "chat", "Kênh trao đổi công việc chuyên nghiệp", "Team workplace messaging"),
        new("Viber.Viber", "Rakuten Viber", "chat", "Nhắn tin & gọi thoại bảo mật đa nền tảng", "Cross-platform messaging & VoIP"),
        new("9NKSQGP7F2NH", "WhatsApp Desktop", "chat", "Nhắn tin WhatsApp chính chủ từ Microsoft Store", "Official WhatsApp client via MS Store"),

        // 4. Compression & Windows Utilities (14)
        new("7zip.7zip", "7-Zip", "utility", "Giải nén ZIP/RAR/7z miễn phí, tốc độ cao", "Free high-ratio archive manager", RecommendedOffice: true, RecommendedFreshWin: true, RecommendedTech: true),
        new("RARLab.WinRAR", "WinRAR", "utility", "Phần mềm nén & giải nén RAR/ZIP quen thuộc", "Classic RAR/ZIP archiver"),
        new("voidtools.Everything", "Everything Search", "utility", "Tìm kiếm mọi tệp trên ổ cứng trong 0.1 giây", "Instant NTFS file search utility", RecommendedFreshWin: true, RecommendedTech: true),
        new("Microsoft.PowerToys", "Microsoft PowerToys", "utility", "Bộ tiện ích Windows cao cấp (FancyZones, OCR, ColorPicker)", "Official Windows power-user utilities", RecommendedTech: true, RecommendedDev: true),
        new("ShareX.ShareX", "ShareX", "utility", "Chụp màn hình, quay GIF/MP4 & chú thích chuyên sâu", "Advanced screen capture & recorder"),
        new("AntibodySoftware.WizTree", "WizTree", "utility", "Quét dung lượng ổ cứng siêu tốc tìm tệp rác nặng", "Ultra-fast disk space analyzer", RecommendedTech: true),
        new("RevoUninstaller.RevoUninstaller", "Revo Uninstaller", "utility", "Gỡ cài đặt phần mềm sạch sẽ cả sổ đăng ký & tệp thừa", "Deep uninstaller removing leftover files", RecommendedTech: true),
        new("BleachBit.BleachBit", "BleachBit", "utility", "Dọn dẹp tệp rác & bộ nhớ đệm trình duyệt mã nguồn mở", "Open-source disk & cache cleaner"),
        new("Tonec.InternetDownloadManager", "Internet Download Manager (IDM)", "utility", "Tăng tốc tải tệp & bắt đường dẫn đoạn phim trình duyệt", "Download accelerator & browser grabber"),
        new("LocalSend.LocalSend", "LocalSend", "utility", "Gửi tệp nội bộ Wi-Fi siêu nhanh như AirDrop (PC/iOS/Android)", "Cross-platform AirDrop-like LAN file sharing", RecommendedFreshWin: true),
        new("QL-Win.QuickLook", "QuickLook", "utility", "Nhấn phím cách xem trước ảnh/PDF/Word/đoạn phim như macOS", "Press Spacebar to preview files like macOS"),
        new("qBittorrent.qBittorrent", "qBittorrent", "utility", "Tải Torrent mã nguồn mở, sạch, không quảng cáo", "Clean open-source BitTorrent client"),
        new("Bitwarden.Bitwarden", "Bitwarden Password Manager", "utility", "Quản lý mật khẩu mã nguồn mở đồng bộ đa thiết bị", "Open-source cross-device password manager"),
        new("KeePassXCTeam.KeePassXC", "KeePassXC", "utility", "Két mật khẩu ngoại tuyến bảo mật cao (AES-256)", "Offline encrypted password vault"),

        // 5. Media & Streaming (7)
        new("VideoLAN.VLC", "VLC Media Player", "media", "Trình phát mọi định dạng đoạn phim & nhạc miễn phí", "Universal open-source media player", RecommendedOffice: true, RecommendedFreshWin: true),
        new("Daum.PotPlayer", "PotPlayer", "media", "Phát đoạn phim 4K/HDR siêu mượt, tối ưu phần cứng", "Hardware-accelerated 4K/HDR media player"),
        new("CodecGuide.K-LiteCodecPack.Standard", "K-Lite Codec Pack Standard", "media", "Bộ giải mã hình ảnh/âm thanh đầy đủ kèm MPC-HC", "Complete media codecs + MPC-HC player"),
        new("OBSProject.OBSStudio", "OBS Studio", "media", "Quay màn hình & phát trực tiếp chuyên nghiệp miễn phí", "Professional screen recording & streaming"),
        new("HandBrake.HandBrake", "HandBrake", "media", "Chuyển đổi định dạng & nén dung lượng đoạn phim", "Open-source video transcoder"),
        new("Audacity.Audacity", "Audacity", "media", "Thu âm & chỉnh sửa âm thanh mã nguồn mở", "Multi-track audio editor & recorder"),
        new("Spotify.Spotify", "Spotify", "media", "Nghe nhạc & chương trình âm thanh trực tuyến chất lượng cao", "Music & podcast streaming desktop app"),

        // 6. Graphics, Photos & Video Editing (8)
        new("GIMP.GIMP", "GIMP", "design", "Chỉnh sửa ảnh chuyên sâu miễn phí thay Photoshop", "Free open-source image editor"),
        new("dotPDN.PaintDotNet", "Paint.NET", "design", "Chỉnh sửa ảnh nhanh, gọn, hỗ trợ lớp", "Fast layer-based image editor for Windows"),
        new("Inkscape.Inkscape", "Inkscape", "design", "Thiết kế đồ họa vectơ SVG miễn phí", "Free professional vector graphics editor"),
        new("BlenderFoundation.Blender", "Blender", "design", "Dựng hình 3D, hoạt hình & kết xuất chuyên nghiệp", "Open-source 3D creation & rendering suite"),
        new("ByteDance.CapCut", "CapCut Desktop", "design", "Biên tập đoạn phim nhanh, phụ đề tự động & hiệu ứng", "Fast video editor with auto-captions"),
        new("KDE.Krita", "Krita", "design", "Vẽ kỹ thuật số & minh họa chuyên nghiệp miễn phí", "Free digital painting & illustration app"),
        new("IrfanSkiljan.IrfanView", "IrfanView", "design", "Xem ảnh cực nhanh & chuyển đổi ảnh hàng loạt", "Ultra-fast image viewer & batch converter"),
        new("FastStone.Viewer", "FastStone Image Viewer", "design", "Xem ảnh, so sánh & chỉnh sửa ảnh hàng loạt nhẹ", "Fast image browser, converter & editor"),

        // 7. Remote Desktop & Cloud Storage (7)
        new("DucFabulous.UltraViewer", "UltraViewer", "remote", "Điều khiển máy tính từ xa nhẹ & phổ biến ở Việt Nam", "Lightweight remote support popular in Vietnam", RecommendedOffice: true, RecommendedTech: true),
        new("AnyDesk.AnyDesk", "AnyDesk", "remote", "Điều khiển máy tính từ xa độ trễ thấp", "Low-latency remote desktop access", RecommendedTech: true),
        new("TeamViewer.TeamViewer", "TeamViewer", "remote", "Hỗ trợ kỹ thuật & điều khiển máy từ xa", "Remote control & technical support"),
        new("RustDesk.RustDesk", "RustDesk", "remote", "Điều khiển từ xa mã nguồn mở, không giới hạn thời gian", "Open-source self-hostable remote desktop"),
        new("Google.GoogleDrive", "Google Drive for Desktop", "remote", "Đồng bộ ổ đĩa Google Drive trực tiếp vào Windows", "Sync Google Drive directly to File Explorer"),
        new("Dropbox.Dropbox", "Dropbox", "remote", "Đồng bộ & sao lưu dữ liệu đám mây", "Cloud file sync & backup"),
        new("Tailscale.Tailscale", "Tailscale VPN", "remote", "Tạo mạng LAN ảo WireGuard an toàn giữa các thiết bị", "Zero-config WireGuard mesh VPN"),

        // 8. Gaming & GPU Tools (5)
        new("Valve.Steam", "Steam", "gaming", "Nền tảng phát hành trò chơi PC lớn nhất thế giới", "Leading PC gaming storefront & library"),
        new("EpicGames.EpicGamesLauncher", "Epic Games Launcher", "gaming", "Kho trò chơi Epic & nhận trò chơi miễn phí hàng tuần", "Epic Games store & weekly free titles"),
        new("Guru3D.Afterburner", "MSI Afterburner", "gaming", "Ép xung GPU, điều khiển quạt & hiển thị FPS OSD", "GPU overclocking, fan curves & FPS OSD"),
        new("Ubisoft.Connect", "Ubisoft Connect", "gaming", "Trình khởi chạy các trò chơi Ubisoft", "Ubisoft game launcher & library"),
        new("ElectronicArts.EADesktop", "EA App", "gaming", "Trình khởi chạy các trò chơi EA / FIFA / Apex", "Electronic Arts PC gaming client"),

        // 9. System Runtimes & PC Technician Tools (10)
        new("Microsoft.VCRedist.2015+.x64", "Visual C++ 2015–2022 (x64)", "tech", "Thư viện C++ thiết yếu để chạy trò chơi & phần mềm 64-bit", "Essential x64 C++ runtime for games & apps", RecommendedFreshWin: true, RecommendedTech: true),
        new("Microsoft.VCRedist.2015+.x86", "Visual C++ 2015–2022 (x86)", "tech", "Thư viện C++ thiết yếu cho phần mềm 32-bit", "Essential x86 C++ runtime for 32-bit apps", RecommendedFreshWin: true, RecommendedTech: true),
        new("Microsoft.DotNet.DesktopRuntime.8", ".NET 8 Desktop Runtime", "tech", "Nền tảng chạy ứng dụng Windows .NET 8 (kể cả bản rút gọn)", "Runtime for modern .NET 8 Windows apps", RecommendedFreshWin: true, RecommendedTech: true),
        new("Microsoft.DirectX", "DirectX End-User Runtime", "tech", "Bộ thư viện đồ họa DirectX cho trò chơi cũ & mới", "DirectX legacy & modern graphics libraries", RecommendedFreshWin: true),
        new("Rufus.Rufus", "Rufus", "tech", "Tạo USB cài Windows 10/11 (hỗ trợ bỏ qua TPM/tài khoản)", "Bootable USB creator for Windows 10/11", RecommendedTech: true),
        new("Ventoy.Ventoy", "Ventoy", "tech", "Tạo USB đa khởi động chỉ cần sao chép tệp ISO vào USB", "Multiboot ISO USB creator", RecommendedTech: true),
        new("CPUID.CPU-Z", "CPU-Z", "tech", "Công cụ soi thông số CPU/bo mạch chủ/RAM kinh điển", "Classic CPU/Mainboard/RAM analyzer", RecommendedTech: true),
        new("TechPowerUp.GPU-Z", "GPU-Z", "tech", "Công cụ kiểm tra chi tiết bộ xử lý đồ họa & BIOS GPU", "Detailed graphics card analyzer", RecommendedTech: true),
        new("CrystalDewWorld.CrystalDiskInfo", "CrystalDiskInfo", "tech", "Đọc chi tiết S.M.A.R.T. & sức khỏe ổ HDD/SSD/NVMe", "Detailed HDD/SSD/NVMe S.M.A.R.T. monitor", RecommendedTech: true),
        new("REALiX.HWiNFO", "HWiNFO64", "tech", "Chẩn đoán cảm biến phần cứng chuyên sâu", "Comprehensive hardware telemetry suite"),

        // 10. Developer Tools (10)
        new("Microsoft.VisualStudioCode", "Visual Studio Code", "dev", "Trình soạn thảo mã nguồn phổ biến nhất của Microsoft", "Lightweight extensible code editor", RecommendedDev: true),
        new("Git.Git", "Git for Windows", "dev", "Hệ thống quản lý mã nguồn Git & Git Bash", "Distributed version control & Git Bash", RecommendedDev: true),
        new("Python.Python.3.12", "Python 3.12", "dev", "Ngôn ngữ lập trình Python bản ổn định 3.12", "Python 3.12 runtime & pip", RecommendedDev: true),
        new("OpenJS.NodeJS.LTS", "Node.js LTS", "dev", "Môi trường chạy JavaScript / npm bản ổn định dài hạn", "Long-term support Node.js & npm", RecommendedDev: true),
        new("Microsoft.WindowsTerminal", "Windows Terminal", "dev", "Cửa sổ dòng lệnh nhiều thẻ hiện đại của Microsoft", "Modern multi-tab terminal for Windows", RecommendedDev: true, RecommendedTech: true),
        new("Docker.DockerDesktop", "Docker Desktop", "dev", "Chạy container Docker trên Windows WSL2", "Container platform for Windows WSL2"),
        new("Postman.Postman", "Postman", "dev", "Công cụ kiểm thử REST / GraphQL API", "API development & testing client", RecommendedDev: true),
        new("dbeaver.dbeaver", "DBeaver Community", "dev", "Quản lý cơ sở dữ liệu SQL (MySQL, Postgres, SQrút gọn...)", "Universal open-source database client"),
        new("WinSCP.WinSCP", "WinSCP", "dev", "Truyền tệp SFTP / FTP / SCP bảo mật tới máy chủ", "Popular SFTP, FTP & SCP client for Windows", RecommendedTech: true),
        new("PuTTY.PuTTY", "PuTTY", "dev", "Kết nối SSH / Telnet / cổng nối tiếp gọn nhẹ cho quản trị mạng", "Lightweight SSH, Telnet & Serial console"),
    };

    public static IEnumerable<SoftwarePackage> Filter(string categoryKey, string? searchText)
    {
        IEnumerable<SoftwarePackage> q = Catalog;
        if (!string.IsNullOrWhiteSpace(categoryKey) && !categoryKey.Equals("all", StringComparison.OrdinalIgnoreCase))
            q = q.Where(p => p.CategoryKey.Equals(categoryKey, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            string s = searchText.Trim();
            q = q.Where(p =>
                p.Name.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                p.Id.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                p.DescriptionVi.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                p.DescriptionEn.Contains(s, StringComparison.OrdinalIgnoreCase));
        }
        return q;
    }

    public static async Task<(bool Available, string Version)> CheckWingetAvailableAsync()
    {
        if (!OperatingSystem.IsWindows())
            return (false, "Not Windows");

        try
        {
            var psi = new ProcessStartInfo("winget.exe", "--version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using var proc = Process.Start(psi);
            if (proc == null) return (false, "");
            string output = (await proc.StandardOutput.ReadToEndAsync().ConfigureAwait(false)).Trim();
            await proc.WaitForExitAsync().ConfigureAwait(false);
            return (proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(output), output);
        }
        catch
        {
            return (false, "");
        }
    }

    public static async Task<(int Succeeded, int Failed)> InstallPackagesAsync(
        IReadOnlyList<(string Id, string Name)> packages,
        IProgress<string>? log,
        IProgress<(int Done, int Total, string Current)>? progress,
        CancellationToken ct)
    {
        int ok = 0, fail = 0;
        for (int i = 0; i < packages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (id, name) = packages[i];
            progress?.Report((i, packages.Count, name));
            log?.Report($"==> [{i + 1}/{packages.Count}] Installing {name} ({id})...");

            int code = await RunWingetCommandAsync(
                new[] { "install", "--id", id, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" },
                log, ct).ConfigureAwait(false);

            if (code == 0 || code == -1978335189) // 0 = OK, 0x8A15002B = already installed & up to date
            {
                ok++;
                log?.Report($"    [OK] {name}");
            }
            else
            {
                fail++;
                log?.Report($"    [FAIL] {name} (exit code {code})");
            }
        }
        progress?.Report((packages.Count, packages.Count, ""));
        return (ok, fail);
    }

    public enum ReadKind { Search, Upgrades, Installed }
    public sealed class ScanException(string reason,int? code=null):Exception(reason)
    {
        public string Reason {get;}=reason;
        public int? ExitCode {get;}=code;
        public string LocalizedMessage(bool vi) => Reason switch
        {
            "exit" => vi?$"winget kết thúc với mã {ExitCode}. Chưa xác minh kết quả.":$"winget exited with code {ExitCode}. Results unverified.",
            "format" => vi?"Không xác minh được định dạng kết quả hoặc nguồn winget.":"winget output format or source could not be verified.",
            _ => vi?"Không chạy được winget. Kiểm tra bộ cài ứng dụng và nguồn dữ liệu.":"Unable to run winget. Check App Installer and its sources."
        };
    }
    public static List<WingetSearchItem> ParseVerifiedScan(ReadKind kind,int exitCode,string output,string error,CancellationToken ct=default)
    {
        ct.ThrowIfCancellationRequested();
        if(exitCode!=0)throw new ScanException("exit",exitCode);
        // A successful process with a source warning or unrecognized/empty output is not verified.
        if(!string.IsNullOrWhiteSpace(error)||string.IsNullOrWhiteSpace(output)||
            output.Split('\n').Any(l=>Regex.IsMatch(l.Trim(),@"^(Failed (when|to)|An unexpected error|Error:|A source error)",RegexOptions.IgnoreCase)))
            throw new ScanException("format");
        var rows=ParseWingetTable(output,kind==ReadKind.Upgrades);
        if(rows.Count>0)
        {
            if(kind==ReadKind.Upgrades&&rows.Any(x=>string.IsNullOrWhiteSpace(x.AvailableVersion)))throw new ScanException("format");
            ct.ThrowIfCancellationRequested();return rows;
        }
        var lines=output.Replace("\r","").Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0).ToArray();
        // Recognize explicit successful no-match/no-upgrade statements only; other locales/formats remain unverified, not empty.
        string[] emptyStatements=kind switch{
            ReadKind.Upgrades=>new[]{"No applicable update found.","No available upgrade found.","No applicable upgrade found.","No installed package found matching input criteria."},
            ReadKind.Search=>new[]{"No package found matching input criteria.","No packages found matching input criteria."},
            _=>new[]{"No installed package found matching input criteria."}};
        if(lines.Any(l=>emptyStatements.Contains(l,StringComparer.OrdinalIgnoreCase))&&
            !lines.Any(l=>l.Contains("failed",StringComparison.OrdinalIgnoreCase)||l.Contains("error",StringComparison.OrdinalIgnoreCase)))
            {ct.ThrowIfCancellationRequested();return rows;}
        throw new ScanException("format");
    }
    private static async Task<List<WingetSearchItem>> ReadAsync(ReadKind kind,string[] args,CancellationToken ct)
    {
        if(!OperatingSystem.IsWindows())throw new ScanException("launch");
        var (exitCode,output,error)=await CaptureWingetOutputAsync(args,ct).ConfigureAwait(false);
        return ParseVerifiedScan(kind,exitCode,output,error,ct);
    }
    public static Task<List<WingetSearchItem>> SearchOnlineAsync(string query,CancellationToken ct)
        =>string.IsNullOrWhiteSpace(query)?Task.FromResult(new List<WingetSearchItem>()):
          ReadAsync(ReadKind.Search,new[]{"search",query.Trim(),"--accept-source-agreements","--disable-interactivity","-n","40"},ct);
    public static Task<List<WingetSearchItem>> ListUpgradesAsync(CancellationToken ct)
        =>ReadAsync(ReadKind.Upgrades,new[]{"upgrade","--accept-source-agreements","--disable-interactivity"},ct);
    public static Task<List<WingetSearchItem>> ListInstalledAsync(CancellationToken ct)
        =>ReadAsync(ReadKind.Installed,new[]{"list","--accept-source-agreements","--disable-interactivity"},ct);

    public static Task<int> UpgradeAllAsync(IProgress<string>? log, CancellationToken ct) =>
        RunWingetCommandAsync(new[] { "upgrade", "--all", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" }, log, ct);

    public static Task<int> UpgradePackageAsync(string id, IProgress<string>? log, CancellationToken ct) =>
        RunWingetCommandAsync(new[] { "upgrade", "--id", id, "-e", "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" }, log, ct);

    public static Task<int> UninstallPackageAsync(string id, IProgress<string>? log, CancellationToken ct) =>
        RunWingetCommandAsync(new[] { "uninstall", "--id", id, "-e", "--silent", "--disable-interactivity" }, log, ct);

    public static Task<int> ExportInstalledJsonAsync(string filePath, IProgress<string>? log, CancellationToken ct) =>
        RunWingetCommandAsync(new[] { "export", "-o", filePath, "--accept-source-agreements" }, log, ct);

    public static Task<int> ImportInstalledJsonAsync(string filePath, IProgress<string>? log, CancellationToken ct) =>
        RunWingetCommandAsync(new[] { "import", "-i", filePath, "--accept-package-agreements", "--accept-source-agreements" }, log, ct);

    /// <summary>
    /// Parses fixed-width or whitespace-delimited tabular output from `winget search / upgrade / list`.
    /// </summary>
    public static List<WingetSearchItem> ParseWingetTable(string rawOutput, bool hasAvailableColumn)
    {
        var items = new List<WingetSearchItem>();
        if (string.IsNullOrWhiteSpace(rawOutput)) return items;

        var lines = rawOutput.Replace("\r", "").Split('\n');
        int sepIdx = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (Regex.IsMatch(lines[i].Trim(), @"^-{10,}$"))
            {
                sepIdx = i;
                break;
            }
        }
        if (sepIdx < 0) return items;

        // Detect header column starts when available (handles long names with only 1 space before ID)
        int idCol = -1, verCol = -1, availCol = -1, srcCol = -1;
        if (sepIdx > 0)
        {
            string hdr = lines[sepIdx - 1];
            idCol = hdr.IndexOf("Id", StringComparison.OrdinalIgnoreCase);
            verCol = hdr.IndexOf("Version", StringComparison.OrdinalIgnoreCase);
            availCol = hdr.IndexOf("Available", StringComparison.OrdinalIgnoreCase);
            srcCol = hdr.IndexOf("Source", StringComparison.OrdinalIgnoreCase);
        }

        for (int i = sepIdx + 1; i < lines.Length; i++)
        {
            string rawLine = lines[i];
            string line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (line.StartsWith("The following", StringComparison.OrdinalIgnoreCase) ||
                line.EndsWith("upgrades available.", StringComparison.OrdinalIgnoreCase) ||
                line.EndsWith("installed.", StringComparison.OrdinalIgnoreCase))
                continue;

            string name = "", id = "", ver = "", avail = "";
            if (idCol > 0 && verCol > idCol && rawLine.Length > verCol)
            {
                name = rawLine[..Math.Min(idCol, rawLine.Length)].Trim();
                id = rawLine[idCol..Math.Min(verCol, rawLine.Length)].Trim();
                int verEnd = (hasAvailableColumn && availCol > verCol) ? availCol : (srcCol > verCol ? srcCol : rawLine.Length);
                ver = rawLine[verCol..Math.Min(verEnd, rawLine.Length)].Trim();
                if (hasAvailableColumn && availCol > verCol && rawLine.Length > availCol)
                {
                    int availEnd = srcCol > availCol ? srcCol : rawLine.Length;
                    avail = rawLine[availCol..Math.Min(availEnd, rawLine.Length)].Trim();
                }
            }

            if (string.IsNullOrWhiteSpace(id) || id.Contains(' '))
            {
                var cols = Regex.Split(line, @"\s{2,}");
                if (cols.Length < 3) continue;
                name = cols[0].Trim();
                id = cols[1].Trim();
                ver = cols[2].Trim();
                avail = hasAvailableColumn && cols.Length >= 4 ? cols[3].Trim() : "";
            }

            if (string.IsNullOrWhiteSpace(id) || id.Contains(' ')) continue;
            items.Add(new WingetSearchItem(name, id, ver, avail));
        }

        return items;
    }

    private static async Task<(int ExitCode,string Output,string Error)> CaptureWingetOutputAsync(string[] args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("winget.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc == null) throw new ScanException("launch");

            using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
            var outTask = proc.StandardOutput.ReadToEndAsync(ct);
            var errTask = proc.StandardError.ReadToEndAsync(ct);
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return (proc.ExitCode,outTask.Result,errTask.Result);
        }
        catch(OperationCanceledException){throw;}
        catch(ScanException){throw;}
        catch{ct.ThrowIfCancellationRequested();throw new ScanException("launch");}
    }

    private static async Task<int> RunWingetCommandAsync(string[] args, IProgress<string>? log, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            log?.Report("winget is only supported on Windows 10/11.");
            return -1;
        }

        try
        {
            var psi = new ProcessStartInfo("winget.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc == null) return -1;

            using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });

            var outTask = Task.Run(async () =>
            {
                while (!proc.StandardOutput.EndOfStream)
                {
                    string? line = await proc.StandardOutput.ReadLineAsync().ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        string cleaned = CleanWingetProgressLine(line);
                        if (!string.IsNullOrWhiteSpace(cleaned))
                            log?.Report(cleaned);
                    }
                }
            }, CancellationToken.None);

            var errTask = Task.Run(async () =>
            {
                while (!proc.StandardError.EndOfStream)
                {
                    string? line = await proc.StandardError.ReadLineAsync().ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(line))
                        log?.Report("[ERR] " + line.Trim());
                }
            }, CancellationToken.None);

            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            return proc.ExitCode;
        }
        catch (OperationCanceledException)
        {
            log?.Report("[CANCELLED]");
            return -2;
        }
        catch (Exception ex)
        {
            log?.Report($"[ERROR] {ex.Message}");
            return -1;
        }
    }

    private static string CleanWingetProgressLine(string raw)
    {
        string s = raw.Replace("\r", "").Trim();
        // Filter out noisy single-character spinner frames (-, \, |, /)
        if (s.Length <= 2 && (s == "-" || s == "\\" || s == "|" || s == "/")) return "";
        return s;
    }
}


// Session-local read-only result gate. A newer request immediately invalidates previous selectable results.
public sealed class WingetReadState
{
    public enum Phase{Idle,Reading,Verified,Unverified,Cancelled}
    public long Generation{get;private set;}
    public Phase Status{get;private set;}
    public SoftwareCatalogService.ReadKind Kind{get;private set;}
    public IReadOnlyList<WingetSearchItem> Rows{get;private set;}=Array.Empty<WingetSearchItem>();
    public string ErrorCode{get;private set;}="";
    public int? ExitCode{get;private set;}
    public void Invalidate(){Generation++;Status=Phase.Idle;Rows=Array.Empty<WingetSearchItem>();ErrorCode="";ExitCode=null;}
    public long Begin(SoftwareCatalogService.ReadKind kind)
    {
        Kind=kind;Status=Phase.Reading;Rows=Array.Empty<WingetSearchItem>();ErrorCode="";ExitCode=null;return ++Generation;
    }
    public bool Complete(long generation,IReadOnlyList<WingetSearchItem> rows)
    {
        if(generation!=Generation||Status!=Phase.Reading)return false;
        Rows=rows.ToArray();Status=Phase.Verified;return true;
    }
    public bool Fail(long generation,bool cancelled,string reason="",int? code=null)
    {
        if(generation!=Generation||Status!=Phase.Reading)return false;
        Status=cancelled?Phase.Cancelled:Phase.Unverified;Rows=Array.Empty<WingetSearchItem>();ErrorCode=reason;ExitCode=code;return true;
    }
}
