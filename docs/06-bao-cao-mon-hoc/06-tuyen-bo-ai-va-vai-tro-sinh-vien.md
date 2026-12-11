# Tuyên bố AI và vai trò sinh viên

## Đoạn đưa vào báo cáo

Nhóm có sử dụng AI trong quá trình phát triển đồ án. Sinh viên đề xuất ý tưởng cốt lõi, xác định yêu cầu và phạm vi, tổ chức kế hoạch, giao việc và giám sát tiến độ như người quản lý dự án (PM). AI hỗ trợ đọc source, đề xuất giải pháp, sinh/sửa một phần code, tạo test, review và soạn tài liệu. Sinh viên chịu trách nhiệm cuối cùng về quyết định kỹ thuật, phần mã được chấp nhận, kết quả kiểm thử và nội dung báo cáo; đồng thời phải hiểu, giải thích và kiểm chứng các phần có AI hỗ trợ.

## Khai báo cụ thể trước khi nộp

| Hoạt động | Vai trò sinh viên | Hỗ trợ AI | Bằng chứng nên lưu |
|---|---|---|---|
| Ý tưởng cốt lõi | Đặt bài toán phòng máy, phạm vi khoảng 30 máy | Phản biện, gợi ý nâng cao | Yêu cầu gốc, lịch sử quyết định |
| Kế hoạch | Chia phase, ưu tiên, phân công, chấp nhận kết quả | Đề xuất task/tiêu chí | Tracker và nhật ký |
| Code | Quyết định tích hợp, hiểu thay đổi | Sinh/sửa code và giải thích | Diff/commit, danh sách file |
| Kiểm thử | Chọn môi trường, nghiệm thu chức năng | Viết/chạy test tự động, phân tích lỗi | Lệnh, log, baseline và review |
| Báo cáo | Kiểm nội dung, điền minh chứng, bảo vệ | Draft README, QA, sơ đồ, Word | Bản được nhóm xác nhận |

Công cụ đã tham gia trong phiên làm việc: WorkBuddy, OpenCode, Codex/subagent; Graphify dùng cho phân tích source. Xác nhận lại với thành viên trước khi dùng danh sách này như tuyên bố chính thức. Không kê model/version hoặc tỷ lệ AI nếu chưa có dữ liệu đáng tin cậy.

## Trả lời khi giảng viên hỏi

“Có, nhóm sử dụng AI và công khai trong báo cáo. Ý tưởng và phạm vi do sinh viên đặt ra; nhóm quản lý task, xem xét giải pháp và chịu trách nhiệm kết quả. AI có hỗ trợ cả code/test/tài liệu, vì vậy nhóm không nhận toàn bộ mã là tự viết. Để chứng minh hiểu, nhóm có thể giải thích framing TCP, discovery UDP, ACK/retry và tái hiện một ca lỗi cùng cách xử lý.”

## Việc nhóm phải xác nhận

- Thành viên nào phụ trách quyết định, module và minh chứng nào.
- Phần đã review/chạy thật; phần mới chỉ mô phỏng hoặc dùng kết quả agent báo lại.
- Chính sách môn học về AI; không dùng vai trò PM để miễn trách nhiệm học và bảo vệ code.
- Loại bỏ secrets và dữ liệu riêng tư khỏi prompt/log công khai; xác nhận nguồn thư viện, giấy phép và trích dẫn khi dùng nội dung ngoài dự án.

Đại diện nhóm xác nhận: [Họ tên, ngày]. Thành viên đồng thuận: [Danh sách].
