# Bàn Giao Kỹ Thuật — QuanLyPhongMay

> **Cập nhật 11/12/2026:** Phần dưới là tài liệu khảo sát lịch sử, nhiều số liệu và nhận định code đã lỗi thời sau các phase P1–P5. Dùng [trạng thái bàn giao mới](../05-dinh-huong-phat-trien/09-ban-giao-agent-tiep-quan.md) và [theo dõi triển khai](../05-dinh-huong-phat-trien/04-theo-doi-trien-khai.md) làm nguồn hiện hành. Snapshot hiện: projects target .NET 8, solution `.slnx` cần SDK mới hơn SDK 8, full suite gần nhất 265 test pass; bảo mật LAN/TLS đã có code loopback nhưng LAN thật/Windows OS hooks chưa nghiệm thu. Không dùng các con số cũ bên dưới như `34/34`, giới hạn 16 simulator hoặc plaintext password làm trạng thái hiện tại.

> Tài liệu dành cho người **tiếp nhận mã nguồn để tiếp tục phát triển và tối ưu**.
> Khác với các tài liệu trong Phần I–III (mô tả *đã làm gì*), tài liệu này mô tả *hệ thống thực sự vận hành ra sao*, *chỗ nào dễ vỡ*, và *nên sửa theo thứ tự nào*.

---

## 0. Đọc trong 60 giây

**QuanLyPhongMay** là hệ thống giám sát phòng máy tính qua LAN: một Server trung tâm phát hiện các máy trạm bằng UDP Broadcast, nhận luồng ảnh màn hình JPEG qua TCP, và gửi lệnh điều khiển (khóa input, thông báo khẩn, tắt máy) ngược lại. Toàn bộ tầng mạng viết tay trên `System.Net.Sockets`, không dùng SignalR/gRPC/WebSocket.

Ba con số cần nhớ:

| Chỉ số | Giá trị | Ý nghĩa |
|---|---|---|
| **34/34** | unit test pass | Nền tảng hiện tại ổn định, đừng làm vỡ |
| **450 ms** | chu kỳ polling của Dashboard | Đây là đòn bẩy hiệu năng lớn nhất |
| **0** | số dòng mã thực sự khóa được chuột/bàn phím OS | Khoảng trống chức năng lớn nhất |

Điểm mấu chốt về mặt kiến trúc: **`QuanLyPhongMay.Server` tham chiếu `QuanLyPhongMay.Agent`**, và Server tự chạy một cụm Agent trong cùng tiến trình để giả lập phòng máy. Điều này khiến bản deploy Server luôn kèm theo mã Agent — hãy hiểu rõ trước khi tách module.

---

## 1. Trạng thái hiện tại (đo trực tiếp trên máy)

```
SDK cài đặt      : .NET 10.0.401
dotnet build     : Build succeeded — 0 Warning, 0 Error (6.1s)
dotnet test      : Passed 34 / 34 (140 ms)
Mã nguồn C#      : 35 tệp, 5.294 dòng
Frontend         : 1.777 dòng (index.html 504 · phongmay.css 592 · phongmay-app.js 681)
Tài liệu         : Markdown trong `docs/`
Nhánh            : main, sạch (chỉ còn project-graph.html chưa commit)
```

> **Cảnh báo tương thích:** solution dùng định dạng `.slnx`, chỉ được hỗ trợ từ .NET SDK **9.0.200** trở lên. README ghi yêu cầu ".NET 8.0 SDK" — người clone bằng SDK 8 sẽ **không** chạy được `dotnet build QuanLyPhongMay.slnx`. Nên thêm `global.json` ghim phiên bản, hoặc bổ sung hướng dẫn build trực tiếp `dotnet build src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj`.

---

## 2. Kiến trúc thực tế

### 2.1. Bốn thành phần, ba tiến trình khả dĩ

