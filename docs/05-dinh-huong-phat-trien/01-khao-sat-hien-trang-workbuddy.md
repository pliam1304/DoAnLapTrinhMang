# WB-01 — Khảo sát hiện trạng dự án DoAnLapTrinhMang (QuanLyPhongMay)

> **Loại tài liệu:** Báo cáo khảo sát bàn giao, phục vụ Codex lập tài liệu đánh giá và kế hoạch cải tiến.
> **Phạm vi:** chỉ đọc mã nguồn và tài liệu, chạy duy nhất bộ unit test có sẵn. **Không** sửa source/config/dependency, không commit/push, không chạy Server/Agent, không thử lệnh tắt máy hay khóa thiết bị.
> **Ngày khảo sát:** 06/12/2026.
> **Nguyên tắc:** mọi kết luận về hành vi phải có bằng chứng `tệp:dòng`. Tài liệu dự án chỉ dùng để đối chiếu, **không** dùng làm bằng chứng tính năng đã hoạt động.

---

## 0. Tóm tắt điều hành

1. **Tầng khung truyền và hàng đợi frame được làm đúng hơn mặt bằng đồ án môn học**: framing `0xAA55` có kiểm tra magic/độ dài, đọc đủ byte, có khoá ghi; `LatestFrameSlot` là conflation queue 1 phần tử thật sự chống trễ tích tụ.
2. **Ba yêu cầu bắt buộc của giảng viên chưa đạt trên máy trạm Windows thật**: (a) ảnh màn hình thật chỉ chụp được trên macOS và mặc định bị tắt; (b) "khóa chuột/bàn phím" chỉ là một cờ trong RAM + lớp phủ vẽ lên ảnh; (c) thông báo khẩn không hiện cửa sổ nào trên máy thật.
3. **Ba lỗi tầng mạng có thể làm hỏng cả phòng 30 máy**: gửi lệnh tuần tự không timeout (một máy đọc chậm chặn toàn bộ lệnh "khóa tất cả"); ACK không ràng buộc phiên (máy nào cũng giả được ACK của máy khác); trạng thái `IsLocked` không được đồng bộ lại sau fail-safe.
4. **Mặc định hệ thống không an toàn theo nghĩa "fail-open"**: `PHONGMAY_CLUSTER_KEY` rỗng → `VerifyTag` trả `true`; bất kỳ máy nào phát `DISCOVER` cũng có thể kéo Agent kết nối lại và điều khiển.
5. **Đo được 34/34 unit test pass (172 ms)** nhưng **không có** test nào cho 16 route API, cho `TcpControlServer`/`ClientSession`, cho UDP discovery hay cho luồng TCP end-to-end. CI chỉ deploy tài liệu.

---

## 1. Trạng thái khảo sát

### 1.1. Xác minh workspace và Git

| Hạng mục | Giá trị thực tế |
|---|---|
| Đường dẫn | `/Users/caotiendattx/Developer/DoAnLapTrinhMang` (tồn tại, đúng workspace dự kiến) |
| Nhánh | `main` (tracking `origin/main`, `origin/HEAD` cùng commit) |
| HEAD | `1a81fddfae905e029987b011052a56babbed1313` |
| Tác giả / thời điểm commit | `Nguyen06-CSE`, Thu Dec 3 11:23:25 2026 +0700 |
| Chủ đề commit | `docs: thêm tài liệu đánh giá/so sánh với các phần mêm lớn như Veyon/ Lanschool ....` |
| Tổng số commit trên nhánh | 5 (`1a81fdd`, `54eb871`, `cfd1257`, `2027769`, `631c87a`) |
| `git status` | **Bẩn**: 1 tệp `M docs/03-nhat-ky-va-minh-chung/nguyen-log/01-tien-trinh/nhat-ky-lam-viec.md`, diff 1 dòng (một ký tự thừa, không liên quan mã nguồn) |
| `AGENTS.md` | **Không có** (đã tìm toàn cây, trừ `.git`) |

Ghi chú: tệp đang dirty **không phải** do lượt khảo sát này tạo ra và đã được giữ nguyên, không chỉnh sửa.

### 1.2. Lệnh đã chạy và kết quả thật

| Lệnh | Kết quả |
|---|---|
| `git rev-parse --abbrev-ref HEAD` / `git log -1` / `git status --porcelain` | Xem bảng trên |
| `dotnet --version` | `10.0.401` (máy có SDK 6.0.425, 7.0.317, 8.0.421, 9.0.314, 10.0.401) |
| `dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --nologo -v q` | **Passed! Failed: 0, Passed: 34, Skipped: 0, Total: 34, Duration: 172 ms** (`QuanLyPhongMay.Tests.dll (net8.0)`) |
| `wc -l` trên `src` + `tests` (loại `bin/obj`) | 27 tệp nguồn / **4.585 dòng**; 8 tệp test / **709 dòng** → tổng 35 tệp / 5.294 dòng (khớp con số trong tài liệu bàn giao) |

**Không chạy:** `dotnet run` cho Server/Agent, bất kỳ lệnh mạng nào, bất kỳ lệnh `shutdown`/hook OS nào. Vì vậy toàn bộ nhận định về hành vi thời gian chạy dưới đây là **suy luận từ mã nguồn**, trừ kết quả 34 unit test nêu trên.

### 1.3. Về graphify / ponytail

- Không có skill `graphify` hay `ponytail` trong workspace hoặc `~/.workbuddy-ai/skills`.
- Có sẵn `project-graph.html` (51 KB, tạo 02/12/2026 21:09) nhưng **cũ hơn HEAD** (03/12/2026) và chỉ là đồ thị phụ thuộc tệp, không phải graph hành vi.
- Quyết định: **không cài công cụ, không tái tạo graph**; dùng đọc trực tiếp mã nguồn (theo đúng ràng buộc "không tái tạo graph tốn kém"). Graph cũ vẫn dùng được để điều hướng thư mục nếu cần.

---

## 2. Inventory

### 2.1. Solution, project, phụ thuộc

| Project | Kiểu | Target | Tham chiếu | Ghi chú |
|---|---|---|---|---|
| `src/QuanLyPhongMay.Common` | classlib | `net8.0` | — | Protocol, Models, Security, Networking |
| `src/QuanLyPhongMay.Agent` | exe | `net8.0` | Common | Capture, Control, Discovery, TcpClient, Simulator |
| `src/QuanLyPhongMay.Server` | web | `net8.0` | Common **+ Agent** | ASP.NET Core Minimal API + 2 BackgroundService |
| `tests/QuanLyPhongMay.Tests` | xunit 2.5.3 | `net8.0` | cả 3 project | 34 test |
| `QuanLyPhongMay.slnx` | solution `.slnx` | — | — | Định dạng chỉ hỗ trợ từ SDK **9.0.200**; README lại yêu cầu .NET 8 SDK (`README.md:56,61`) |

Không có dependency NuGet ở 3 project nguồn — toàn bộ mạng/JPEG/QR viết tay trên BCL.

