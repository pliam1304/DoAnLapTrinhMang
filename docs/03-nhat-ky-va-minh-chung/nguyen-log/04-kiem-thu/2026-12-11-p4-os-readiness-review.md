# P4 OS readiness review — 2026-12-11

## Kết luận

P4 chưa nghiệm thu. `ScreenCaptureService` chỉ gọi `/usr/sbin/screencapture` trên macOS khi `AllowRealOsCapture=true`; nền tảng khác trả về `null` và dùng desktop JPEG mô phỏng. `RemoteControlExecutor` giữ trạng thái khóa, alert và shutdown/countdown trong tiến trình nhưng chưa chứng minh hook khóa input, popup native hoặc lịch tắt máy trên Windows.

Đây là giới hạn thực tế cần kiểm trên máy đích, không được trình bày desktop mô phỏng như màn hình thật hay ACK state như tác động OS đã thành công.

## Bằng chứng đã đọc

- Capture fallback có điều kiện `RuntimeInformation.IsOSPlatform(OSPlatform.OSX)` và gọi `screencapture`/`sips`.
- `RemoteControlExecutor` có dedup, ACK, fail-safe và countdown; các hành vi này là policy/runtime state, chưa phải bằng chứng Windows API đã tác động.
- Full suite local sau các thay đổi mạng/bảo mật hiện đạt **258/258 pass**; không có test Windows OS thật.

## Checklist cần chạy trên Windows thật

1. Windows 10/11, quyền Agent, session tương tác và màn hình đang mở; ghi SDK/runtime, resolution, DPI, GPU/RDP.
2. Capture: bật cờ thật, kiểm ảnh có counter thay đổi, kích thước/quality, lỗi quyền và ảnh cuối; không chấp nhận simulated frame.
3. Lock/unlock: dùng máy test riêng, xác minh chuột/bàn phím bị khóa rồi mở lại; rút mạng và kiểm fail-safe unlock; có đường mở khóa cục bộ.
4. Alert: popup native có title/message/severity, trả ACK chỉ sau khi hiển thị đúng; kiểm cancel/đóng cửa sổ và timeout.
5. Shutdown: chỉ dry-run trước; sau khi có quyền và máy test riêng mới schedule/cancel, đối chiếu thời gian; không dùng máy phát triển hiện tại.
6. Ghi `Applied`/`Failed` theo tác động OS; không biến việc gửi TCP thành thành công tác vụ.

## Quyết định triển khai

Chưa thêm P/Invoke Windows trong lượt này vì chưa chốt API/quyền/session đích và không thể xác minh an toàn trên macOS. Bước code tiếp theo cần một Windows seam/adapter có capability rõ ràng, test mock cho lỗi quyền và integration test trên máy test; không bật tác động thật mặc định.