```mermaid
flowchart LR
    subgraph Server["QuanLyPhongMay.Server (ASP.NET Core, :5050)"]
        API["ServerApiEndpoints<br/>REST + Cookie Auth"]
        UDPs["UdpDiscoveryService<br/>:9999"]
        TCPs["TcpControlServer<br/>:8888"]
        Reg["WorkstationRegistry<br/>(singleton, RAM)"]
        Tel["TelemetryService<br/>(singleton, RAM)"]
        Acc["AccountManager<br/>(singleton, RAM)"]
        Sim["LabSimulatorService<br/>chạy Agent in-process"]
    end

    subgraph Common["QuanLyPhongMay.Common (thư viện)"]
        Proto["PacketFramer 0xAA55"]
        Models["Models / Payloads"]
        Sec["PacketAuthHelper HMAC"]
        Net["SubnetBroadcastHelper"]
    end

    subgraph AgentProc["QuanLyPhongMay.Agent (console)"]
        UDPa["UdpDiscoveryAgent"]
        TCPa["TcpClientAgent"]
        Cap["ScreenCaptureService<br/>+ SimpleJpegEncoder"]
        Ctl["RemoteControlExecutor"]
    end

    Browser["Trình duyệt<br/>Dashboard SPA"]

    Browser -- "HTTP /api/* 450ms" --> API
    API --> Reg
    API --> TCPs
    UDPs <-- "DISCOVER / ANNOUNCE" --> UDPa
    TCPs <-- "0x01..0x08" --> TCPa
    Sim -. "tạo instance" .-> TCPa
    Common -.-> Server
    Common -.-> AgentProc
```

### 2.2. Ba luồng dữ liệu chính

**Luồng A — Khám phá (UDP, 3 giây/lần)**
Server phát `DISCOVER` tới *mọi* địa chỉ Directed Subnet Broadcast của các card mạng đang Up. Agent nhận, xác thực HMAC, phản hồi `ANNOUNCE` ngay lập tức, đồng thời phát `ANNOUNCE` định kỳ. Server ghi vào `WorkstationRegistry`.

**Luồng B — Truyền ảnh (TCP, một chiều Agent → Server)**
Agent có **hai** vòng lặp tách rời: vòng *chụp* (theo FPS cấu hình) đẩy JPEG vào `LatestFrameSlot`, vòng *gửi* lấy frame mới nhất và ghi ra socket. Đây là thiết kế **conflation queue** — nếu mạng chậm, frame cũ bị ghi đè thay vì xếp hàng, nên độ trễ không tích tụ.

**Luồng C — Điều khiển (TCP, hai chiều)**
Server gửi lệnh `0x03/0x04/0x05/0x06`; Agent thực thi và trả `0x07 ACK`. Vòng `PING/PONG` 5 giây đo RTT và phát hiện half-open.

### 2.3. Thứ tự khởi động (quan trọng khi debug)

`Program.cs` đăng ký theo thứ tự: Registry/Telemetry/Account → UDP → TCP → Simulator → API. `LabSimulatorService.ExecuteAsync` **cố ý chờ 150 ms** trước khi bật Agent, để UDP và TCP kịp bind cổng. Nếu bạn đổi thứ tự đăng ký hoặc bỏ delay này, cụm giả lập sẽ bind lỗi cổng khi khởi động.

---

## 3. Giao thức — hợp đồng bất biến

### 3.1. Khung TCP

```
┌────────┬────────┬──────────┬─────────────────┬──────────────┐
│ 0xAA   │ 0x55   │ Type 1B  │ Length 4B (BE)  │ Payload N B  │
└────────┴────────┴──────────┴─────────────────┴──────────────┘
   Magic (2B)         PacketType    Độ dài payload
```

Header cố định **7 byte**. Payload tối đa **10 MB** (`MaxPayloadSizeBytes`) — vượt ngưỡng này `ReadPacketAsync` ném `InvalidDataException` và đóng phiên.

**Ba bất biến không được phá:**

1. Mọi lần ghi ra stream **phải** đi qua `PacketFramer.WritePacketAsync` với `SemaphoreSlim` dùng chung. Ghi trực tiếp ra `NetworkStream` sẽ trộn byte giữa frame ảnh và gói lệnh.
2. `Length` là **Big-Endian**. Đọc/ghi bằng `BinaryPrimitives`, không tự tính.
3. `ReadPacketAsync` trả `null` nghĩa là EOF — **không phải lỗi**. Đừng ném exception ở nhánh này.