### 2.2. Entrypoint và cổng

| Thành phần | Entrypoint | Cổng / giao thức |
|---|---|---|
| Server | `src/QuanLyPhongMay.Server/Program.cs:7-61` | HTTP `:5050` (`Program.cs:10`), UDP `:9999`, TCP `:8888` |
| Agent (máy thật) | `src/QuanLyPhongMay.Agent/Program.cs:81-92` → `CreateHostAgent` | UDP `:9999` (bind + broadcast), TCP client tới `:8888` |
| Agent (giả lập cụm) | `Program.cs:43-56` (`--simulate 1..30`) | UDP/TCP thật trong cùng tiến trình |
| Simulator trong Server | `Bridge/LabSimulatorService.cs:35-53` | 1 Host Agent + `0..16` máy ảo (`:88`) |
| Dashboard | `wwwroot/index.html` + `js/phongmay-app.js` | polling `GET /api/overview` mỗi 450 ms (`phongmay-app.js:634`) |

Thứ tự khởi động: Registry/Telemetry/Account → UDP → TCP → Simulator (chờ 150 ms, `LabSimulatorService.cs:38`) → API (`Program.cs:17-49`).

### 2.3. Bản đồ tệp (chỉ các tệp có vai trò mạng/điều khiển)

| Tệp | Dòng | Trách nhiệm | Điểm cần biết |
|---|---:|---|---|
| `Common/Protocol/PacketFramer.cs` | 100 | Đóng/tách khung, `ReadExact` | Kiểm magic + `0..10 MB`; cấp phát `byte[length]` trước khi đọc |
| `Common/Protocol/ProtocolConstants.cs` | 26 | Cổng, chu kỳ, ngưỡng | UDP 3 s, TTL 10 s, ping 5 s, fail-safe 30 s, max 10 MB |
| `Common/Security/PacketAuthHelper.cs` | 63 | HMAC-SHA256, cửa sổ ±120 s | Trả `true` khi key rỗng |
| `Common/Networking/SubnetBroadcastHelper.cs` | 100 | Tính broadcast theo subnet | Luôn thêm `127.0.0.1` và `255.255.255.255` |
| `Agent/Discovery/UdpDiscoveryAgent.cs` | 198 | Nghe DISCOVER, phát ANNOUNCE | Prefilter bằng `Contains("\"DISCOVER\"")` |
| `Agent/TcpClient/TcpClientAgent.cs` | 307 | Vòng đời kết nối, gửi frame, nhận lệnh | Reconnect cố định 1,5 s; fail-safe chỉ ở `finally` |
| `Agent/TcpClient/LatestFrameSlot.cs` | 34 | Conflation queue 1 phần tử | `Interlocked.Exchange` + `SemaphoreSlim(0,1)` |
| `Agent/Control/RemoteControlExecutor.cs` | 243 | Lock/Alert/Shutdown + ACK | Lock chỉ đổi cờ; Alert không có UI |
| `Agent/Capture/ScreenCaptureService.cs` | 412 | Chụp OS (macOS) hoặc dựng desktop giả | Nhánh OS thật thoát sớm nếu không phải macOS |
| `Agent/Capture/SimpleJpegEncoder.cs` | 406 | JPEG Baseline thuần C# | 4:4:4, 3 block/MCU, byte stuffing đúng |
| `Server/Discovery/UdpDiscoveryService.cs` | 190 | Phát DISCOVER, nhận ANNOUNCE | `Bind` không bọc try |
| `Server/TcpServer/TcpControlServer.cs` | 228 | Accept, điều phối lệnh | Ghi đè session không dispose; dispatch tuần tự |
| `Server/TcpServer/ClientSession.cs` | 196 | Đọc/ghi một phiên, ping | Không timeout đọc/ghi; ACK không ràng buộc phiên |
| `Server/State/WorkstationRegistry.cs` | 239 | Trạng thái realtime, FPS/băng thông EMA | Không lock field; không bao giờ xoá entry |
| `Server/State/TelemetryService.cs` | 105 | Đếm gói, log 60 dòng, ACK alert | Chỉ đếm, không đo độ trễ/không có drop |
| `Server/Bridge/ServerApiEndpoints.cs` | 468 | 16 route (4 auth + 12 nghiệp vụ) + phân quyền | Trả mật khẩu plaintext; login không rate limit |
| `Server/wwwroot/js/phongmay-app.js` | 681 | SPA, polling 450 ms | Mỗi ô gọi `/api/frame/{id}` riêng |

### 2.4. Sơ đồ luồng mạng (dựng từ code, không từ tài liệu)

```mermaid
flowchart TB
    subgraph LAN["LAN / Wi-Fi, ~30 máy trạm"]
        A1["Agent (máy SV)<br/>UDP :9999 + TCP client"]
        A2["Agent ..."]
        AN["Agent ..."]
    end

    subgraph SRV["QuanLyPhongMay.Server (một tiến trình)"]
        U["UdpDiscoveryService<br/>bind 0.0.0.0:9999"]
        T["TcpControlServer<br/>listen 0.0.0.0:8888"]
        R["WorkstationRegistry<br/>ConcurrentDictionary"]
        TEL["TelemetryService"]
        SIM["LabSimulatorService<br/>1 Host Agent + 0..16 ảo"]
        API["Minimal API :5050"]
    end

    B["Trình duyệt Dashboard"]

    U -- "DISCOVER broadcast 3s" --> A1
    A1 -- "ANNOUNCE unicast về :9999<br/>(HMAC clientId|hostname|ts)" --> U
    A1 -- "TCP connect 8888" --> T
    A1 -- "0x01 Handshake (HMAC)" --> T
    A1 -- "0x02 ScreenFrame (JPEG, không HMAC)" --> T
    T -- "0x03/0x04/0x05/0x06" --> A1
    A1 -- "0x07 Ack (CommandId)" --> T
    T -- "0x08 Ping mỗi 5s" --> A1
    A1 -- "0x08 Pong" --> T
    T --> R
    U --> R
    R --> API
    TEL --> API
    B -- "GET /api/overview 450ms" --> API
    B -- "GET /api/frame/{id} mỗi 450ms/ô" --> API
    SIM -. "Agent in-process, socket thật" .-> U
    SIM -.-> T
```

Điểm kiến trúc đáng chú ý (đúng như tài liệu bàn giao): `QuanLyPhongMay.Server` **tham chiếu** `QuanLyPhongMay.Agent` (`QuanLyPhongMay.Server.csproj`) và chạy Agent ngay trong tiến trình Server. Hệ quả: bản deploy Server luôn kèm mã Agent; CPU encode của cụm giả lập nằm chung tiến trình với TCP server.

---

## 3. Ma trận yêu cầu bắt buộc → code → test → kết luận

