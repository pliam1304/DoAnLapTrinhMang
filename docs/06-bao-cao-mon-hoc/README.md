# Bộ tài liệu chuẩn bị báo cáo môn Lập trình mạng

Bộ này phục vụ học, soạn sơ đồ và báo cáo theo giả định hệ thống hoàn thiện. Trước khi nộp, đối chiếu trạng thái source và minh chứng; điền tên nhóm, MSSV, lớp, giảng viên, commit và kết quả nghiệm thu thật. Không sử dụng mô tả mục tiêu như chứng nhận đã chạy Windows/LAN.

## Đọc theo thứ tự

1. [Tổng quan chức năng](01-tong-quan-chuc-nang.md): nắm bài toán, vai trò các thành phần và phạm vi.
2. [Chi tiết chức năng và luồng](02-chi-tiet-chuc-nang.md): hiểu cách gửi/nhận, xử lý lỗi và tiêu chí đạt.
3. [40 câu hỏi ôn tập và bảo vệ](03-cau-hoi-on-tap-va-bao-ve.md): luyện giải thích bằng lời của từng thành viên.
4. [Nội dung sơ đồ](04-noi-dung-so-do.md): Mermaid và mô tả để dựng sơ đồ thuyết trình.
5. [Nội dung báo cáo Word](05-noi-dung-bao-cao-word.md): nguồn biên tập; [bản MS Word](bao-cao-do-an-lap-trinh-mang.docx) để hoàn thiện và nộp.
6. [Tuyên bố AI](06-tuyen-bo-ai-va-vai-tro-sinh-vien.md): phạm vi hỗ trợ, trách nhiệm sinh viên và ô xác nhận.

## Đối chiếu yêu cầu giảng viên

| Yêu cầu | Vị trí trong báo cáo Word |
|---|---|
| Kiến trúc tổng thể | Mục 2, bổ trợ mục 4 |
| Công nghệ/nền tảng | Mục 3 |
| Chức năng chính | Mục 5; kết quả thực tế điền mục 6 |
| Tuyên bố sử dụng AI | Mục 7 |

## Chuẩn bị thuyết trình

Mỗi thành viên cần tự vẽ lại luồng discovery, đọc một khung TCP và giải thích trường hợp “Agent thực thi nhưng ACK bị mất”. Thử giải thích bằng ví dụ ba máy trước khi dùng thuật ngữ. Người phụ trách OS phải phân biệt thành công gửi lệnh, ACK và tác động OS thật.

Phân công gợi ý: một người giới thiệu kiến trúc/UDP, một người TCP/JPEG, một người control/ACK/lỗi, một người demo và ghi kết quả. Đây là gợi ý, không phải phân công đã xác nhận của nhóm.

Trước ngày nộp: mở Word kiểm font và ngắt trang; điền thông tin bìa; xác nhận tuyên bố AI; đính kèm ảnh sơ đồ và minh chứng nếu giảng viên yêu cầu; tổng duyệt kịch bản trong docs/04-ban-giao/07-kich-ban-demo-thuyet-trinh.md. Với mục chưa nghiệm thu, đổi câu kết luận cho đúng thay vì điền kết quả giả.
