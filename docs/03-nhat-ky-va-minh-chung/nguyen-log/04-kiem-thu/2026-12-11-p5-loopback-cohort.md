# P5 loopback cohort check — 11/12/2026

## Mục tiêu và phạm vi

Kiểm tra cùng một TCP Server nhận đồng thời 1, 10 và 30 `TcpClientAgent`, phát LOCK từng máy, chờ trạng thái Agent và xác nhận ledger Server có ACK `Acknowledged` riêng cho từng `ClientId`.

Đây là test tích hợp loopback, không phải benchmark: không đo CPU/RSS/NIC, không dùng UDP broadcast discovery thật, không có 30 máy vật lý và không chạy soak.

## Kết quả

Targeted:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter FullyQualifiedName~AgentCohort_ConnectsAndReturnsPerClientLockAckOnLoopback
Passed: 3/3 (cohort 1, 10, 30), 338 ms
```

Full suite:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
Passed: 265/265, Failed: 0, Skipped: 0, 35 s
```

Máy chạy: macOS local, .NET 8, loopback TCP, simulator capture. Thời lượng test chỉ là thời gian suite, không được diễn giải thành latency/throughput LAN.

## Cổng LAN P5 còn lại

Để kết thúc P5 cần chạy trên LAN dây cùng broadcast domain với Server + Agent trên máy/VM riêng, trước mắt 1→10→30; xác minh UDP discover/announce, TCP/TLS, JPEG Grid, lệnh/ACK, reconnect/slow reader và ghi CPU/RSS/NIC + p50/p95/max trong thời gian soak đã thống nhất. Ghi OS/SDK/NIC/resolution/FPS, hash build, simulator flag và log thô đã loại secret/nội dung màn hình.

Không dùng kết quả loopback này để đặt tuyên bố “30 máy LAN đạt”. Vì bài đo có thể tải máy local, cần thống nhất khung thời gian trước khi chạy; các thao tác OS thật cần máy test riêng.