| # | Yêu cầu giảng viên | Bằng chứng code | Test hiện có | Kết luận |
|---|---|---|---|---|
| R1 | **UDP Broadcast tự phát hiện máy** | `UdpDiscoveryService.cs:162-189` (phát DISCOVER tới mọi broadcast), `UdpDiscoveryAgent.cs:92-144` (nhận, verify, ANNOUNCE ngay), `SubnetBroadcastHelper.cs:13-69` | Chỉ `TelemetryAndNetworkTests.cs:49` kiểm helper trả `127.0.0.1` + `255.255.255.255`. **Không** test đa NIC, đa subnet, 30 máy, mất gói | **Có triển khai — chưa đủ bằng chứng vận hành.** Rủi ro trùng `ClientId`/IP và broadcast lên NIC ảo chưa được kiểm chứng |
| R2 | **JPEG screen stream thời gian thực qua TCP** | Khung: `PacketFramer.cs:47-81`; luồng: `TcpClientAgent.cs:163-217`; conflation: `LatestFrameSlot.cs:13-33`; nhận: `ClientSession.cs:126-134`; mã hoá: `SimpleJpegEncoder.cs:121-230` | `PacketFramerTests` (4), `LatestFrameSlotTests` (3), `SimpleJpegEncoderAndCaptureTests` (5). Không có test TCP end-to-end | **Khung truyền đạt; nguồn ảnh thật KHÔNG đạt trên Windows.** `ScreenCaptureService.cs:68-73` trả `null` nếu không phải macOS; `:42-53` yêu cầu `PHONGMAY_ALLOW_OS_CAPTURE=true` (mặc định `false`, `QuanLyPhongMayRuntimeConfig.cs:84`). Trên Windows, "ảnh màn hình" là desktop **vẽ giả** (`:134-287`) |
| R3 | **Server gửi lệnh khóa chuột/bàn phím** | Gói + endpoint: `TcpControlServer.cs:89-110`, `ServerApiEndpoints.cs:291-309`; thi hành: `RemoteControlExecutor.cs:58-75` | `RemoteControlExecutorTests.cs:9-27` chỉ kiểm cờ + ACK | **Thiếu tác động OS.** `:60` chỉ `_isLocked = cmd.Locked`; ACK `:66-74` vẫn ghi "Đã khóa chuột & bàn phím". Không có `SetWindowsHookEx`/`CGEventTap`/`SendInput`/`BlockInput`/`MessageBox` trong toàn bộ `src/` (đã grep) |
| R4 | **Tắt máy từ xa** | `RemoteControlExecutor.cs:143-217`; endpoint `ServerApiEndpoints.cs:343-369` | `RemoteControlExecutorTests.cs:41-71` (DryRun + cancel) | **Có một phần.** Chỉ nhánh Windows (`:187-191`); `DryRun` mặc định `true` (`ControlModels.cs:69`); ACK "SHUTDOWN_COMPLETED" gửi sau delay bất kể lệnh OS thành công hay thất bại (`:200-210`, `TryRunOsCommand` nuốt lỗi `:238-241`) |
| R5 | **Thông báo khẩn** | Gói + đếm ACK: `TcpControlServer.cs:115-138`, `TelemetryService.cs:65-104`; thi hành: `RemoteControlExecutor.cs:91-138` | `RemoteControlExecutorTests.cs:73-96` (cờ alert, không chặn) | **Thiếu hiển thị thật.** Trên macOS thật chỉ `Task.Delay(2500)` rồi ACK (`:102-106`); trên Windows thật rơi vào nhánh `else` cũng chỉ delay 2–4,5 s rồi ACK (`:107-112`). Không có `MessageBox`/`NSAlert`/`osascript` |
| R6 | **Quản lý ~30 máy trong LAN** | `ProtocolConstants.cs:19-25`; registry `WorkstationRegistry.cs:53-59`; giả lập `LabSimulatorService.cs:88` (cap **16**) | Không có test tải | **Chưa có bằng chứng.** Dashboard không thể giả lập quá 16 máy; CLI Agent cho `--simulate` tới 30 (`Program.cs:22`) nhưng không đi qua Server. Chưa có đo đạc 30 máy thật |

---

## 4. Phát hiện theo mức độ

**Quy ước mức:**
- **P0** — vi phạm yêu cầu bắt buộc, hoặc có thể gây hậu quả không thể chấp nhận khi triển khai thật (kể cả mất an toàn).
- **P1** — sẽ hỏng/sai trạng thái ở quy mô 30 máy hoặc khi mạng chập chờn.
- **P2** — chất lượng, hiệu năng, khả năng chẩn đoán, tài liệu.

### 4.1. Bảng tổng hợp