### 3.2. Tám loại gói tin

| Mã | Tên | Hướng | Payload | Xử lý tại |
|---|---|---|---|---|
| `0x01` | Handshake | Agent → Server | `HandshakePayload` | `ClientSession.cs:101` |
| `0x02` | ScreenFrame | Agent → Server | JPEG thô | `ClientSession.cs:126` |
| `0x03` | CmdLockInput | Server → Agent | `LockInputPayload` | `TcpClientAgent.cs:231` |
| `0x04` | CmdShutdown | Server → Agent | `ShutdownCommandPayload` | `TcpClientAgent.cs:251` |
| `0x05` | CmdAlert | Server → Agent | `EmergencyAlertPayload` | `TcpClientAgent.cs:241` |
| `0x06` | CmdStreamConfig | Server → Agent | `StreamConfigPayload` | `TcpClientAgent.cs:261` |
| `0x07` | Ack | Agent → Server | `AckResponsePayload` | `ClientSession.cs:136` |
| `0x08` | PingPong | Hai chiều | `PingPongPayload` | `ClientSession.cs:148` |

### 3.3. Hai kênh UDP

| Gói | Hướng | Trường ký HMAC |
|---|---|---|
| `DISCOVER` | Server → broadcast | `ServerName`, `TcpPort`, `Timestamp` |
| `ANNOUNCE` | Agent → Server | `ClientId`, `Hostname`, `Timestamp` |

Cửa sổ chống replay **±120 giây**. Ngoài cửa sổ → gói bị bỏ qua im lặng.

> **Lưu ý thiết kế:** HMAC chỉ ký **vài trường định danh**, không ký toàn bộ payload. Frame ảnh `0x02` hoàn toàn không được ký. Nghĩa là: sau khi một kết nối TCP đã handshake hợp lệ, nội dung frame không còn được bảo vệ ở tầng ứng dụng. Chấp nhận được trong mô hình tin cậy LAN, nhưng cần biết khi mở rộng ra ngoài.

---

## 4. Bản đồ mã nguồn — tệp nào làm gì, dễ vỡ ở đâu

### QuanLyPhongMay.Common — hạt nhân dùng chung

| Tệp | Dòng | Trách nhiệm | Điểm cần lưu ý |
|---|---|---|---|
| `Protocol/PacketFramer.cs` | 101 | Đóng/tách khung, chống dính & phân mảnh gói | Nền tảng của toàn bộ hệ thống. Sửa ở đây là sửa mọi thứ. |
| `Protocol/PacketEnvelope.cs` | 41 | Bọc payload, JSON camelCase | Dùng chung `JsonSerializerOptions` — đổi policy sẽ phá vỡ tương thích cũ. |
| `Protocol/ProtocolConstants.cs` | 27 | Cổng, chu kỳ, ngưỡng | Nguồn sự thật duy nhất cho timeout. Đừng hardcode số ở nơi khác. |
| `Security/PacketAuthHelper.cs` | 64 | HMAC-SHA256, so sánh hằng thời gian | `VerifyTag` trả `true` khi `ClusterKey` rỗng — xem mục 6. |
| `Security/QuanLyPhongMayRuntimeConfig.cs` | 136 | Nạp `.env` ngược lên 6 cấp thư mục | Singleton `Lazy` — không thể reload khi đang chạy. |
| `Networking/SubnetBroadcastHelper.cs` | 101 | Tính `IP \| ~SubnetMask` cho mọi NIC | Bỏ qua NIC Loopback và Tunnel. Đây là lý do hệ thống sống được trên Wi-Fi có Docker/VMware. |
| `Models/ControlModels.cs` | 108 | 6 payload điều khiển | `DryRun = true` mặc định — nguyên tắc an toàn. |

### QuanLyPhongMay.Server — trung tâm

