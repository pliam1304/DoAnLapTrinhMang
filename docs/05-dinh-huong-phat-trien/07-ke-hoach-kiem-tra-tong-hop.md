---
id: ke-hoach-kiem-tra-tong-hop
title: Kế hoạch kiểm tra tổng hợp sau parallel
---

# Kế hoạch kiểm tra tổng hợp sau parallel

> **Archive note (11/12/2026).** Checklist này là kế hoạch/historical gate. Review tổng P2d2/T5 đã có kết luận `VERIFIED_LOCAL` trên HEAD `17a438e`; xem tracker và [final review report](../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-11-review-p2d2-final.md). P3/P4/P5 vẫn chưa được nghiệm thu.

Mục tiêu là tạo một kết luận có thể bàn giao: mỗi claim có code/docs/test/evidence tương ứng, provenance executor hay review độc lập, và giới hạn rõ. Tài liệu này là checklist review; **không phải lệnh chạy benchmark**.

## Cổng review bắt buộc

| Gate | Nội dung kiểm tra | Bằng chứng cần giữ | Điều kiện pass |
|---|---|---|---|
| G1 — baseline/build | Đọc branch/HEAD, SDK, solution/project, dirty protected files; chạy build phù hợp repo. | Command, exit code, warning/error, commit. | Build tái lập; không stage hoặc làm mất dirty cá nhân. |
| G2 — full tests | Chạy full suite một lần ở môi trường review; targeted test chỉ bổ sung cho finding. | Full output/count/thời gian; test log liên quan. | Không có test đỏ; không che flaky bằng lặp vô hạn. |
| G3 — protocol/auth | Kiểm handshake gate, ClientId/session/command/type/attempt, ACK trước auth và side effect. | Test + code path + mutation/regression nếu có. | Gói sai bị từ chối trước side effect; ACK accepted chỉ đúng owner/attempt. |
| G4 — retry/descriptor | Rà T3 và T5 caller; xác nhận T4 pure policy, T6 generation ownership, T7 accepted-ACK snapshot, F2 Stop/Clear/rollback primitive. | Review finding disposition; interleaving test deterministic; provenance `9f9b628`/`d488aab`, F2 report và draft dirty T5. | Không mở rộng VERIFIED ngoài scope; T5 chỉ chuyển sau auth/full-suite/integration và điều kiện caller F2. |
| G5 — network failure/concurrency | Loopback kiểm slow reader, half-open, disconnect/reconnect, stale ACK, concurrent targets; phân biệt timeout với write thành công. | Test output và giới hạn loopback. | Không báo Applied/Displayed/Shutdown chỉ vì write/ACK giả; một máy lỗi không giữ cả nhóm. |
| G6 — docs consistency | Đối chiếu tracker, handoff, bàn giao kỹ thuật, F01–F08, test logs, commit hashes và claim “đã nghiệm thu”. | Danh sách mismatch đã sửa hoặc ghi rõ. | Không có claim vượt evidence; VERIFIED chỉ dùng khi review độc lập chấp nhận. |
| G7 — environment readiness | Xác nhận OS, quyền, NIC, topology, firewall, số máy và dữ liệu test trước P4/P5. | Manifest do người dùng cung cấp; kế hoạch dừng/rollback. | Đủ điều kiện mới chạy OS thật/LAN; nếu thiếu ghi `BLOCKED_ENV`. |

## Kịch bản cần kiểm tra sau parallel

1. **Build/full tests:** xác minh baseline hiện tại, sau đó review targeted cho các finding retry. Không dùng thời gian unit test để suy ra hiệu năng.
2. **Endpoint/auth:** gửi handshake thiếu/sai, ACK sai ClientId/session/attempt, frame trước handshake và lệnh trùng; xác nhận registry/telemetry không đổi sai.
3. **Network failure:** peer im lặng, slow reader, đóng socket giữa register/write/ACK, reconnect cùng ClientId và ACK cũ đến muộn. Ghi rõ `Queued/Sent/Received/Applied/Failed/TimedOut`; không gộp thành “online”.
4. **Concurrency:** nhiều target đồng thời, retry khi pending/capacity đầy, close race ngay trước insert, duplicate LOCK/UNLOCK/ALERT. T4 là policy thuần; F2 primitive đã có evidence Stop/Clear/rollback nhưng `Allowed` đơn lẻ không phải reservation atomic.
5. **Docs consistency:** mỗi commit/evidence trong tracker phải khớp log và file bàn giao; tách executor evidence khỏi independent acceptance; rà các câu vô tình gán retry/TLS/30 máy thành yêu cầu giảng viên.

## Chuẩn bị từ phía người dùng (chỉ khi cần OS/LAN thật)

Trước khi chạy P4/P5, người dùng cần cung cấp hoặc xác nhận: máy/VM Windows đích và quyền quản trị phù hợp; một NIC/LAN dây cùng broadcast domain; topology, firewall và cổng UDP/TCP/HTTP; số Agent thật (1→10→30); resolution/FPS/quality; dữ liệu tài khoản/test; khoảng thời gian đo và cách dừng an toàn. Không dùng máy phát triển đang làm việc để thử khóa input hoặc shutdown.

Nếu chưa có Windows/LAN/30 máy hoặc quyền OS, ghi `BLOCKED_ENV`; không thay bằng loopback, simulator hay ước lượng payload rồi gọi là nghiệm thu. Không chạy benchmark trong lượt review tài liệu này.

## Quy tắc kết luận

- `VERIFIED` chỉ khi có review độc lập, phạm vi và evidence cụ thể.
- `IMPLEMENTED_UNREVIEWED` giữ nguyên cho kết quả executor chưa được đọc lại; draft dirty chưa commit ghi provenance là draft, không gọi “commit đã nghiệm thu”.
- Finding có reproducer nhưng chưa sửa là `FIX_REQUIRED`; thiếu môi trường là `BLOCKED_ENV`; chưa có triển khai là `NOT_STARTED`.
- Báo cáo cuối phải nêu commit/HEAD, command, count, môi trường, provenance và limitations cho từng gate; không dùng phần trăm cảm tính.
- Các cải tiến retry/TLS/benchmark là cải tiến nội bộ. Chức năng bắt buộc của môn học phải được đối chiếu theo đặc tả và minh chứng riêng, không nâng scope vì checklist này.

Tài liệu trạng thái tương ứng: [06-trang-thai-ban-giao-hien-tai.md](06-trang-thai-ban-giao-hien-tai.md). Sau khi hoàn tất review tổng, cập nhật tracker/log theo quy ước của repo bằng một lượt riêng; không sửa lịch sử hoặc các file dirty cá nhân trong quá trình kiểm tra.