| ID | Mức | Phát hiện | Bằng chứng (`file:dòng`) | Kịch bản lỗi | Tác động @30 máy | Tối thiểu |
|---|---|---|---|---|---|---|
| **P0-01** | P0 | "Khóa chuột/bàn phím" không tác động OS, chỉ đổi cờ RAM + vẽ overlay | `RemoteControlExecutor.cs:58-75`; overlay `ScreenCaptureService.cs:146-162` | Giáo viên bấm "Khóa tất cả"; dashboard báo Locked; sinh viên vẫn gõ/phím được | 30/30 máy "khóa giả"; ACK nói dối; không đạt yêu cầu bắt buộc | Hook OS thật (Windows `WH_MOUSE_LL`/`WH_KEYBOARD_LL`), chỉ ACK sau khi hook cài xong; overlay giữ làm dự phòng |
| **P0-02** | P0 | Không có chụp màn hình thật trên Windows/Linux; mặc định tắt cả trên macOS | `ScreenCaptureService.cs:42-53`, `:68-73` (return `null` nếu không OSX), `:134-287` (render giả); `QuanLyPhongMayRuntimeConfig.cs:84` | Triển khai phòng máy Windows: mọi ô grid hiển thị desktop giả có tên máy + đồng hồ, không phải màn hình sinh viên | 30/30 máy stream ảnh giả; giảng viên không giám sát được gì | Thêm nhánh capture Windows (GDI `BitBlt` trước, DXGI sau); đánh dấu `IsSimulatedFrame` trong handshake và UI |
| **P0-03** | P0 | Gửi lệnh tuần tự, không timeout, không cancellation → một máy chậm chặn toàn phòng | `ClientSession.cs:70-87` (không timeout), `TcpControlServer.cs:215-227` (`foreach await`) | Một máy trạm bị treo/không đọc socket; giáo viên bấm "Khóa tất cả"; request HTTP treo | 1/30 máy làm 29 máy còn lại không nhận lệnh; UI quay vô hạn | Timeout ghi 2 s + `CancellationTokenSource`; dispatch song song `Task.WhenAll`; trả danh sách máy thất bại |
| **P0-04** | P0 | Mặc định "fail-open": key rỗng → mọi gói tin hợp lệ; Agent nhận DISCOVER từ bất kỳ ai | `PacketAuthHelper.cs:31-35`; `UdpDiscoveryAgent.cs:111-133`; `TcpClientAgent.cs:58-62`; `.env.example` (`PHONGMAY_CLUSTER_KEY=`) | Một máy trong LAN phát DISCOVER giả; 30 Agent lần lượt trỏ về máy đó và nhận lệnh lock/shutdown từ nó | Toàn bộ phòng bị chiếm quyền điều khiển mà không cần credential | Fail-closed khi key rỗng ngoài loopback; ký thêm IP/port server; ghim danh tính server sau lần discovery đầu |
| **P1-01** | P1 | Fail-safe 30 s không có timer riêng, chỉ kiểm tra trong `finally` của vòng kết nối | `TcpClientAgent.cs:138-150`; `RemoteControlExecutor.cs:80-86`; ghi không timeout `TcpClientAgent.cs:209-214` | Server bị kill im lặng (không FIN); write treo hàng phút; `finally` chưa chạy → máy kẹt khóa | 30 máy kẹt khóa quá 30 s (có thể vô hạn) — trái với tuyên bố trong F03 | Timer độc lập trong executor (heartbeat nội bộ), không phụ thuộc vòng kết nối |
| **P1-02** | P1 | `IsLocked` không đồng bộ sau fail-safe/reconnect | `WorkstationRegistry.cs:93-103` (nhánh update **bỏ qua** `IsLocked`); `UdpDiscoveryAgent.cs:185` (có gửi); `HandshakePayload` không có trường lock | Máy tự mở khóa do mất mạng, reconnect; registry vẫn `Locked` | Dashboard hiển thị sai cho nhiều máy; giáo viên tưởng đã khóa | Áp `IsLocked` ở nhánh update; thêm `IsLocked` vào handshake; coi ANNOUNCE là nguồn sự thật |
| **P1-03** | P1 | "Online" gộp nhầm UDP heartbeat với TCP control | `WorkstationRegistry.cs:37-39`; lệnh chỉ đi qua `_sessions` (`TcpControlServer.cs:196-207`) | Máy còn ANNOUNCE nhưng TCP đã rớt → badge "Online", lệnh không tới | Giáo viên không biết máy nào thực sự điều khiển được | Tách `LinkState` (UDP/TCP) và badge "Online (no control)" |
| **P1-04** | P1 | ACK không ràng buộc phiên: dùng `ack.ClientId` từ payload | `ClientSession.cs:136-146` vs `:118`; `WorkstationRegistry.cs:182-210`; `TelemetryService.cs:79-85` | Máy A gửi ACK với `ClientId` của máy B → đổi `IsLocked`/đếm ACK của B | Sai trạng thái toàn phòng; gian lận "đã đọc thông báo" | Bỏ qua ACK nếu `ack.ClientId != session.ClientId`; đối chiếu `CommandId` đã phát |
| **P1-05** | P1 | Trùng `ClientId` (theo hostname) → gộp trạng thái, ghi đè session không dispose | `WorkstationAgentInstance.cs:77`; `WorkstationRegistry.cs:75-103`; `TcpControlServer.cs:75-78` | Ảnh clone Windows cùng `DESKTOP-XXXX`; hoặc 2 máy `--name` trùng | Hai máy thành một ô; frame trộn; lệnh chỉ tới máy kết nối sau | `ClientId` = hostname + MAC/random; từ chối trùng; dispose session cũ |
| **P1-06** | P1 | Không ACK timeout/retry/idempotency; "sent" bị trình bày như "done" | `TcpControlServer.cs:215-227`; `RemoteControlExecutor.cs:143-217`; không có dedupe `CommandId` | Gói lệnh mất; UI báo "đã gửi 30 máy"; 3 máy không thực thi | Không biết máy nào đã khóa/tắt; retry sẽ lặp countdown | Lưu `CommandId` + hạn ACK; UI hiển thị `acked/total`; dedupe theo `CommandId` |
| **P1-07** | P1 | Session leak + không timeout handshake + ping không theo dõi PONG | `TcpControlServer.cs:75-78`; `ClientSession.cs:44-68`, `:162-181`; `:93` (đọc không timeout) | Rớt Wi-Fi liên tục → reconnect 1,5 s/lần; socket cũ tích tụ; kết nối "câm" giữ mãi | Cạn fd/socket sau nhiều giờ; session ma trong dashboard | Dispose session cũ; timeout handshake 5 s; `LastPongUtc` + đóng sau 3 chu kỳ |
| **P1-08** | P1 | Head-of-line: ACK/PING xếp sau frame trên cùng connection và cùng write lock | `TcpClientAgent.cs:202-217` (giữ lock khi ghi frame), `:289-306` (ACK không CT), `:236` (receiver await lệnh) | Link yếu + Zoom HD: ACK chờ sau frame ~100 KB; receiver loop bị chặn → ngừng đọc lệnh | Lệnh khóa phản hồi trễ >1 s; chuỗi chặn hai chiều khi link bão hòa | Tách kênh điều khiển khỏi kênh ảnh, hoặc ưu tiên gói nhỏ; đặt timeout cho ACK |
| **P1-09** | P1 | Lộ credential và brute-force được | `ServerApiEndpoints.cs:414-423` (trả `Password`, `InviteToken`), `:151` (login không rate limit), `:25-29` + `:46-55` (localhost auto-Host); `AccountManager.cs:59` (plaintext), `:106` | Bất kỳ ai vào được máy Host đọc toàn bộ mật khẩu; PIN 6 số brute-force trong vài phút | Toàn bộ tài khoản phòng máy bị lộ | PBKDF2 + bỏ `Password` khỏi response; rate limit theo IP; không auto-Host khi có proxy |
| **P2-01** | P2 | Polling 450 ms toàn bộ + tải frame riêng từng ô | `phongmay-app.js:634`, `:248`; `ServerApiEndpoints.cs:181-255`, `:258-268` | 30 ô × 2,2 req/s = 66 req/s, mỗi response cả danh sách + log | ~1,3 MB/s mỗi tab; lãng phí vì agent gửi 3 FPS nhưng UI vẽ 2,2 FPS | SSE delta + endpoint multiplex frame |
| **P2-02** | P2 | JPEG 4:4:4 (không subsampling) và cấp phát mới mỗi frame | `SimpleJpegEncoder.cs:189-222` (3 block/MCU), `:141`; `ScreenCaptureService.cs:143` (`w*h*3` mỗi frame) | Dung lượng frame cao hơn ~1,4–1,6× so với 4:2:0 cùng chất lượng | Tăng băng thông và CPU cho 30 máy | Chuyển 4:2:0; tái dùng buffer/`ArrayPool` |
| **P2-03** | P2 | Chụp macOS spawn 2 tiến trình + file tạm mỗi frame | `ScreenCaptureService.cs:75-112` | 3 FPS → 6 process/s; 10 FPS → 20 process/s | CPU/IO rất cao nếu bật capture thật | Giữ process sống hoặc dùng API native |
| **P2-04** | P2 | Reconnect cố định 1,5 s, không backoff/jitter, `catch` rỗng | `TcpClientAgent.cs:134-137`, `:152-159` | Server restart → 30 Agent đập cùng nhịp; lỗi handshake không có log | Khó chẩn đoán; reconnect storm nhẹ | Exponential backoff + jitter; log lý do |
| **P2-05** | P2 | Registry không bao giờ xoá entry | `WorkstationRegistry.cs:49`, `:53-59` | Đổi hostname/IP → entry cũ Offline vĩnh viễn | Danh sách phình theo học kỳ; dashboard rối | TTL xoá sau N giờ + nút dọn |
| **P2-06** | P2 | Tin IP client tự khai; broadcast lên cả NIC ảo và `255.255.255.255` | `WorkstationRegistry.cs:73`, `:114`; `SubnetBroadcastHelper.cs:15-18`, `:22-30`, `:63-66` | Máy khai IP sai (`--ip`) → hiển thị sai; broadcast thừa | Chẩn đoán sai địa chỉ; nhiễu Wi-Fi | Ưu tiên IP quan sát được; cảnh báo lệch; lọc NIC ảo theo tên/loại |
| **P2-07** | P2 | Không kiểm JPEG magic; cấp phát tới 10 MB trước khi đọc | `PacketFramer.cs:65-70`; `ClientSession.cs:93`, `:126-134` | Client lỗi khai 10 MB rồi không gửi → giữ 10 MB/kết nối | Memory DoS nhẹ; ảnh hỏng vẫn được phục vụ | Kiểm `FF D8 FF`; giới hạn theo cấu hình stream; đọc có timeout |
| **P2-08** | P2 | Telemetry chỉ đếm; `udpPackets` gộp gửi + nhận | `TelemetryService.cs:41-43`; `UdpDiscoveryService.cs:144`, `:182` | Không phân biệt mất gói với không có máy | Không đủ số liệu để chứng minh "chạy 30 máy" | Tách counter send/recv/drop; histogram độ trễ lệnh |
| **P2-09** | P2 | Thiếu test tầng API/TCP/UDP; CI chỉ deploy docs | `tests/` (8 tệp, toàn unit); `.github/workflows/deploy-docs.yml` | Refactor endpoint làm vỡ phân quyền mà không ai biết | Rủi ro cao khi sửa | Integration test 2 Agent + 1 Server; CI `dotnet build` + `test` |
| **P2-10** | P2 | `SHUTDOWN_COMPLETED` không xác minh; cancel chỉ Windows; `/api/qr` và `/api/control/stream-mode` không kiểm vai trò | `RemoteControlExecutor.cs:187-216`, `:226-242`; `ServerApiEndpoints.cs:271-275`, `:390-395` | Lệnh `shutdown` thất bại do thiếu quyền vẫn báo hoàn tất; Viewer bật Zoom HD | Báo cáo sai; Viewer làm tăng băng thông | Kiểm exit code; gate theo `CanControl`; trả lỗi thật |