| Tệp | Dòng | Trách nhiệm | Điểm cần lưu ý |
|---|---|---|---|
| `Program.cs` | 62 | Đăng ký DI, thứ tự khởi động | In PIN ra console khi tự sinh. |
| `TcpServer/TcpControlServer.cs` | 229 | Accept loop, điều phối lệnh tới từng phiên hoặc `"ALL"` | `_sessions` không dispose phiên cũ khi cùng `ClientId` kết nối lại. |
| `TcpServer/ClientSession.cs` | 197 | Đọc/ghi một kết nối, ping loop | Ping **không có timeout PONG** — xem mục 7. |
| `State/WorkstationRegistry.cs` | 240 | Trạng thái realtime, tính FPS/băng thông EMA | Ba nguồn ghi đồng thời, không lock — xem mục 5. |
| `State/TelemetryService.cs` | 106 | Đếm gói, log vòng (60), theo dõi ACK | Log là `ConcurrentQueue` cắt đuôi — mất log cũ là chủ ý. |
| `State/AccountManager.cs` | 176 | Tài khoản + phiên trong RAM | Mật khẩu **plaintext**. Mất sạch khi restart. |
| `Bridge/ServerApiEndpoints.cs` | 469 | 15 endpoint REST + phân quyền | Tệp lớn nhất, nhiều logic nhất. |
| `Bridge/LabSimulatorService.cs` | 117 | Quản lý 0..16 Agent in-process | Giới hạn cứng 16. |
| `Bridge/QrSvgGenerator.cs` | 308 | QR chuẩn ISO 18004, ECC-L, Reed-Solomon | Thuần C#, không phụ thuộc native. |
| `Discovery/UdpDiscoveryService.cs` | 191 | Phát DISCOVER, nhận ANNOUNCE | `_udpClient` có thể null nếu gọi trigger quá sớm. |

### QuanLyPhongMay.Agent — máy trạm

| Tệp | Dòng | Trách nhiệm | Điểm cần lưu ý |
|---|---|---|---|
| `TcpClient/TcpClientAgent.cs` | 308 | Vòng đời kết nối, handshake, reconnect | Fail-safe unlock chỉ kiểm tra **một lần** trong `finally`, không có timer riêng. |
| `TcpClient/LatestFrameSlot.cs` | 35 | Conflation queue 1 phần tử | Rất nhỏ, rất quan trọng. Đừng đổi thành `Channel` có buffer. |
| `Capture/ScreenCaptureService.cs` | 413 | Chụp OS thật hoặc dựng desktop giả + overlay | Đường dựng giả tốn CPU — xem mục 7. |
| `Capture/SimpleJpegEncoder.cs` | 407 | JPEG Baseline thuần C#: YCbCr, DCT 8×8, Huffman | Không có dependency native. Là điểm nghẽn CPU. |
| `Control/RemoteControlExecutor.cs` | 244 | Thực thi lệnh + ACK | **Khóa input chỉ là cờ trong RAM**, không tác động OS. |
| `Discovery/UdpDiscoveryAgent.cs` | 199 | Nghe DISCOVER, phát ANNOUNCE | Bật `SO_REUSEPORT` (0x0200) riêng cho macOS. |
| `Simulator/WorkstationAgentInstance.cs` | 150 | Ghép UDP + TCP thành một "máy trạm" | `CreateHostAgent` / `CreateSimulatedWorkstation`. |

### Frontend

| Tệp | Dòng | Ghi chú |
|---|---|---|
| `wwwroot/index.html` | 504 | 3 cột, dark/light, modal cho zoom/alert/shutdown/share |
| `wwwroot/js/phongmay-app.js` | 681 | Toàn bộ logic SPA, polling 450 ms, có `escapeHtml` chống XSS |
| `wwwroot/css/phongmay.css` | 592 | Design system thủ công, không framework |

---

## 5. Vòng đời `WorkstationState` — chỗ dễ sinh bug nhất

`WorkstationRegistry` giữ `ConcurrentDictionary<string, WorkstationState>`. **Dictionary** được bảo vệ, nhưng **các field bên trong object thì không**. Ba luồng ghi đồng thời:

```mermaid
flowchart TD
    A["UdpDiscoveryService<br/>(thread UDP)"] -->|"Hostname, IpAddress,<br/>LastSeenUtc, IsSimulated"| S["WorkstationState"]
    B["ClientSession.ReceiveLoop<br/>(thread TCP/phiên)"] -->|"IsTcpConnected, LatestJpegFrame,<br/>CurrentFps, BandwidthKbps,<br/>IsLocked, PingMs"| S
    C["HTTP request thread<br/>(/api/overview)"] -->|"đọc toàn bộ"| S
    D["TcpControlServer<br/>SetStreamMode"] -->|"StreamMode"| S
```

