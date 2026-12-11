---
id: kich-ban-demo-local-5-7-phut
title: Kịch bản demo simulated/local 5–7 phút
---

# Kịch bản demo simulated/local — 5–7 phút

Mục tiêu: chứng minh đường mạng và trạng thái trong môi trường an toàn. Demo này **không** là nghiệm thu LAN, OS thật hay benchmark.

## Chuẩn bị

- Máy có .NET SDK phù hợp; terminal tại repo.
- Đặt `NEGA_CLUSTER_KEY` test/dev nếu cần; không dùng credential thật.
- Dùng `NEGA_ALLOW_REAL_SHUTDOWN=false`; không thử khóa input máy đang dùng.
- Có thể chạy Server và simulator local, hoặc dùng Agent test harness.

## Timeline

| Thời gian | Thao tác | Điều cần nói |
|---:|---|---|
| 0:00–0:40 | Giới thiệu 3 project và 3 kênh UDP/TCP/HTTP | Đây là topology local/simulated, không phải 30 máy LAN. |
| 0:40–1:30 | Bật Server, mở Dashboard; bật `Nega.Agent --simulate 3` hoặc simulator | Thấy discovery/handshake; simulator dùng socket thật nhưng cùng máy. |
| 1:30–2:20 | Chọn workstation, quan sát JPEG frame và FPS/telemetry | JPEG/framing và frame-slot; không tuyên bố capture Windows thật. |
| 2:20–3:20 | Gửi LOCK rồi UNLOCK; gửi ALERT | Quan sát command/ACK/telemetry; executor hiện có trạng thái/overlay, không chứng minh hook OS. |
| 3:20–4:00 | Gửi SHUTDOWN ở Safe Mode rồi CANCEL | Countdown/cancel logic; không có shutdown OS vì flag an toàn tắt. |
| 4:00–5:00 | Đóng Agent/peer hoặc ngắt session; quan sát ping/session/fail-safe | Heartbeat/cleanup; fail-safe là logic Agent, không phải bằng chứng mọi OS hook. |
| 5:00–6:00 | Với descriptor đã hết hạn, gọi retry local; quan sát `Attempt=1`, ACK/cache | Retry explicit, idempotency/attempt; không exactly-once qua crash/restart. |
| 6:00–7:00 | Mở báo cáo test và giới hạn | `222/222` là test local; P3/P4/P5 chưa nghiệm thu. |

## Nếu demo lỗi

1. Dừng tại bước hiện tại, chụp log/telemetry và ghi rõ lỗi; không tự đổi cert/key hoặc retry vô hạn.
2. Không bật `NEGA_ALLOW_REAL_SHUTDOWN`, không thử `BlockInput`/hook trên máy trình bày.
3. Nếu UDP broadcast không chạy, dùng `--server 127.0.0.1`/loopback và nói rõ fallback; không gọi đó là discovery LAN.
