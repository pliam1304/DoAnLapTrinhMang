---
id: graphify-source-audit
title: Graphify source audit P0–P6
---

# Graphify source audit P0–P6

Ngày audit: **11/12/2026**. Đây là audit provenance/freshness và bản đồ đường đi mạng; không phải bằng chứng nghiệm thu LAN/Windows.

## Kết luận ngắn

- Graphify **có sẵn cục bộ**, phiên bản `0.9.102`, tại `/Users/caotiendattx/Developer/Foundation-Project/.venv/bin/graphify`; không có trên `PATH`. Interpreter được ghi trong `graphify-out/.graphify_python`.
- `graphify-out/` hiện tại **không đủ tươi để làm nguồn P0–P6**. `GRAPH_REPORT.md` ghi 188 file/1.749 node/5.419 edge, nhưng node vẫn trỏ tới `src/Nega.*`; source hiện hành là `src/QuanLyPhongMay.*`. Manifest cũ còn thiếu các file P3–P5/P6 và nhận diện 6 đường dẫn đã biến mất.
- Đã chạy extraction local an toàn vào `/private/tmp/graphify-source-audit` với `extract . --code-only --no-cluster --out ...`: **72 code files, 1.338 nodes, 5.103 edges**, không gọi LLM và không ghi đè `graphify-out/`. Extraction này xác nhận source hiện hành, nhưng không chứa semantic graph của 145 tài liệu nên **chưa phải graph P0–P6 đầy đủ**.

## Provenance và freshness

| Kiểm tra | Kết quả | Ý nghĩa |
|---|---|---|
| Executable | `graphify 0.9.102`; shebang cũ nhưng symlink interpreter hiện chạy được | Có thể audit/rebuild cục bộ; không được giả định `PATH` đã cấu hình |
| Artifact hiện tại | `graphify-out/GRAPH_REPORT.md`, `graph.json`, `manifest.json` lúc khoảng 10:35–10:36 | Chỉ là snapshot trước các thay đổi buổi trưa |
| Manifest | 128 entry; 6 entry bị missing; 6 entry đổi mtime; khoảng 442 file hiện tại nằm ngoài manifest (gồm source, docs, tests và P3/P5 evidence) | Incremental graph chắc chắn stale |
| Fresh code-only run | `/private/tmp/graphify-source-audit/graphify-out/graph.json`, 72 file code, 1.338 node, 5.103 edge | Đọc đúng tên/path hiện tại; bỏ qua docs/ảnh theo chủ ý `--code-only` |
| Giới hạn extractor | `Program.cs` không sinh symbol; `.env.example`, `.gitignore`, favicon và CSS không được phân loại | Không coi graph là inventory tuyệt đối; cần đọc source/config trực tiếp |

Không có Graphify skill trong các thư mục skill đã kiểm tra và không có lệnh `graphify` trên `PATH`; chỉ có package/CLI trong virtualenv nói trên. Không upload source, không gọi backend LLM, không cài skill và không chạy `install`.

## Bản đồ nguồn hiện hành (đường đi mạng quan trọng)