**Hệ quả thực tế:**

- `LatestJpegFrame` là reference → gán/đọc nguyên tử, an toàn.
- `CurrentFps`, `BandwidthKbps` là `double` → trên kiến trúc 64-bit an toàn; trên 32-bit có thể đọc giá trị rách.
- Chuỗi như `Hostname`, `LastAckDetail` là reference → an toàn, nhưng **không có snapshot nhất quán**: `/api/overview` có thể đọc `IsLocked = true` từ frame N và `LastAckDetail` từ frame N−1.

Nếu cần dữ liệu nhất quán (ví dụ khi thêm tính năng báo cáo), hãy thêm một phương thức `GetSnapshot()` trả về bản sao bất biến thay vì đọc trực tiếp từ object sống.

---

## 6. Bảo mật — ba lớp và những lỗ hổng đã biết

### Ba lớp hiện có

| Lớp | Cơ chế | Phạm vi |
|---|---|---|
| **Cụm LAN** | HMAC-SHA256 + cửa sổ ±120s | DISCOVER, ANNOUNCE, Handshake |
| **Dashboard** | Cookie `phongmay_session` HttpOnly/SameSite=Strict, hạn 8h | Toàn bộ `/api/*` trừ `/api/auth/*` |
| **Cổng OS** | `PHONGMAY_ALLOW_REAL_SHUTDOWN`, `PHONGMAY_ALLOW_OS_CAPTURE` mặc định `false` | Chặn thao tác phá hoại khi demo |

Phân quyền ba vai trò: `Host` (toàn quyền + cấp tài khoản) → `CoAdmin` (điều khiển) → `Viewer` (chỉ xem).

### Lỗ hổng cần xử lý — xếp theo mức nghiêm trọng

| # | Mức | Vấn đề | Vị trí |
|---|---|---|---|
| 1 | **Nghiêm trọng** | `GET /api/accounts` trả về **mật khẩu nguyên văn** của mọi tài khoản | `ServerApiEndpoints.cs:414-423` |
| 2 | **Nghiêm trọng** | Mật khẩu lưu plaintext trong RAM, so sánh trực tiếp | `AccountManager.cs:59,106` |
| 3 | **Nghiêm trọng** | `/api/auth/login` **không rate limit** — PIN 6 số brute-force được trong vài phút | `ServerApiEndpoints.cs:151` |
| 4 | **Cao** | `VerifyTag` trả `true` khi `ClusterKey` rỗng → mặc định hệ thống **mở hoàn toàn** | `PacketAuthHelper.cs:31-35` |
| 5 | **Cao** | `IsLocalRequest` chỉ dựa `RemoteIpAddress` loopback → đặt sau reverse proxy là **bypass toàn bộ auth** | `ServerApiEndpoints.cs:25-29` |
| 6 | **Trung bình** | `/api/qr` không kiểm tra vai trò Host dù comment ghi "chỉ Host" | `ServerApiEndpoints.cs:390` |
| 7 | **Trung bình** | PIN tự sinh được in ra console — lộ qua log nếu chạy dạng service | `Program.cs:58` |
| 8 | **Thấp** | HMAC không bao phủ payload frame ảnh | `PacketFramer.cs` (thiết kế) |
| 9 | **Thấp** | Replay trong ±120s vẫn lọt (không dùng nonce) | `PacketAuthHelper.cs:43` |

> **Ưu tiên tuyệt đối:** #1 và #2. Một hệ thống "an toàn mặc định" mà API lại trả mật khẩu cho bất kỳ ai có quyền Host là mâu thuẫn trực tiếp với tuyên bố trong README. Đây là việc của ngày đầu tiên.

---

## 7. Nợ kỹ thuật — xếp hạng theo mức cản trở phát triển

### P0 — Chặn tiến độ, nên sửa trước khi thêm tính năng

