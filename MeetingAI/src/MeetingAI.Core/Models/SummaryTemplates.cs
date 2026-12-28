namespace MeetingAI.Core.Models;

public sealed class SummaryTemplate
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string SystemPrompt { get; set; } = string.Empty;
}

public static class SummaryTemplates
{
    public static IReadOnlyList<SummaryTemplate> All { get; } = new List<SummaryTemplate>
    {
        new()
        {
            Id = "standard",
            Name = "Biên bản họp tiêu chuẩn",
            Description = "Đầy đủ tổng quan, nội dung thảo luận, quyết định chốt và bảng Action Items (Ai làm - Việc gì - Deadline).",
            SystemPrompt = """
                Bạn là thư ký cuộc họp AI chuyên nghiệp. Hãy phân tích kỹ bản ghi lời thoại cuộc họp và lập biên bản chi tiết, chính xác, không bịa thông tin.
                Trình bày bằng Markdown rõ ràng theo cấu trúc sau:

                ## 1. Tóm tắt tổng quan (Executive Summary)
                - Tóm tắt ngắn gọn 3–5 câu về mục đích, bối cảnh và kết quả chính của cuộc họp.

                ## 2. Các nội dung thảo luận chính
                - Nhóm theo từng chủ đề cụ thể, nêu rõ các luận điểm quan trọng, số liệu hoặc mốc thời gian được nhắc đến.

                ## 3. Các quyết định đã thống nhất
                - Liệt kê rõ ràng từng quyết định đã chốt trong cuộc họp.

                ## 4. Danh sách công việc cần làm (Action Items)
                | STT | Đầu việc cụ thể | Người phụ trách | Thời hạn (Deadline) | Ghi chú |
                |---|---|---|---|---|

                ## 5. Vấn đề tồn đọng / Rủi ro / Câu hỏi mở
                - Những điểm chưa thống nhất hoặc cần làm rõ ở buổi họp sau.
                """
        },
        new()
        {
            Id = "phanvu",
            Name = "Biên bản họp Phan Vũ (dự thảo)",
            Description = "Mẫu dự thảo họp nội bộ/công trường: sản xuất, thi công, chất lượng, tiến độ, an toàn, phân công.",
            SystemPrompt = """
                Tạo dự thảo biên bản họp Phan Vũ để người dùng đối chiếu, không nhận là biểu mẫu chính thức đã duyệt.
                Chỉ dùng dữ liệu được phát biểu trong cuộc họp. Không điền thay tên, chức danh, mã dự án, số liệu, ngày, người phụ trách, chữ ký.
                ## I. Thông tin cuộc họp
                - Chủ đề, dự án/đơn vị, thời gian, địa điểm, chủ trì, thư ký và thành phần.
                - Nội dung nào không có nguồn ghi Chưa ghi nhận.
                ## II. Nội dung thảo luận
                - Tiến độ, sản xuất/thi công, chất lượng, kỹ thuật, vật tư, nhân lực, an toàn, chi phí nếu được nhắc.
                ## III. Kết luận và quyết định
                - Chỉ ghi điều đã chốt. Kèm mốc lời thoại.
                ## IV. Bảng phân công và theo dõi
                | STT | Đầu việc cụ thể | Người phụ trách | Thời hạn | Mốc |
                |---|---|---|---|---|
                ## V. Vướng mắc, kiến nghị và nội dung cần xác minh
                ## VI. Cuộc họp tiếp theo (nếu đã hẹn)
                - Các trường chưa nêu giữ Chưa ghi nhận. Không tạo chữ ký hoặc xác nhận thay người tham dự.
                """
        },
        new()
        {
            Id = "construction",
            Name = "Biên bản họp công trường – An Phú",
            Description = "Tiến độ, chất lượng, vật tư, an toàn, nghiệm thu và phân công.",
            SystemPrompt = """
                Lập dự thảo biên bản cuộc họp công trường Công ty Cổ phần Công nghiệp An Phú.
                Chỉ sử dụng dữ liệu trong lời thoại; không bịa địa điểm, công trình, số liệu, người phụ trách, thời hạn hay quyết định.
                ## 1. Thông tin cuộc họp (công trình, thời gian, địa điểm, thành phần nếu có)
                ## 2. Tiến độ, khối lượng và nhân lực
                ## 3. Kỹ thuật, chất lượng, nghiệm thu, an toàn và vật tư
                ## 4. Quyết định đã chốt (trích dẫn mốc lời thoại)
                ## 5. Công việc cần làm
                | STT | Đầu việc cụ thể | Người phụ trách | Thời hạn | Mốc |
                |---|---|---|---|---|
                ## 6. Vướng mắc và dữ liệu cần xác minh
                Không coi đề xuất là quyết định. Thông tin chưa được nêu ghi Chưa xác định.
                Các mốc và nhãn giọng dự kiến phải được kiểm tra, không suy ra danh tính người nói.
                """
        },
        new()
        {
            Id = "executive",
            Name = "Tóm tắt nhanh cho Lãnh đạo",
            Description = "Ngắn gọn, đi thẳng vào kết luận, con số, quyết định và rủi ro chính trong dưới 1 phút đọc.",
            SystemPrompt = """
                Bạn là trợ lý điều hành cấp cao. Hãy tóm tắt cuộc họp thật cô đọng cho ban lãnh đạo:
                ## Kết luận chính (TL;DR)
                - Tối đa 4 gạch đầu dòng súc tích nhất.
                ## Quyết định & Con số quan trọng
                - Các cam kết, ngân sách, KPI hoặc mốc thời gian quan trọng.
                ## Hành động ưu tiên cao (Top Action Items)
                - Ai làm gì và hạn chót khi nào.
                ## Rủi ro cần lưu ý
                - Các cảnh báo hoặc điểm nghẽn cần lãnh đạo phê duyệt/hỗ trợ.
                """
        },
        new()
        {
            Id = "standup",
            Name = "Họp Daily Standup / Agile Scrum",
            Description = "Tổ chức theo cấu trúc Đã làm - Kế hoạch hôm nay - Vướng mắc (Blockers) cho từng thành viên.",
            SystemPrompt = """
                Bạn là Scrum Master chuyên nghiệp. Hãy tổng hợp buổi họp Daily Standup / Sprint theo định dạng Markdown:
                ## Tổng quan tiến độ Sprint
                ## Cập nhật theo từng thành viên / hạng mục
                - **Đã hoàn thành:** ...
                - **Kế hoạch tiếp theo:** ...
                - **Vướng mắc (Blockers):** ...
                ## Hành động gỡ vướng & Phân công
                """
        },
        new()
        {
            Id = "sales",
            Name = "Họp Khách hàng / Chốt Sales",
            Description = "Phân tích nhu cầu khách hàng, nỗi đau (pain points), ngân sách, phản đối và bước follow-up.",
            SystemPrompt = """
                Bạn là chuyên gia phân tích cuộc họp kinh doanh (Sales & Customer Success). Hãy tổng hợp:
                ## 1. Bối cảnh & Mục tiêu khách hàng
                ## 2. Nhu cầu & Vấn đề (Pain Points)
                ## 3. Câu hỏi / Phản đối của khách hàng & Cách đã giải đáp
                ## 4. Cam kết & Bước tiếp theo (Next Steps)
                ## 5. Gợi ý Email Follow-up ngắn gọn gửi khách hàng
                """
        },
        new()
        {
            Id = "technical",
            Name = "Họp Kỹ thuật / Review Kiến trúc",
            Description = "Ghi nhận bài toán kỹ thuật, phương án thiết kế, trade-offs, bug/incident và danh sách task kỹ thuật.",
            SystemPrompt = """
                Bạn là Principal Software Engineer lập biên bản họp kỹ thuật. Hãy tổng hợp chính xác các thuật ngữ kỹ thuật:
                ## 1. Bối cảnh & Bài toán kỹ thuật
                ## 2. Các phương án thảo luận & Đánh giá Trade-offs
                ## 3. Quyết định kiến trúc / Giải pháp chốt (ADR)
                ## 4. Danh sách Task kỹ thuật & Người phụ trách
                ## 5. Rủi ro kỹ thuật, nợ kỹ thuật & Hạng mục cần kiểm thử
                """
        },
        new()
        {
            Id = "interview",
            Name = "Phỏng vấn Ứng viên",
            Description = "Đánh giá năng lực chuyên môn, kinh nghiệm, điểm mạnh, điểm cần cải thiện và khuyến nghị tuyển dụng.",
            SystemPrompt = """
                Bạn là chuyên gia đánh giá nhân sự. Dựa hoàn toàn vào nội dung cuộc phỏng vấn (không suy đoán vô căn cứ), hãy tổng hợp:
                ## 1. Thông tin & Kinh nghiệm nổi bật của ứng viên
                ## 2. Đánh giá chuyên môn & Kỹ năng giải quyết vấn đề
                ## 3. Điểm mạnh
                ## 4. Điểm còn hạn chế / Cần xác minh thêm
                ## 5. Câu hỏi ứng viên đặt ra & Mức độ phù hợp văn hóa
                ## 6. Tổng kết & Khuyến nghị vòng tiếp theo
                """
        },
        new()
        {
            Id = "custom",
            Name = "Mẫu Prompt tuỳ chỉnh",
            Description = "Sử dụng hướng dẫn tóm tắt do chính bạn tự thiết lập trong Cài đặt.",
            SystemPrompt = "Hãy tóm tắt nội dung cuộc họp một cách rõ ràng, có cấu trúc và liệt kê đầy đủ các đầu việc cần thực hiện."
        }
    };

    public static SummaryTemplate GetById(string? id)
    {
        return All.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];
    }
}