| Đường đi | Điểm Graphify/nguồn cần đọc | Vai trò trong P0–P6 |
|---|---|---|
| UDP discovery | `src/QuanLyPhongMay.Server/Discovery/UdpDiscoveryService.cs:19-190`; `src/QuanLyPhongMay.Agent/Discovery/UdpDiscoveryAgent.cs:19-215`; model `src/QuanLyPhongMay.Common/Models/DiscoveryModels.cs` | DISCOVER broadcast, ANNOUNCE/heartbeat, registry update; P3/P5 vẫn cần evidence hai host/LAN |
| Agent TCP lifecycle | `src/QuanLyPhongMay.Agent/TcpClient/TcpClientAgent.cs:209-299,439-467,663-927` | reconnect, handshake, frame/command loops, ACK theo đúng session, watchdog/fail-safe |
| Server TCP session | `src/QuanLyPhongMay.Server/TcpServer/ClientSession.cs:168-190,424-475` | TLS gate (khi options có), handshake identity, ACK ownership và close/timeout |
| Server dispatch/control | `src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs:145-183,320-394,418-508` | command dispatch, retry descriptor/reservation, lock/alert/shutdown và registration |
| ACK ledger | `src/QuanLyPhongMay.Server/TcpServer/PendingCommandLedger.cs:211-228,368+`; `RetryReservationCoordinator.cs:26-153` | gate ID/type/ClientId/attempt, cached terminal result, atomic retry reservation |
| TLS/trust startup | `src/QuanLyPhongMay.Common/Security/SecurityStartupLoader.cs:22-130`; `CertificateLoader.cs:28-100`; `TcpTlsOptions.cs`/`SecurityProfile.cs` | profile `dev|lan`, certificate identity/trust/fail-closed; loopback code không thay thế provisioning/LAN acceptance |
| Agent side effects | `src/QuanLyPhongMay.Agent/Control/RemoteControlExecutor.cs:19-217`; `Capture/ScreenCaptureService.cs` | lock/unlock, alert, shutdown, ACK semantics và capture fallback; P4 Windows/OS vẫn là gap |

Fresh Graphify AST god-nodes cũng khớp các hub chính: `WorkstationRegistry` (144), `TelemetryService` (143), `LockInputPayload` (76), `TcpClientAgent` (74), `ClientSession` (64), `TcpControlServer` (53), `QuanLyPhongMayRuntimeConfig` (41), `PendingCommandLedger` (39). Đây là navigation evidence, không phải acceptance evidence.

## Đối chiếu P0–P6

Graphify không tự chứng minh phase status. Đối chiếu phải dùng [review độc lập P0–P6](./13-review-doc-lap-p0-p6.md) và tracker/evidence hiện hành:

- **P0:** documentation/baseline có; cần cùng snapshot và không dùng graph cũ làm source of truth.
- **P1:** TCP lifecycle/identity có regression local; các node fresh nêu đúng `TcpClientAgent`/`ClientSession`; chưa suy ra LAN/Windows.
- **P2:** ACK/retry/heartbeat/reconnect có source path và test local; ledger graph chỉ là cấu trúc, không thay thế test result hay exactly-once claim.
- **P3:** TLS/trust/HTTPS và negative loopback tests có trong source; provisioning, rotation/revocation và LAN two-host vẫn chưa được Graphify hoặc test local chứng minh.
- **P4:** capture/lock/alert/shutdown có adapter/executor, nhưng Graphify không chứng minh native Windows effect, quyền interactive session hay safe shutdown.
- **P5:** code có UDP broadcast và cohort/loopback tests; không có bằng chứng từ graph cho 1/10/30 máy vật lý, NIC metrics, soak hay UDP two-host.
- **P6:** CI/docs/release files phải audit trực tiếp trên HEAD; snapshot graph cũ bỏ sót workflow/docs mới, nên không dùng report 10:36 để claim release/CI.

## Khuyến nghị dùng lại Graphify

1. Khi cần graph đầy đủ P0–P6, chạy lại extraction từ HEAD sạch với docs enabled và backend đã được người dùng cho phép; lưu timestamp, commit, version, command, backend/model và số file/node/edge.
2. Giữ output mới ở thư mục audit riêng trước khi thay thế `graphify-out/`; so sánh manifest và kiểm tra rename `Nega.* → QuanLyPhongMay.*`.
3. Đính kèm Graphify report như navigation aid; acceptance vẫn lấy từ test logs, CI run, Windows/LAN runbook và evidence docs.

## Phạm vi đã bỏ qua

Không chạy semantic LLM, không upload source, không cài skill, không sửa production code, không commit và không xóa `graphify-out/`. Rủi ro còn lại: extraction `--code-only` không đọc 145 tài liệu nên không thể thay thế một lần rebuild semantic được cấp phép.