**7.1. Mật khẩu plaintext + API lộ mật khẩu** (xem mục 6, #1–#2)
Cách sửa: thêm `PasswordHasher` dùng PBKDF2 (có sẵn trong `Microsoft.AspNetCore.Identity`) hoặc `Rfc2898DeriveBytes`; lưu `PasswordHash` + `Salt`; bỏ trường `Password` khỏi response; khi Host tạo tài khoản, trả mật khẩu đúng **một lần** trong response tạo.

**7.2. `QuanLyPhongMay.Server` phụ thuộc `QuanLyPhongMay.Agent`**
`QuanLyPhongMay.Server.csproj` có `ProjectReference` tới `QuanLyPhongMay.Agent`, và `LabSimulatorService` khởi tạo `WorkstationAgentInstance` ngay trong tiến trình Server. Hệ quả: không thể deploy Server mà không kèm mã Agent; khó tách quyền; build chậm hơn.
Cách sửa: tách project `QuanLyPhongMay.Simulator` tham chiếu `QuanLyPhongMay.Agent`, hoặc chuyển hẳn sang mô hình chạy Agent như tiến trình con (`Process.Start`) để giả lập trung thực hơn.

**7.3. Trạng thái mất sạch khi restart**
`AccountManager`, `TelemetryService`, `WorkstationRegistry` đều in-memory. Tài khoản `coadmin`/`viewer` được sinh mật khẩu **ngẫu nhiên mỗi lần khởi động** (`AccountManager.cs:43-47`), nên link mời đã phát sẽ chết sau restart.
Cách sửa tối thiểu: serialize `_accounts` ra `accounts.json` trong thư mục dữ liệu, hoặc dùng SQLite. Đây cũng là tiền đề cho F08.

### P1 — Giới hạn khả năng mở rộng

**7.4. Polling 450 ms toàn bộ trạng thái**
`phongmay-app.js:634` gọi `/api/overview` mỗi 450 ms. Mỗi lần trả về **toàn bộ** danh sách máy trạm + 30 log + 10 alert + metrics. Với 16 máy, payload khoảng 15–30 KB → ~2.2 lần/giây → ~50 KB/s liên tục **cho mỗi tab đang mở**.
Cách sửa: chuyển sang **SSE** (`text/event-stream`) đẩy delta khi `WorkstationRegistry.OnWorkstationUpdated` phát sự kiện. Sự kiện này **đã có sẵn** nhưng chưa được dùng cho mục đích này — hạ tầng đã sẵn sàng.

**7.5. Frame ảnh tải riêng lẻ từng máy**
Mỗi ô grid gọi `GET /api/frame/{clientId}` độc lập. 16 máy × 3 FPS = 48 request/giây, mỗi request một round-trip HTTP.
Cách sửa: endpoint multiplex trả nhiều frame trong một response, hoặc đẩy frame qua SSE/MJPEG stream.

**7.6. Ping không phát hiện được kết nối chết**
`ClientSession.PingLoopAsync` (`ClientSession.cs:162-181`) gửi PING mỗi 5 s nhưng **không theo dõi việc có nhận PONG hay không**. Nếu peer mất mạng đột ngột mà kernel chưa đóng socket, `_tcpClient.Connected` vẫn `true` và lệnh gửi đi sẽ rơi vào hư không.
Cách sửa: lưu `LastPongUtc`; nếu quá 3 chu kỳ không có PONG thì `DisposeAsync()`.

**7.7. Session leak khi Agent reconnect**
`TcpControlServer.RegisterClientSession` ghi đè entry theo `ClientId` nhưng **không dispose** `ClientSession` cũ. Agent có reconnect 1.5 s/lần, nên sau vài lần rớt mạng sẽ tích tụ socket cũ cho tới khi GC/finally dọn.
Cách sửa: trong `RegisterClientSession`, nếu đã có session cũ thì gọi `DisposeAsync()` trước khi ghi đè.

### P2 — Chất lượng và hiệu năng

**7.8. Encode JPEG thuần C# là điểm nghẽn CPU**
`SimpleJpegEncoder` thực hiện DCT 8×8 + Huffman cho **mỗi** frame. Với 16 Agent × 10 FPS (chế độ Zoom) = 160 frame/giây encode trong **một tiến trình**. Đây là lý do cụm giả lập lớn làm Server giật.
Hướng tối ưu theo thứ tự chi phí/lợi ích:
1. **Cache phần tĩnh** của desktop giả (thanh taskbar, wallpaper) — chỉ vẽ lại vùng động.
2. **Giảm tần suất khi không ai xem** — nếu không có client nào request `/api/frame/{id}` trong 3 s, hạ FPS xuống 1.
3. Thay DCT ngây thơ bằng biến thể **AAN** (Arai–Agui–Nakajima) — giảm khoảng 40% phép nhân.
4. Chỉ encode **macroblock thay đổi** (dirty rect) thay vì toàn khung.

**7.9. Khóa input không thực sự khóa OS**
`RemoteControlExecutor.ExecuteLockCommandAsync` (`RemoteControlExecutor.cs:58-75`) chỉ đặt `_isLocked = true` rồi gửi ACK. Việc "khóa" chỉ là **vẽ lớp phủ lên frame ảnh** — người ngồi trước máy vẫn dùng được chuột/bàn phím bình thường.
Đây là khoảng cách lớn nhất giữa demo và đặc tả F03. Hướng triển khai: `SetWindowsHookEx(WH_MOUSE_LL/WH_KEYBOARD_LL)` trên Windows, `CGEventTap` trên macOS. Cần quyền admin/accessibility.

**7.10. Thông báo khẩn không hiển thị trên máy thật**
`ExecuteEmergencyAlert` (`RemoteControlExecutor.cs:102-112`): trên macOS chỉ `await Task.Delay(2500)` rồi gửi ACK — không có cửa sổ nào xuất hiện. Trên Windows cũng không. Chỉ máy trạm **giả lập** mới thấy popup (vì nó được vẽ vào frame).
Hướng sửa: `MessageBox` với `TopMost` trên Windows, `NSAlert`/`osascript display dialog` trên macOS.

**7.11. Tắt máy chỉ hỗ trợ Windows**
`TryRunOsCommand("shutdown", "/s /t ...")` chỉ chạy trên Windows. macOS/Linux không có nhánh xử lý. Tham số `Reason` được lọc ký tự điều khiển nhưng vẫn ghép vào chuỗi arguments — nên chuyển sang dạng danh sách argument.

**7.12. Test coverage chưa đều**
34 test tập trung vào unit test thuần (framer, auth, encoder, registry). **Không có** test nào cho `ServerApiEndpoints` (15 endpoint, toàn bộ logic phân quyền) và **không có** integration test TCP end-to-end. Đây là vùng rủi ro cao nhất khi refactor.

**7.13. Chưa có CI cho .NET**
Hiện chưa có workflow chạy `dotnet build` và `dotnet test`; cần chạy hai lệnh này trước khi tích hợp thay đổi.

---

## 8. Lộ trình tối ưu đề xuất

| Giai đoạn | Nội dung | Kết quả kỳ vọng |
|---|---|---|
| **A. Củng cố an toàn** | 7.1 hash mật khẩu + bỏ lộ password; rate limit login; buộc `ClusterKey` khi không phải loopback | Hệ thống đúng với tuyên bố "safe by default" |
| **B. Gỡ nợ kiến trúc** | 7.2 tách `QuanLyPhongMay.Simulator`; 7.3 persist tài khoản; 7.7 dispose session cũ; 7.6 ping timeout | Có thể deploy Server độc lập, restart không mất dữ liệu |
| **C. Hiệu năng** | 7.4 SSE thay polling; 7.5 multiplex frame; 7.8 cache tĩnh + dirty rect | Giảm ~90% traffic HTTP, giảm CPU encode |
| **D. Hoàn thiện F03/F04** | 7.9 hook OS thật; 7.10 popup thật; 7.11 đa nền tảng | Chức năng khớp đặc tả, không còn "chỉ là demo" |
| **E. F08 giai đoạn 2** | RoomCode, `/join` WebSocket, Consent Handshake, Auto-Revoke | Xem `docs/01-dac-ta-ung-dung/chuc-nang/F08-...` |

**Khuyến nghị mạnh:** làm **A** trước khi bất cứ điều gì khác. Mọi tính năng thêm vào trước khi vá #1–#2 đều làm tăng bề mặt rủi ro.

---

## 9. Quy trình phát triển

### 9.1. Vòng lặp hằng ngày

```bash
cp .env.example .env          # lần đầu
dotnet build QuanLyPhongMay.slnx
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj

dotnet run --project src/QuanLyPhongMay.Server    # mở http://localhost:5050
dotnet run --project src/QuanLyPhongMay.Agent     # máy trạm thật, tự tìm Server
dotnet run --project src/QuanLyPhongMay.Agent -- --server 192.168.1.10
dotnet run --project src/QuanLyPhongMay.Agent -- --simulate 8
```

Server tự bật 1 Agent máy chủ + 5 máy ảo (`PHONGMAY_DEFAULT_SIMULATED_COUNT`), nên **chỉ cần chạy Server là đã có phòng máy demo đầy đủ**.

### 9.2. Checklist thêm một loại gói tin mới

1. Thêm hằng vào `PacketType` (giá trị kế tiếp, đừng tái sử dụng số cũ).
2. Tạo payload class trong `Models/ControlModels.cs`.
3. Xử lý ở phía nhận trong `switch (packet.Type)` tương ứng.
4. Thêm hàm gửi vào `TcpControlServer` (nếu Server → Agent) và endpoint vào `ServerApiEndpoints`.
5. Thêm test cho payload + framer round-trip.
6. Cập nhật bảng gói tin trong `docs/01-dac-ta-ung-dung/03-giao-thuc-va-du-lieu.md`.

### 9.3. Checklist thêm một endpoint

1. Thêm vào `protectedApi` (không phải `app`) để tự động có auth.
2. Nếu là thao tác điều khiển → kiểm tra `CanControl(session)`; nếu là quản trị tài khoản → `IsHost(session)`.
3. Ghi log qua `telemetry.AddLog(category, $"[@{session.Username}] ...")` — giữ nguyên định dạng gắn thẻ `[@username]`.
4. Trả về object có `ok` và `message` để frontend dùng chung `showToast`.

### 9.4. Ba chỗ "dễ vỡ" cần cẩn thận khi sửa

- **`PacketFramer`** — sửa sai là mất tương thích toàn bộ. Luôn chạy `PacketFramerTests`.
- **`LatestFrameSlot`** — đổi sang buffer nhiều phần tử sẽ tái sinh đúng cái bug nó được tạo ra để diệt (TCP buffer bloat).
- **Thứ tự đăng ký DI trong `Program.cs`** — đổi thứ tự có thể làm cụm giả lập bind lỗi cổng.

---

## 10. Câu hỏi mở cần chốt trước khi mở rộng

1. **Phạm vi triển khai thật?** Nếu chỉ demo trên một máy, các vấn đề 7.6–7.11 có thể hoãn. Nếu triển khai phòng máy thật, **7.9 và 7.10 là bắt buộc** — hệ thống giám sát mà không khóa được máy thì không hoàn thành mục tiêu.
2. **Đa nền tảng hay chỉ Windows?** Hiện mã có nhánh riêng cho macOS (SO_REUSEPORT) nhưng thiếu nhánh thực thi OS. Chốt một nền tảng đích sẽ thu hẹp đáng kể khối lượng.
3. **Bao nhiêu máy trạm là mục tiêu?** Con số này quyết định có cần SSE/multiplex (7.4–7.5) hay không. Dưới 10 máy thì polling 450 ms vẫn chấp nhận được.
4. **F08 có nằm trong phạm vi đồ án?** Nếu có, nên làm giai đoạn B trước — mô hình 2 vai trò cần lưu trữ bền vững cho `RoomCode` và trạng thái ca thi.

---

## 11. Tóm tắt một câu

> Nền tảng mạng (framing, discovery, conflation queue, HMAC) được thiết kế **tốt hơn mức trung bình của một đồ án môn học** và đã có test bao phủ; phần yếu nằm ở **lớp thực thi hệ điều hành** (khóa input, popup, tắt máy) và **lớp bảo mật ứng dụng** (mật khẩu, rate limit) — đó là nơi nên dồn công sức tiếp theo.