### 4.2. Ghi chú cho 6 phát hiện quan trọng nhất

**P0-01 — ACK "đã khóa" trong khi OS không hề khóa.**
`ExecuteLockCommandAsync` chỉ gán `_isLocked = cmd.Locked` rồi gửi ACK với `Detail = "Đã khóa chuột & bàn phím máy ..."` (`RemoteControlExecutor.cs:60-74`). Toàn bộ "hiệu ứng" mà giảng viên thấy là overlay đỏ vẽ trong khung JPEG (`ScreenCaptureService.cs:146-162`) — chỉ đúng khi ảnh là ảnh giả lập. Grep toàn repo không có `SetWindowsHookEx`, `SendInput`, `CGEventTap`, `BlockInput`. Đây là khoảng cách lớn nhất giữa demo và đặc tả F03, và là **sai lệch ngữ nghĩa ACK**: ACK đang được dùng như "đã thực thi" trong khi thực tế chỉ là "đã nhận".

**P0-02 — "Screen stream" trên Windows là ảnh vẽ, không phải màn hình.**
`CaptureJpegFrameAsync` chỉ thử chụp OS khi `!_isSimulated && AllowRealOsCapture && !isLocked && không alert && không shutdown` (`:42-46`); bên trong, `TryCaptureRealOsScreenJpegAsync` trả `null` ngay nếu không phải macOS (`:70-73`). Mọi trường hợp còn lại đi vào `RenderWorkstationDesktopRgb` — hàm này vẽ gradient, taskbar, "code editor" giả và đồng hồ thật (`:182-260`). Vì `AllowRealOsCapture` mặc định `false`, **ngay cả trên macOS** mặc định vẫn là ảnh giả. Tài liệu F02 và trang tổng quan có ghi rõ "macOS thật", nhưng bảng ma trận lại đánh dấu F02 `[Hoàn thành]` mà không nêu hệ quả trên Windows — đây là chỗ dễ gây hiểu nhầm khi nghiệm thu.

**P0-03 — Một máy đọc chậm chặn lệnh của 29 máy còn lại.**
`DispatchToSessionsAsync` duyệt `foreach` và `await` từng `SendPacketAsync` (`TcpControlServer.cs:218-225`). `SendPacketAsync` không có timeout và nhận `ct = default` (`ClientSession.cs:70-87`); `PacketFramer.WritePacketAsync` cũng không đặt timeout ghi (`PacketFramer.cs:15-42`). Nếu một Agent ngừng đọc (treo, mất Wi-Fi nhưng socket chưa đóng), cửa sổ TCP đầy dần và `WriteAsync` treo. Khi đó: request `POST /api/control/lock` treo, các máy sau máy đó không nhận lệnh, và vì `ClientSession` giữ `_writeLock` nên cả ping của phiên đó cũng dừng. Ở quy mô 30 máy, xác suất có ít nhất một máy như vậy trong giờ thực hành là cao.

**P0-04 — Ai cũng có thể trở thành "server".**
`VerifyTag` trả `true` khi `ClusterKey` rỗng (`PacketAuthHelper.cs:31-35`), và `.env.example` để trống. `UdpDiscoveryAgent` chấp nhận mọi `DISCOVER` hợp lệ rồi gọi `OnServerDiscovered(serverIp, tcpPort)` (`:123-133`), kéo `TcpClientAgent` kết nối lại vào IP đó (`WorkstationInstance` đăng ký handler tại `WorkstationAgentInstance.cs:58-61`). Kết hợp lại: một máy bất kỳ trong LAN phát `DISCOVER` là có thể nhận quyền điều khiển 30 Agent, gửi `0x03/0x04/0x05`. Với một hệ thống có chức năng tắt máy, đây là rủi ro phải chặn trước khi bật `PHONGMAY_ALLOW_REAL_SHUTDOWN`.

**P1-02 + P1-03 — Dashboard có thể nói sai về trạng thái khóa và trạng thái online.**
Hai lỗi độc lập nhưng cùng hậu quả: nhánh update của `UpsertFromUdpDiscovery` không áp `IsLocked` (`WorkstationRegistry.cs:93-103`) dù ANNOUNCE có gửi (`UdpDiscoveryAgent.cs:185`), và `StatusBadge` coi "còn UDP trong 10 s" là `Online` bất kể TCP (`:37-39`). Sau một lần fail-safe unlock, máy đã mở khóa nhưng dashboard vẫn hiển thị `Locked`; máy đã rớt TCP nhưng vẫn hiển thị `Online`. Trong một phòng 30 máy, đây là loại sai lệch khiến giáo viên ra quyết định sai.

