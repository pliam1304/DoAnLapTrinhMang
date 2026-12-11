---
id: kich-ban-demo-local-5-7-phut
title: Kịch bản demo simulated/local 5–7 phút
---

# Kịch bản demo simulated/local — 5–7 phút

Mục tiêu: chứng minh đường mạng và trạng thái trong môi trường an toàn. Demo này **không** là nghiệm thu LAN, OS thật hay benchmark.

## Chuẩn bị

- Máy có .NET SDK phù hợp; terminal tại repo; không dùng credential thật.
- Kiểm tra cổng local `5050`, `8888`, `9999` không bị chiếm.
- Dùng `PHONGMAY_CLUSTER_KEY` demo riêng, `PHONGMAY_ALLOW_REAL_SHUTDOWN=false` và `PHONGMAY_ALLOW_OS_CAPTURE=false`.
- Server đã có `LabSimulatorService`; không chạy thêm `QuanLyPhongMay.Agent --simulate` cùng ID nếu không chủ ý thay thế phiên.

### Lệnh tái lập local safe

Từ thư mục repository, mở hai terminal. Terminal A:

```bash
cd /Users/caotiendattx/Developer/DoAnLapTrinhMang
export PHONGMAY_CLUSTER_KEY=phongmay-demo-local-only
export PHONGMAY_ALLOW_REAL_SHUTDOWN=false
export PHONGMAY_ALLOW_OS_CAPTURE=false
export PHONGMAY_DEFAULT_SIMULATED_COUNT=3
export PHONGMAY_MASK_HOST_IDENTITY=true
dotnet build src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj --no-restore --nologo
dotnet run --project src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj --no-restore --no-launch-profile
```

Mở `http://127.0.0.1:5050`. Server tự tạo Host Agent và 3 Agent mô phỏng in-process. Đây là socket local thật cho TCP/HTTP; endpoint loopback được preseed nên không phải bằng chứng UDP self-discovery.

Terminal B chỉ dùng khi muốn kiểm tra API read-only hoặc xem log; không cần chạy Agent thứ hai. Nếu cần chạy Agent ngoài tiến trình, đặt `PHONGMAY_DEFAULT_SIMULATED_COUNT=0` trước khi khởi động Server rồi chạy:

```bash
export PHONGMAY_CLUSTER_KEY=phongmay-demo-local-only
export PHONGMAY_ALLOW_REAL_SHUTDOWN=false
export PHONGMAY_ALLOW_OS_CAPTURE=false
dotnet run --project src/QuanLyPhongMay.Agent/QuanLyPhongMay.Agent.csproj --no-restore -- --simulate 3 --server 127.0.0.1
```

Lệnh `--server 127.0.0.1` là manual/direct fallback, không dùng để claim UDP discovery.

## Timeline

| Thời gian | Thao tác | Điều cần nói |
|---:|---|---|
| 0:00–0:40 | Giới thiệu 3 project và 3 kênh UDP/TCP/HTTP | Đây là topology local/simulated, không phải 30 máy LAN. |
| 0:40–1:30 | Bật Server, mở Dashboard; dùng simulator in-process (hoặc Agent ngoài tiến trình theo tùy chọn trên) | Thấy Agent/handshake và telemetry; local path có thể direct loopback, không gọi đây là UDP self-discovery. |
| 1:30–2:20 | Chọn workstation, quan sát JPEG frame và FPS/telemetry | JPEG/framing và frame-slot; không tuyên bố capture Windows thật. |
| 2:20–3:20 | Gửi LOCK rồi UNLOCK; gửi ALERT | Quan sát command/ACK/telemetry; executor hiện có trạng thái/overlay, không chứng minh hook OS. |
| 3:20–4:00 | Gửi SHUTDOWN ở Safe Mode rồi CANCEL | Countdown/cancel logic; không có shutdown OS vì flag an toàn tắt. |
| 4:00–5:00 | Đóng Agent/peer hoặc ngắt session; quan sát ping/session/fail-safe | Heartbeat/cleanup; fail-safe là logic Agent, không phải bằng chứng mọi OS hook. |
| 5:00–6:00 | Với descriptor đã hết hạn, gọi retry local; quan sát `Attempt=1`, ACK/cache | Retry explicit, idempotency/attempt; không exactly-once qua crash/restart. |
| 6:00–7:00 | Mở báo cáo test và giới hạn | `222/222` là test local; P3/P4/P5 chưa nghiệm thu; UDP LAN cần checklist riêng. |

## Checklist nếu giảng viên yêu cầu chứng minh UDP self-discovery

Đây là acceptance khác với demo local trên:

1. Chuẩn bị hai host cùng subnet: một Server và một workstation Agent; không dùng simulator in-process.
2. Đặt cùng `PHONGMAY_CLUSTER_KEY` trên hai host; không dùng key rỗng. Mở firewall inbound UDP `9999` và TCP `8888` trên host phù hợp.
3. Chạy Agent không có `--server` hoặc địa chỉ manual; không kết luận từ lần nối loopback ban đầu.
4. Ghi lại Server phát `DISCOVER`, Agent nhận và phản hồi `ANNOUNCE`, Server cập nhật registry, sau đó Agent mở TCP tới IP Server. Lưu ClientId, IP quan sát được và thời gian từng bước.
5. Nếu broadcast bị chặn, dừng acceptance và ghi `BLOCKED_ENV`; không chuyển sang manual fallback rồi gọi đó là discovery proof.

## Checklist OS thật trước khi tuyên bố đạt

- Có workstation Windows riêng, không phải máy đang trình bày; có quyền admin/accessibility và quyền capture phù hợp.
- Có kế hoạch khôi phục, cancel và abort; chỉ thử shutdown trên máy có thể mất nguồn, không thử trên máy phát triển.
- Chụp minh chứng riêng cho capture thật, input hook, alert UI và shutdown/cancel; ACK/overlay không đủ.
- Chỉ bật `PHONGMAY_ALLOW_REAL_SHUTDOWN` sau khi đã được xác nhận rõ; mặc định giữ `false`.
- Ghi OS version, quyền, firewall, Agent/Server commit và kết quả từng chức năng; không dùng `222/222` hoặc simulator thay evidence OS.

## Nếu demo lỗi

1. Dừng tại bước hiện tại, chụp log/telemetry và ghi rõ lỗi; không tự đổi cert/key hoặc retry vô hạn.
2. Không bật `PHONGMAY_ALLOW_REAL_SHUTDOWN`, không thử `BlockInput`/hook trên máy trình bày.
3. Nếu UDP broadcast không chạy trong local demo, dùng direct loopback fallback và nói rõ đó là fallback; không gọi đó là discovery LAN. Nếu đang làm acceptance F01 thì ghi `BLOCKED_ENV` và dừng.
