---
id: outline-thuyet-trinh-8-10-slide
title: Outline thuyết trình QuanLyPhongMay — 9 slide
---

# Outline thuyết trình — 9 slide

## Slide 1 — Bài toán và phạm vi

- Giám sát phòng máy qua LAN: discovery, hình ảnh, điều khiển, ACK.
- Phân biệt chức năng môn học với hardening nâng cao.
- Nói rõ ngày báo cáo 11/12/2026; deadline chưa được cung cấp.

## Slide 2 — Kiến trúc hệ thống

- `QuanLyPhongMay.Server`, `QuanLyPhongMay.Agent`, `QuanLyPhongMay.Common`.
- UDP discovery; TCP control + JPEG; HTTP Dashboard.
- In-process simulator là tiện ích demo, không phải 30 máy thật.

## Slide 3 — UDP discovery

- `DISCOVER`/`ANNOUNCE`, HMAC và timestamp hiện có.
- Địa chỉ broadcast đa NIC, reconnect vào TCP.
- Giới hạn: local simulator có thể preseed loopback nên chưa là discovery evidence; chưa có dedicated UDP/LAN acceptance. Key rỗng hiện fail-open; P3a đề xuất trust/cert và fail-closed.

## Slide 4 — TCP framing/JPEG/backpressure

- Packet magic/length/type/payload, `NetworkStream`.
- `LatestFrameSlot` giữ frame mới nhất, không tích lũy queue.
- Điều này giảm trễ nhưng chưa phải benchmark LAN.

## Slide 5 — Điều khiển và ACK

- LOCK/UNLOCK/ALERT/SHUTDOWN, ACK gate theo identity.
- Pending ledger, timeout, session cleanup, telemetry.
- “Sent” không đồng nghĩa “OS đã áp dụng”.

## Slide 6 — Retry/idempotency/heartbeat

- `CommandId` + `Attempt`, descriptor, T5 explicit retry.
- Agent duplicate/snapshot; PING/PONG phát hiện half-open.
- Fail-safe unlock và giới hạn retry; không retry shutdown.

## Slide 7 — Kiểm chứng và sửa lỗi

- Full suite `222/222`, targeted `25/25`, loopback scope.
- Finding generation cleanup và regression deterministic.
- T6/T7/F2 provenance; không dùng phần trăm cảm tính.

## Slide 8 — Demo local an toàn

- Server + simulator; local path → JPEG → LOCK/ALERT → ACK → close/fail-safe → retry. Nói rõ simulator/socket thật không thay cho UDP self-discovery trên LAN.
- Safe Mode; lock/capture/shutdown thật đều chưa được tuyên bố.
- Kịch bản chi tiết: [04-kich-ban-demo-local-5-7-phut.md](04-kich-ban-demo-local-5-7-phut.md).

## Slide 9 — Giới hạn và lộ trình

- P3a DESIGN_DRAFT: TLS/mTLS, certificate trust/rotation, fail-closed.
- P4 Windows/OS thật và P5 LAN 1/10/30 `BLOCKED_ENV`.
- Xin xác nhận máy, quyền, NIC, firewall, test data và thời lượng trước khi đo.