**P1-04 — ACK không được ràng buộc với phiên gửi.**
`ClientSession` xác thực handshake và gán `ClientId` cho phiên (`:106-120`), nhưng khi nhận `0x07 Ack` lại dùng `ack.ClientId` từ payload (`:136-146`) để cập nhật registry và đếm ACK alert. Không có kiểm tra `ack.ClientId == ClientId` của phiên, cũng không kiểm tra `CommandId` có thuộc lệnh đã phát. Vì mọi kết nối TCP đều được chấp nhận (chỉ handshake mới cần HMAC), một máy có thể mở kết nối và gửi ACK giả cho bất kỳ `ClientId` nào.

---

## 5. Đối chiếu tài liệu dự án với mã nguồn

| # | Tài liệu nói | Code thực tế | Đánh giá |
|---|---|---|---|
| 1 | `F02 [Hoàn thành]` — "truyền luồng màn hình JPEG" (`02-ket-qua-dat-duoc/01-tong-ket-chuc-nang.md:25`) | Nguồn ảnh thật chỉ macOS + mặc định tắt; Windows luôn vẽ giả (`ScreenCaptureService.cs:42-73`) | **Đúng về khung truyền, thiếu cảnh báo về nguồn ảnh.** Nên tách "truyền ảnh" và "chụp ảnh" trong ma trận |
| 2 | `F03 [Hoàn thành]` — "khóa/mở khóa chuột & bàn phím" (`:26`) | Chỉ đổi cờ RAM (`RemoteControlExecutor.cs:58-75`) | **Không đạt** nếu hiểu theo nghĩa tác động OS; tài liệu bàn giao đã thừa nhận ở mục 7.9 nhưng ma trận tổng kết thì không |
| 3 | "Fail-safe ... không bao giờ giam khóa máy trạm vĩnh viễn" (`F03:17`) | Chỉ kiểm tra trong `finally`; phụ thuộc phát hiện ngắt kết nối (`TcpClientAgent.cs:138-150`) | **Quá mạnh so với code**; half-open có thể giữ khóa lâu hơn 30 s |
| 4 | "Directed Subnet Broadcast ... khắc phục gói 255.255.255.255 bị đẩy nhầm vào card ảo" (`SubnetBroadcastHelper.cs:8-10`) | Helper vẫn thêm `255.255.255.255` (`:63-66`) và không lọc NIC loại Ethernet ảo (Docker/VMware) — chỉ bỏ Loopback/Tunnel (`:24-29`) | **Đúng một phần**; nên sửa comment hoặc lọc thêm |
| 5 | "34/34 Passed trên .NET 8.0" (`02-kiem-thu-unit-test.md:15`) | Đã chạy lại: 34/34 pass, 172 ms, target `net8.0`, SDK 10.0.401 | **Khớp.** Nhưng phạm vi hẹp: không có API/TCP/UDP |
| 6 | README yêu cầu ".NET 8.0 SDK" và `dotnet build QuanLyPhongMay.slnx` (`README.md:56,61`) | `.slnx` cần SDK ≥ 9.0.200 | **Mâu thuẫn tái lập được**; nên thêm `global.json` hoặc đổi lệnh build |
| 7 | Bàn giao: "Ping không phát hiện được kết nối chết", "session leak", "mật khẩu plaintext" | Đã kiểm chứng đúng từng dòng (`ClientSession.cs:162-181`; `TcpControlServer.cs:75-78`; `AccountManager.cs:59`) | **Chính xác** — tài liệu bàn giao là nguồn tốt, đáng tin hơn bảng tổng kết |

---

## 6. Mô hình ước lượng băng thông cho 30 máy

> **Cảnh báo: đây là mô hình tính từ tham số cấu hình và giả định nén, KHÔNG phải số đo.** Chưa có bất kỳ phép đo thực tế nào trong lượt khảo sát này. Số đo thật phải lấy từ `LastFrameBytes` và `BandwidthKbps` trong `GET /api/overview` (`ServerApiEndpoints.cs:246-247`) trên máy thật.

### 6.1. Giả định

| Tham số | Giá trị dùng | Cơ sở |
|---|---|---|
| Chế độ Grid | 480×270, quality 45, 3 FPS | `ControlModels.cs:31-38` |
| Chế độ Zoom | 960×540, quality 75, 10 FPS | `ControlModels.cs:40-47` |
| Kích thước JPEG Grid | **12–30 KB**, tâm 20 KB | Giả định: ảnh UI ít màu, nhưng encoder dùng **4:4:4** (`SimpleJpegEncoder.cs:189-222`) nên lớn hơn 4:2:0 cùng chất lượng |
| Kích thước JPEG Zoom | **60–150 KB**, tâm 90 KB | Giả định theo cùng tỷ lệ, độ phân giải ×4 |
| Overhead khung | 7 B header + 40 B TCP/IP mỗi frame | `ProtocolConstants.cs:11`; không đáng kể với frame lớn |
| Số máy | 30 | Yêu cầu bài toán |

Công thức:

```
B_mỗi_máy (Mbps) = S_frame(KB) × 1024 × 8 × FPS / 1_000_000
B_tổng    (Mbps) = 30 × B_mỗi_máy
```

### 6.2. Kết quả

| Kịch bản | KB/frame | FPS | mỗi máy | **30 máy** | Nhận xét |
|---|---:|---:|---:|---:|---|
| Grid, 1 FPS (tiết kiệm) | 20 | 1 | 0,16 Mbps | **4,8 Mbps** | An toàn cho Wi-Fi |
| Grid mặc định | 20 | 3 | 0,49 Mbps | **14,4 Mbps** | Khả thi trên LAN dây; ~30–45% airtime Wi-Fi 2,4 GHz |
| Grid, 10 FPS | 20 | 10 | 1,64 Mbps | **48 Mbps** | Vượt khả năng nhiều AP Wi-Fi |
| Zoom 1 máy (giáo viên xem) | 90 | 10 | 7,2 Mbps | 7,2 Mbps | Chấp nhận cho 1 máy |
| **Zoom toàn phòng** | 90 | 10 | 7,2 Mbps | **216 Mbps** | **Không khả thi** trên LAN 100 Mbps và Wi-Fi dùng chung |

### 6.3. Băng thông phía Dashboard (thường bị bỏ sót)

Mỗi ô ảnh gọi `GET /api/frame/{clientId}` mỗi chu kỳ 450 ms (`phongmay-app.js:248`, `:634`), tức 2,22 request/s/ô:

```
30 ô × 2,22 req/s × 20 KB ≈ 1,33 MB/s ≈ 10,7 Mbps cho MỖI tab dashboard
```

Cộng với ingress từ Agent (14,4 Mbps), card mạng Server phải chịu ~25 Mbps liên tục khi có một tab mở; hai tab là ~36 Mbps. Đáng chú ý: Agent gửi 3 FPS nhưng UI chỉ vẽ 2,22 FPS — khoảng 26% frame bị tải về rồi vứt.

### 6.4. Kết luận từ mô hình

- Grid 3 FPS cho 30 máy **nằm trong khả năng** LAN dây và Wi-Fi hiện đại, nhưng không có nhiều biên an toàn trên Wi-Fi 2,4 GHz dùng chung.
- "Zoom HD toàn phòng" **không nên cho phép** ở quy mô 30 máy; nên giới hạn 1–3 máy cùng lúc hoặc hạ FPS/quality khi nhiều máy zoom.
- Dashboard là nguồn tải thứ hai đáng kể; tối ưu UI/transport có thể giảm ~10 Mbps.

---

## 7. Test plan đề xuất (1 / 10 / 30 máy)

> Toàn bộ mục này là **kế hoạch**, chưa thực hiện. Cần phân biệt rõ **mô phỏng** (Agent in-process, ảnh vẽ giả) với **máy thật** (OS thật, hook thật) — kết quả mô phỏng không được dùng để kết luận về máy thật.

### 7.1. Phân tầng môi trường

| Tầng | Môi trường | Dùng để | **Không** dùng để |
|---|---|---|---|
| M0 | Unit test hiện có | Framer, auth, encoder, registry | Kết luận end-to-end |
| M1 | 1 Server + 1 Agent cùng máy (loopback) | Chức năng, ACK, reconnect | Đo băng thông LAN |
| M2 | 1 Server + 10 Agent trên 10 VM/host | Tải vừa, tranh chấp, reconnect storm | Kết luận về Wi-Fi thật |
| M3 | 1 Server + 30 máy thật trong phòng | Nghiệm thu cuối | — |
| M4 | 30 máy + thiết bị mạng thật (AP, switch) | Airtime, roaming, mất gói | — |

### 7.2. Ma trận ca kiểm thử

| ID | Ca | Cách làm | Số máy | Chỉ số cần ghi | Tiêu chí đạt (đề xuất) |
|---|---|---|---|---|---|
| T1 | Khám phá cơ bản | Bật Server, bật lần lượt Agent | 1/10/30 | thời gian tới khi xuất hiện; số máy | 30/30 trong ≤ 10 s |
| T2 | Trùng `ClientId` | 2 Agent cùng `--name` | 2 | số ô dashboard; frame trộn? | Phát hiện và từ chối, không gộp |
| T3 | Trùng IP | 2 Agent khai cùng `--ip` | 2 | IP hiển thị vs IP thật | Cảnh báo lệch |
| T4 | Broadcast xuyên subnet | 2 VLAN, không có relay | 10 | có thấy nhau? | Ghi nhận giới hạn, không tính là lỗi |
| T5 | Mất gói UDP 5–20% | `tc netem loss` / Clumsy | 10 | thời gian phát hiện lại | ≤ 10 s sau khi hết mất gói |
| T6 | Slow reader | `SIGSTOP` Agent hoặc chặn đọc | 1 trong 30 | độ trễ `POST /control/lock`; số máy nhận | P95 ≤ 2 s; 29/30 nhận |
| T7 | Reconnect storm | `kill -9` Server rồi bật lại | 30 | thời gian hội tụ; fd/socket | ≤ 30 s; không rò socket |
| T8 | Packet sai | Gửi magic sai, length 10 MB, length âm, JSON rác | 1 | Server có chết? có log? | Đóng phiên, không crash, có log |
| T9 | Replay DISCOVER | Bắt và phát lại trong 120 s | 1 | Agent có đổi server? | Bị từ chối khi có key |
| T10 | Rogue server | Máy khác phát DISCOVER khi key rỗng | 30 | bao nhiêu Agent bị kéo | 0 (sau khi fail-closed) |
| T11 | Fail-safe | Kill Server, giữ khóa | 30 | thời điểm mở khóa thực tế | ≤ 35 s, 30/30 |
| T12 | Trạng thái sau reconnect | Fail-safe rồi bật lại Server | 30 | badge vs trạng thái thật | Khớp 100% |
| T13 | ACK giả | Client gửi ACK `ClientId` khác | 1 | registry có đổi? | Không đổi |
| T14 | Tải bền 2 giờ | Grid 3 FPS | 30 | RSS, CPU, fd, frame loss | RSS ổn định, không tăng đơn điệu |
| T15 | Zoom đồng loạt | Bật zoom 30 máy | 30 | băng thông, CPU server | Ghi nhận điểm gãy; quyết định giới hạn |

### 7.3. Công cụ và cách đo (đề xuất)

- Băng thông/frame: đọc `LastFrameBytes`, `BandwidthKbps`, `CurrentFps` từ `/api/overview`; đối chiếu với `iftop`/`nethogs` trên Server.
- Độ trễ lệnh: log thời điểm `POST` → thời điểm ACK đầu tiên/đủ 30; cần thêm `CommandId` + timestamp (hiện chưa có).
- Rò tài nguyên: `lsof -p` / `ss -s` trước–sau 20 chu kỳ reconnect.
- Mất gói: `tc qdisc add dev ... netem loss 10%` trên Linux; Clumsy trên Windows.
- Kiểm chứng ảnh thật: so sánh ảnh nhận được với nội dung màn hình (mở một cửa sổ có nội dung ngẫu nhiên) — nếu ảnh không đổi, đó là ảnh giả.

---

## 8. Kế hoạch cải tiến đề xuất (theo thứ tự phụ thuộc)

> Đây là **đề xuất**, không phải cam kết. Thứ tự dựa trên quan hệ phụ thuộc: không thể nghiệm thu hiệu năng khi chưa có số đo; không nên bật hook OS khi kênh điều khiển còn fail-open.

| GĐ | Nội dung | Vì sao trước bước sau | Tiêu chí nghiệm thu đo được |
|---|---|---|---|
| **0. Đo lường trước** | Thêm counter: frame bytes p50/p95, ACK latency, ACK coverage, drop UDP, session count; log có cấu trúc | Mọi tiêu chí sau cần baseline | Xuất được 1 báo cáo số cho 1/10/30 máy; không đổi hành vi |
| **1. Đóng lỗ hổng điều khiển** | Fail-closed khi `ClusterKey` rỗng; ký IP/port server; ghim server sau discovery; rate limit login; hash mật khẩu; bỏ `Password` khỏi `/api/accounts` | Bật hook OS mà kênh còn fail-open = trao quyền khóa 30 máy cho bất kỳ ai | T10 = 0 Agent bị kéo; brute-force 10k lần bị chặn; response không còn trường mật khẩu |
| **2. Đúng ngữ nghĩa trạng thái** | Tách `Received` vs `Applied` trong ACK; `LinkState` UDP/TCP riêng; áp `IsLocked` từ ANNOUNCE; ràng buộc ACK theo phiên; `CommandId` + dedupe + hạn ACK | Nếu không, mọi số liệu ở GĐ 3–4 đều không tin được | T12 khớp 100%; T13 không đổi trạng thái; UI hiển thị `acked/total` |
| **3. Vòng đời phiên & chịu lỗi** | Timeout ghi/đọc; dispatch song song; dispose session cũ; timeout handshake; `LastPongUtc`; fail-safe bằng timer độc lập; backoff + jitter | Là điều kiện để chạy 30 máy ổn định | T6 P95 ≤ 2 s; T7 hội tụ ≤ 30 s; T11 ≤ 35 s; fd không tăng sau 20 chu kỳ |
| **4. Tích hợp OS (yêu cầu bắt buộc)** | Windows: capture GDI/DXGI + hook input + popup alert + shutdown có kiểm exit code; macOS: bổ sung hook hoặc tuyên bố giới hạn | Cần GĐ 1–3 để an toàn và đo được | Trên 1 máy Windows thật: ảnh khớp màn hình; phím chuột bị chặn; popup hiện; `shutdown` trả mã 0 |
| **5. Quy mô & hiệu năng** | Endpoint multiplex frame hoặc SSE; JPEG 4:2:0; giảm polling; giới hạn zoom đồng thời | Sau khi có số đo và hành vi đúng | Dashboard ≤ 8 KB/poll hoặc delta; tổng 30 máy ≤ 15 Mbps ở grid; CPU server giảm ≥ 30% |
| **6. Kiểm thử & CI** | Integration test 2 Agent + Server; CI build + test; `global.json` | Chốt hồi quy | CI xanh trên PR; có ít nhất 1 test end-to-end TCP |

**Không đề xuất** trong phạm vi này: cloud/WAN, làm lại UI, thay framework. Đúng theo yêu cầu "ưu tiên tầng mạng".

---

## 9. Tham khảo sản phẩm cùng loại (chỉ cơ chế/chức năng công bố chính thức)

> Chỉ trích thông tin sản phẩm từ trang tài liệu/trang chủ chính thức. **Không** suy đoán các sản phẩm này từng có lỗi gì; muốn kết luận lỗi lịch sử phải có issue/changelog dẫn nguồn.

| Sản phẩm | Cơ chế/kiến trúc liên quan LAN | Chức năng liên quan | Điều đáng tham chiếu cho QuanLyPhongMay | Nguồn (truy cập 06/12/2026) |
|---|---|---|---|---|
| **Veyon** | Kiến trúc Master + Service + Server + Worker; Server chạy dưới quyền cao, không cho người dùng tắt; truy cập qua VNC server tích hợp (UltraVNC); hỗ trợ Linux/Windows, **chưa hỗ trợ macOS**; có "access control rules", nếu không có rule khớp thì **từ chối và đóng kết nối** | Giám sát thumbnail, remote view/control, khóa máy, broadcast màn hình, gửi tin nhắn, tắt/reboot từ xa | (a) mô hình **fail-closed** bằng access control rule; (b) tách service chạy quyền cao khỏi tiến trình người dùng; (c) VNC làm nền cho stream thay vì tự viết | https://docs.veyon.io/en/latest/admin/introduction.html ; https://docs.veyon.io/en/latest/admin/faq.html |
| **NetSupport School** | On-premise (triển khai trong mạng nhà trường); có Technicians' Console cho quản trị viên | Giám sát màn hình học sinh, khóa/blank màn hình, chặn internet/ứng dụng, điều khiển thiết bị từ xa, gửi tin nhắn | Tách rõ **monitor** và **control**; khóa màn hình là chức năng riêng có phản hồi, không trộn với overlay | https://netsupportschool.com/ |
| **LanSchool (Lenovo)** | Triển khai **cloud-based hoặc local hosting**; hỗ trợ Mac/Windows/Chromebook | Chia sẻ màn hình, nhắn tin, bộ lọc an toàn | Bài học về **đa nền tảng**: phải chốt nền tảng đích trước khi hứa "chạy mọi nơi" | https://lanschool.com/ |

Ghi chú: tài liệu Veyon dùng **ảnh** cho sơ đồ "Network architecture" nên **không xác minh được số cổng cụ thể** từ trang này; không nêu số cổng để tránh suy đoán. Nếu cần, Codex tra tiếp trang "Configuration reference" của Veyon.

---

## 10. Điều chưa xác minh (không được coi là đã kiểm chứng)

1. **Chưa chạy Server/Agent**, chưa mở socket nào → mọi kết luận về throughput, CPU, hành vi reconnect, fail-safe theo thời gian thực đều là **suy luận tĩnh từ code**.
2. **Chưa đo kích thước JPEG thực tế**; mục 6 là mô hình, không phải số đo.
3. **Chưa kiểm chứng trên Windows** (máy khảo sát là macOS). Kết luận "không có capture Windows" dựa trên grep toàn repo, không dựa trên chạy thử.
4. **Chưa kiểm chứng UDP broadcast** qua nhiều subnet/VLAN, Wi-Fi roaming, AP isolation, hay hành vi `SO_REUSEPORT` trên Windows khi nhiều Agent cùng host.
5. **Chưa kiểm chứng** việc Server bind UDP `:9999` đồng thời với Host Agent in-process trên Windows (hai socket cùng cổng) — có thể ảnh hưởng discovery của Host Agent.
6. **Chưa kiểm chứng** `QrSvgGenerator` đúng chuẩn ISO/IEC 18004 bằng đầu đọc thật; test hiện chỉ đảm bảo sinh SVG không ném exception.
7. **Chưa xác minh** số liệu "35 tệp / 5.294 dòng" theo cách tài liệu mô tả; con số tái lập được là 27 tệp nguồn + 8 tệp test = 35 tệp, 5.294 dòng (đã loại `bin/obj`).
8. **Chưa đánh giá** chất lượng `phongmay.css`/`index.html` (ngoài phạm vi ưu tiên tầng mạng).
9. **Chưa tra** changelog/issue của Veyon/NetSupport/LanSchool; bảng mục 9 chỉ mô tả cơ chế công bố, không kết luận lịch sử lỗi.
10. **Chưa xác minh** liệu `dotnet build QuanLyPhongMay.slnx` có chạy được với SDK 8 (suy luận từ định dạng `.slnx` và ghi chú trong tài liệu bàn giao); máy khảo sát chỉ có SDK ≥ 6 nhưng test chạy trên SDK 10.

---

## 11. Phụ lục — lệnh tái lập

```bash
cd /Users/caotiendattx/Developer/DoAnLapTrinhMang
git rev-parse --abbrev-ref HEAD
git log -1 --format='%H%n%an%n%ad%n%s'
git status --porcelain=v1
dotnet --version
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --nologo -v q
find src -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*' -exec wc -l {} +
```

Kết quả mong đợi (đã quan sát): nhánh `main`, HEAD `1a81fdd…`, 1 tệp dirty, `34/34` test pass trong ~172 ms.

---

*Hết báo cáo WB-01. Không có thay đổi nào được thực hiện ngoài việc tạo tệp này và thư mục chứa nó.*
