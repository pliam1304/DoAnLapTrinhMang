---
id: hop-dong-ack-replay-va-retry
title: Hợp đồng ACK replay và retry (P2d2)
---

# OC-08 / P2d2 — Hợp đồng ACK replay và retry

Ngày: 10/12/2026. Mốc đối chiếu: `f6f1c95` (OC-07/P2d1 đã được nghiệm thu loopback).

**Trạng thái: thiết kế CHỜ REVIEW (chưa được review toàn bộ). T1–T2 đã nghiệm thu loopback (Codex, `8caf06a`/`f85a7d1`, 182/182). T3 đã triển khai ở WB-10R, chờ review lại; T4 đã triển khai policy thuần ở SUB-01; T6 đã triển khai Agent duplicate/snapshot ở SUB-02; T7 đã triển khai registry snapshot ở SUB-03; T4/T6/T7 CHỜ REVIEW; T5/T8 chưa làm.** P2d2 **không** được đánh dấu hoàn tất và **chưa** nghiệm thu retry end-to-end. Xem §11–§12 cho phần đã làm, các bất nhất đã hiệu chỉnh và giới hạn.

## 0. Kết luận điều hành

1. **Retry là hành động tường minh của người vận hành, không phải timer tự động.** Chỉ retry sau kết quả cuối `Expired`, `SessionLost` hoặc `WriteFailed`; không retry sau `Acknowledged`/`AckFailed`.
2. **Giữ nguyên `CommandId` cho cùng một thao tác, nhưng thêm `Attempt` tăng đơn điệu.** Cùng thao tác = cùng `CommandId` + payload/fingerprint; mỗi lần gửi lại = `Attempt + 1`. Không dùng ID mới cho retry, không dùng lại ID cũ cho payload khác.
3. **`Attempt` là trường bắt buộc để đúng, không phải metadata.** Nếu retry mở lại đúng key `(ClientId, CommandId)` mà không có attempt, một ACK cũ đến muộn có thể được nhận như ACK của lần gửi mới và đẩy registry về trạng thái cũ.
4. **ACK retry không phải bản sao ACK lịch sử.** Agent trả **ảnh chụp trạng thái hiện tại** cho LOCK/UNLOCK; lịch sử chỉ dùng để tra cứu, không dùng để tái khẳng định trạng thái hiện tại.
5. **Không retry SHUTDOWN/CANCEL_SHUTDOWN.** Không có cách an toàn để phân biệt "ACK mất" với "máy đã tắt/đang đếm ngược" bằng chứng hiện có; lệnh mới phải là một thao tác mới, có ID mới, sau khi người vận hành kiểm tra trạng thái.
6. **Không tuyên bố exactly-once qua crash/restart.** Hợp đồng chỉ bảo đảm: mỗi attempt có tối đa một kết quả dưới ledger lock; retry có thể thực thi lại sau khi Agent mất dedup, nên chỉ cho phép các thao tác chịu được điều đó (LOCK/UNLOCK idempotent; ALERT chấp nhận hiển thị lặp; SHUTDOWN không retry).
7. **Không cần `ProtocolVersion` mới trong P2d2.** Trường thêm vào là additive, JSON cũ bỏ qua được; tương thích Agent/Server cũ an toàn nhưng retry tới Agent cũ sẽ vô ích và hết hạn. Capability/version chỉ cần khi làm retry tự động hoặc replay cấp thấp.

## 1. Hiện trạng đã đối chiếu

### 1.1. Đường phát lệnh và sổ phía Server

| Hành vi hiện tại | Bằng chứng |
|---|---|
| `CommandId`/`AlertId` do Server sinh trong payload, không nhận từ caller API | `src/QuanLyPhongMay.Common/Models/ControlModels.cs:55`, `:66`, `:78`; `src/QuanLyPhongMay.Server/Bridge/ServerApiEndpoints.cs:302-311`, `:323-342`, `:354-370` |
| Server đăng ký pending **trước** khi ghi socket | `src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs:602-616` |
| `TryRegister` từ chối key `(ClientId, CommandId)` đang sống hoặc sổ đầy; không hỗ trợ retry khi entry còn pending | `src/QuanLyPhongMay.Server/TcpServer/PendingCommandLedger.cs:298-306` |
| Ghi thất bại thì gỡ entry và ghi kết quả `WriteFailed` | `src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs:627-635`; `PendingCommandLedger.cs:404-421` |
| ACK chỉ được áp registry sau khi qua cổng ID/type/ClientId/session | `src/QuanLyPhongMay.Server/TcpServer/ClientSession.cs:340-382`; `PendingCommandLedger.cs:325-397` |
| Mỗi entry kết thúc đúng một lần; cleanup phiên cũ không xoá entry mới cùng key | `PendingCommandLedger.cs:424-467`, `:546-640` |
| Kết quả cuối: `Acknowledged`, `AckFailed`, `Expired`, `SessionLost`, `WriteFailed`; lịch sử trần 128 và tuổi 1 giờ | `PendingCommandLedger.cs:32-48`, `:167-173`; `TcpControlServer.cs:284-285`; `ServerApiEndpoints.cs:254-263` |
| Timeout không đổi registry, không suy ra trạng thái OS | `PendingCommandLedger.cs:40-41`; log `ACK-TIMEOUT` trong `TcpControlServer.cs:244-282` |

### 1.2. Đường Agent

| Hành vi hiện tại | Bằng chứng |
|---|---|
| Dedup key `(CommandFamily, CommandId)` + fingerprint; duplicate completed/running trả `Duplicate` và **không gửi lại ACK** | `src/QuanLyPhongMay.Agent/Control/RemoteControlExecutor.cs:132-155`, `:185-225`, `:545-570` |
| Sổ dedup 256 entry, retention 10 phút tính từ lúc hoàn tất; không evict entry đang chạy | `RemoteControlExecutor.cs:22-29`, `:586-606` |
| Cùng ID khác fingerprint bị `Conflict`, không thực thi payload mới; sổ đầy bị `CapacityFull` | `RemoteControlExecutor.cs:551-566` |
| Lỗi ghi ACK bị nuốt nhưng ký ức hoàn tất vẫn được giữ | `RemoteControlExecutor.cs:608-623` |
| Fail-safe unlock hạ snapshot khóa và gọi executor, **không gửi ACK** | `src/QuanLyPhongMay.Agent/TcpClient/TcpClientAgent.cs:795-832`; `RemoteControlExecutor.cs:246-259` |
| Agent dùng một nguồn trạng thái khóa duy nhất (`GetFailSafeLocked`) cho executor/watchdog | `TcpClientAgent.cs:118-134`, `:769-785` |

### 1.3. Registry và giao thức

| Hành vi hiện tại | Bằng chứng |
|---|---|
| `UpdateAckState` chỉ đổi `IsLocked`/`IsShutdownPending` khi `Success=true`; `Success=false` chỉ ghi `LastAckDetail` | `src/QuanLyPhongMay.Server/State/WorkstationRegistry.cs:182-215` |
| UDP announce chỉ gán `IsLocked` khi **tạo mới** workstation; entry đã có không được cập nhật `IsLocked` từ announce | `WorkstationRegistry.cs:70-103` |
| Handshake không có protocol version/capability | `src/QuanLyPhongMay.Common/Models/ControlModels.cs:6-18` |
| ACK không có attempt, replay flag hay snapshot trạng thái | `ControlModels.cs:89-98` |
| Fail-safe mặc định 30 s; send timeout 2 s; dispatch concurrency 8 | `src/QuanLyPhongMay.Common/Protocol/ProtocolConstants.cs:26`, `:39-41` |

Bảng trên là **ảnh chụp tại `f6f1c95`**. T1 (WB-09) đã thêm `attempt`/`currentLocked`, nên dòng "ACK không có attempt…" chỉ còn đúng với baseline; xem §11 cho trạng thái hiện tại.

### 1.4. Hệ quả của hiện trạng

- **Chưa có retry:** Server có thể đăng ký lại cùng `(ClientId, CommandId)` sau khi entry cũ kết thúc, nhưng Agent coi đó là duplicate và không gửi lại ACK. Retry hiện tại sẽ lại `Expired`, không có tác dụng.
- **Nếu thêm retry mà không thêm attempt:** ACK cũ đến muộn có thể lọt vào entry mới vì cổng hiện chỉ so ID/type/session, không so "lần gửi". Đây là lỗ hổng thiết kế phải chặn trước khi bật retry.
- **Fail-safe unlock không được Server biết:** Agent không ACK, UDP announce không sửa `IsLocked` của entry đã có. Registry có thể còn `true` sau khi máy đã mở. Đây là khoảng trống đã ghi trong khảo sát (`01-khao-sat-hien-trang-workbuddy.md`, mục 0.3), không phải do P2d2 tạo ra.
- **ACK lịch sử không phải trạng thái hiện tại:** một ACK LOCK thành công chỉ chứng minh máy đã khóa tại thời điểm đó; sau fail-safe/UNLOCK mới, nó không còn đúng.

## 2. Hợp đồng danh tính và retry

### 2.1. Định nghĩa

- **Operation ID** (`CommandId` hoặc `AlertId`): định danh một thao tác logic. Giữ nguyên qua các lần retry của cùng thao tác.
- **Attempt**: số lần gửi của cùng Operation ID. Lần đầu là `0`; mỗi lần gửi lại là `+1`, không quay lui, không tái sử dụng.
- **Attempt key** phía Server: khóa **sống** của sổ vẫn là `(ClientId, CommandId)` nên không thể có hai attempt cùng lúc; `Attempt` nằm trong entry và là điều kiện khớp của ACK — ghép lại thành bộ ba `(ClientId, CommandId, Attempt)` khi đối chiếu. **Không** dùng bộ ba làm khóa dictionary: khi đó ACK cũ ra `UnknownCommand` thay vì `WrongAttempt` (trái với T13) và mở đường cho hai entry cùng một lệnh.
- **Fingerprint**: hash canonical của các trường ảnh hưởng hành vi, bỏ ID, attempt và timestamp. Dùng để phát hiện "cùng ID nhưng payload khác".
- **Retry descriptor**: bản ghi bất biến của thao tác gốc (packet type, payload đã chuẩn hóa, fingerprint, family, actor, attempt cuối, kết quả cuối, hạn retry).

### 2.2. Quy tắc bắt buộc

| # | Quy tắc | Lý do |
|---|---|---|
| R1 | Cùng thao tác ⇒ cùng `CommandId`; retry ⇒ `Attempt+1`; thao tác mới ⇒ ID mới | Để Agent dedup được, đồng thời Server phân biệt được ACK của lần gửi nào |
| R2 | Không dùng lại `CommandId` cho payload/family khác, kể cả sau khi kết quả cũ hết hạn | Tránh Agent/Server hiểu nhầm là cùng thao tác; fingerprint chỉ là lớp phát hiện, không phải giấy phép tái sử dụng |
| R3 | Retry chỉ sau `Expired`, `SessionLost`, `WriteFailed` | Đây là các kết quả "chưa biết chắc đã thực thi"; `Acknowledged`/`AckFailed` là kết quả xác định của attempt |
| R4 | `Acknowledged`/`AckFailed` + yêu cầu retry ⇒ trả kết quả đã lưu, **không ghi socket** | Không biến một kết quả xác định thành thực thi lần hai |
| R5 | Đang pending + yêu cầu retry ⇒ coalesce, không tạo attempt mới, không ghi thêm frame | Tránh hai attempt cùng sống và tránh ghi trùng |
| R6 | Retry là tường minh; không timer, không backoff tự động trong P2d2 | Chưa có bằng chứng an toàn cho tự động hóa, đặc biệt với shutdown |
| R7 | Tối đa 3 attempt cho một Operation ID; hết hạn retry sau 10 phút kể từ kết quả cuối | Tương ứng retention dedup 10 phút của Agent; quá hạn thì phải là thao tác mới |
| R8 | Retry chỉ cho `LOCK`, `UNLOCK`, `ALERT`; từ chối `SHUTDOWN`, `CANCEL_SHUTDOWN` | LOCK/UNLOCK idempotent theo trạng thái; ALERT chấp nhận hiển thị lặp; shutdown không có hợp đồng an toàn |
| R9 | Retry dùng descriptor đã lưu, không nhận payload mới từ caller | Payload không thể đổi giữa các attempt; tránh "cùng ID khác nội dung" |
| R10 | Server restart hoặc descriptor bị evict ⇒ không retry; phải phát thao tác mới với ID mới | Không còn bằng chứng attempt/kết quả để phân biệt ACK cũ với ACK mới |

### 2.3. Retry trong phiên, reconnect và restart

| Tình huống | Hành vi hợp đồng | Hệ quả observable |
|---|---|---|
| Cùng phiên, entry còn pending | Coalesce; trả trạng thái "đang chờ", không ghi frame | Không có attempt mới; kết quả cuối vẫn là kết quả của attempt đang sống |
| Cùng phiên, kết quả cuối là `Expired`/`SessionLost`/`WriteFailed` | Cho phép retry `Attempt+1` tới đúng phiên hiện tại | Entry mới; ACK cũ (attempt khác entry) bị `WrongAttempt` |
| Kết nối lại, phiên mới cùng `ClientId` | Entry cũ đã `SessionLost`; retry `Attempt+1` tới phiên mới | ACK từ phiên cũ bị `WrongSession`; ACK mới được nhận nếu đúng attempt |
| Agent vẫn sống, dedup còn entry | Không thực thi lại; trả snapshot trạng thái hiện tại (LOCK/UNLOCK) hoặc read receipt (ALERT) | Server nhận kết quả mới, registry theo snapshot |
| Agent restart, dedup mất | Có thể thực thi lại; chỉ chấp nhận với LOCK/UNLOCK (idempotent) và ALERT (hiển thị lặp) | Kết quả vẫn hữu hạn; không exactly-once |
| Server restart | Không retry; descriptor/attempt/result trong RAM đã mất | ACK cũ bị `UnknownCommand`; thao tác mới phải ID mới |
| Descriptor hết hạn/evict | Không retry | Trả lỗi "không còn descriptor"; đề nghị thao tác mới |

**Không retry sau Server restart** là quyết định có chủ ý: nếu Server không còn `lastAttempt`/descriptor, nó không thể phân biệt ACK của lần gửi cũ với lần gửi mới. Ưu tiên an toàn hơn tính tiện lợi.

### 2.4. Giới hạn, deadline và quan hệ retention

| Kho | Trần | Tuổi/hạn | Vai trò |
|---|---|---|---|
| Pending ledger | 1 024 entry | TTL 30 s; shutdown = 30 s + `DelaySeconds` | Chờ ACK của attempt đang sống |
| Agent dedup | 256 entry | 10 phút từ lúc hoàn tất | Chống thực thi lặp; nguồn cho snapshot/read receipt |
| Server result history | 128 bản ghi | 1 giờ | Bằng chứng lịch sử, API `/api/overview` trả 20 |
| Retry descriptor | 128 entry | 10 phút từ kết quả cuối | Cho phép retry; lưu payload/attempt/fingerprint |
| API `commandResults` | 20 bản ghi gần nhất | Theo result history | Hiển thị vận hành |

**Retry horizon = 10 phút**, không phải 1 giờ. Lý do: sau 10 phút Agent có thể đã purge dedup; retry sẽ thực thi lại. Với LOCK/UNLOCK điều đó còn chấp nhận được, nhưng không còn là "cùng một lần thực thi" và không nên kéo dài. Result history 1 giờ chỉ để tra cứu, không cấp quyền retry.

Khi descriptor bị evict do trần 128 hoặc quá 10 phút, Server trả `RetryUnavailable`; người vận hành phải phát thao tác mới. Không tự động tạo ID mới thay người dùng vì như vậy che mất việc thao tác cũ chưa chắc đã thực thi.

### 2.5. Payload khác nhưng trùng ID

- **Phía Server:** retry chỉ dùng descriptor gốc; API retry không nhận payload. Nếu một đường nội bộ nào đó truyền payload mới cùng ID, Server so fingerprint trước khi ghi và trả `Conflict`, không ghi socket.
- **Phía Agent:** giữ nguyên hành vi hiện tại — cùng key khác fingerprint ⇒ `Conflict`, gửi ACK `Success=false`, không thực thi payload mới (`RemoteControlExecutor.cs:551-557`).
- **Không có ngoại lệ cho retry:** retry không được "sửa" payload. Muốn đổi nội dung, phải là thao tác mới với ID mới.
- Fingerprint phải canonical và ổn định: LOCK gồm `Locked`, `Message`, `FailSafeUnlockSeconds`; ALERT gồm `Title`, `Message`, `Severity`, `RequireAck`; SHUTDOWN gồm `Action`, `DelaySeconds`, `DryRun`, `Reason`. Không đưa `CommandId`, `Attempt`, `TimestampUnixMs`, `CreatedAtUnixMs` vào fingerprint.

### 2.6. Concurrency và ACK write thất bại

- **Hai retry đồng thời:** chỉ một yêu cầu được tăng attempt và ghi frame dưới lock của retry registry/ledger; yêu cầu còn lại thấy entry pending và coalesce.
- **Retry đua với ACK:** ledger lock quyết định thứ tự. Nếu ACK thắng, entry kết thúc `Acknowledged` và retry trả kết quả đã lưu. Nếu expiry/retry thắng, entry cũ kết thúc `Expired`, entry mới `Attempt+1` được đăng ký; ACK cũ bị `WrongAttempt`.
- **Retry đua với close phiên:** entry cũ `SessionLost`; retry chỉ đi tiếp nếu có phiên mới cùng `ClientId` và descriptor còn hạn. ACK từ phiên cũ bị `WrongSession`.
- **Agent ghi ACK thất bại:** ký ức hoàn tất vẫn được giữ (`SendAckSafeAsync`), nên retry sau đó trả snapshot/read receipt mà không thực thi lại. Đây là lý do không được xoá dedup entry khi callback ACK ném lỗi.
- **Agent đang chạy khi retry tới:** không gửi ACK "thành công" giả. Agent cập nhật `ReplyAttempt` của operation đang chạy; khi operation hoàn tất, ACK cuối mang attempt mới nhất. Nếu operation không bao giờ hoàn tất, attempt mới hết hạn và người vận hành thấy `Expired`. Nếu ACK vừa được gửi nhưng mất trước khi record chuyển completed, retry có thể không nhận lại ACK; attempt đó `Expired`, không có false success.
- **Server ghi retry thất bại:** kết quả `WriteFailed` cho attempt mới; attempt đã tiêu hao, lần retry kế tiếp là `+1`, tối đa 3. Không tái sử dụng attempt đã ghi để tránh hai nghĩa cho cùng số.

## 3. Chính sách theo lệnh và loại ACK

| Lệnh | ACK tiến trình | ACK hoàn tất | ACK thất bại | Retry cùng ID | Tác động registry |
|---|---|---|---|---|---|
| `LOCK` | — | `LOCK` | `Success=false` (AckFailed, kết thúc attempt) | Có, tối đa 3, trong 10 phút | Chỉ accepted attempt được áp; `CurrentLocked=true` ⇒ `IsLocked=true`; `CurrentLocked=false` ⇒ `IsLocked=false` |
| `UNLOCK` | — | `UNLOCK` | `Success=false` | Có, tối đa 3, trong 10 phút | `CurrentLocked=false` ⇒ `IsLocked=false`; nếu đang bị khóa lại bởi lệnh mới, snapshot `true` và không mở |
| `ALERT` | — | `ALERT_READ` | `Success=false` | Có, tối đa 3, trong 10 phút | Không đổi trạng thái workstation; read receipt dedup theo `(AlertId, ClientId)` |
| `SHUTDOWN` | `SHUTDOWN` (đã bắt đầu đếm ngược) | `SHUTDOWN_COMPLETED` | `Success=false` (AckFailed, kết thúc) | **Không** | `SHUTDOWN` success ⇒ `IsShutdownPending=true`; `SHUTDOWN_COMPLETED` success ⇒ `false`; không replay ACK cũ |
| `CANCEL_SHUTDOWN` | — | `CANCEL_SHUTDOWN` | `Success=false` | **Không** | `CANCEL_SHUTDOWN` success ⇒ `IsShutdownPending=false`; không replay ACK cũ |

Ghi chú:

- "ACK thất bại" là `Success=false` và là kết quả cuối của **attempt**; nó không chứng minh thao tác chưa từng có tác động. Vì vậy không tự retry sau `AckFailed`.
- Với LOCK/UNLOCK, `Success=true` trong ACK retry chỉ có nghĩa **trạng thái yêu cầu đang đúng tại thời điểm Agent chụp snapshot**; nó không chứng minh attempt này là nguyên nhân, cũng không phải bằng chứng lịch sử. Đây là ngữ nghĩa "ensure state", không phải "execute again".
- Với `SHUTDOWN`, `SHUTDOWN` chỉ là tiến trình, `SHUTDOWN_COMPLETED` mới là hoàn tất. Một ACK `SHUTDOWN` cũ không được dùng để kết luận máy đang chờ tắt; một ACK `SHUTDOWN_COMPLETED` cũ không được dùng để kết luận máy đã tắt xong hoặc đang không chờ tắt.
- `ALERT_READ` là read receipt lịch sử, không phải trạng thái hiện tại. Retry có thể trả lại receipt đã có; không tạo popup thứ hai nếu dedup còn. Nếu Agent đã restart/mất dedup, popup có thể hiện lại — chấp nhận "at-least-once display", ghi rõ trong UI/log.

## 4. Ca LOCK thành công rồi fail-safe unlock, sau đó replay ACK cũ

Đây là ca quyết định của P2d2.

### 4.1. Diễn biến

| Mốc | Server | Agent | Registry |
|---|---|---|---|
| t0 | Gửi LOCK `L`, attempt 0 | Nhận, khóa, ghi ACK `LOCK` success | Nhận ACK, `IsLocked=true`, kết quả `Acknowledged` attempt 0 |
| t1 | Không gửi gì thêm | Fail-safe 30 s: hạ `Locked=false`, **không ACK** | Có thể vẫn `true` (khoảng trống hiện tại) |
| t2 | ACK `LOCK` cũ (attempt 0) đến muộn | — | Không có entry attempt 0 ⇒ `UnknownCommand`; nếu retry đã mở attempt 1 ⇒ `WrongAttempt`; **không đổi registry** |
| t3 | Người vận hành retry `L`, attempt 1 | Dedup completed; đọc trạng thái hiện tại `false`; ghi ACK `Success=false`, `CurrentLocked=false`, attempt 1 | Nhận ACK hợp lệ attempt 1; ghi `AckFailed`; áp `IsLocked=false`; detail nói "LOCK trước đó thành công, hiện đã mở do fail-safe" |
| t4 | Retry tiếp `L` | — | `AckFailed` là kết quả xác định; retry bị từ chối; muốn khóa lại phải lệnh mới ID mới |
| t5 | Nếu không retry | — | Registry có thể còn `true`; đây là khoảng trống state propagation, không phải lỗi replay |

### 4.2. Bất biến

1. **ACK của attempt cũ không bao giờ làm registry thành `true` sau khi entry gốc đã kết thúc.** Nó bị chặn bởi một trong ba cổng: không còn entry (`UnknownCommand`), sai attempt (`WrongAttempt`), hoặc sai phiên (`WrongSession`).
2. **ACK retry không được tái khẳng định lịch sử.** Với LOCK/UNLOCK, Agent trả `CurrentLocked` đọc từ nguồn trạng thái hiện tại (`GetFailSafeLocked`), không trả `true` chỉ vì lần đầu đã thành công.
3. **Lịch sử và hiện tại tách nhau.** Result history giữ `Acknowledged` attempt 0 như bằng chứng; kết quả attempt 1 là `AckFailed` với snapshot `false`. UI/API phải hiển thị attempt và trạng thái hiện tại riêng, không lấy bản ghi cũ làm trạng thái hiện tại.
4. **Không có "replay thành công" cho LOCK sau fail-safe.** Nếu máy hiện đang mở, câu trả lời đúng là "không còn khóa"; không được bịa `Success=true` để khớp kỳ vọng cũ.

### 4.3. Giới hạn cần nói thật

P2d2 **không** tự phát hiện fail-safe unlock nếu không có retry hoặc lệnh mới. Nguyên nhân:

- Agent fail-safe không gửi ACK (không có lệnh đang chờ để correlate).
- `UpsertFromUdpDiscovery` hiện chỉ gán `IsLocked` khi tạo mới, không cập nhật entry đã có (`WorkstationRegistry.cs:70-103`).
- Sửa UDP để luôn cập nhật `IsLocked` sẽ tạo race với ACK cũ (announce trước LOCK đến sau ACK). Cần state epoch/sequence, không nên vá nhanh trong P2d2.

Vì vậy P2d2 bảo đảm: **replay/retry không làm sai thêm**; nếu người vận hành retry, registry được sửa theo snapshot hiện tại. Việc đồng bộ trạng thái fail-safe liên tục là task nâng cao riêng (state epoch hoặc handshake state sync), không gộp vào hợp đồng ACK.

## 5. Có cần trường replay hoặc protocol version không?

### 5.1. Quyết định

| Trường | Có cần trong P2d2? | Kết luận |
|---|---|---|
| `Attempt` (payload + ACK) | **Bắt buộc** | Là thứ duy nhất phân biệt ACK của lần gửi cũ với entry retry mới; thiếu nó thì retry không an toàn |
| `CurrentLocked` (ACK, nullable) | **Bắt buộc cho LOCK/UNLOCK** | Truyền trạng thái hiện tại để Server không áp lịch sử; cũng sửa được registry khi retry sau fail-safe |
| `IsReplay`/`ReplayOf` (ACK) | Không bắt buộc | `Attempt > 0` + log/detail đủ cho audit; thêm cờ không giải quyết được race nếu thiếu attempt |
| `ProtocolVersion`/capability (handshake) | Không bắt buộc trong P2d2 | Trường additive tương thích; chỉ cần để tránh retry vô ích tới Agent cũ hoặc làm replay cấp thấp |
| Nonce/HMAC cho ACK replay | Nâng cao | Cần nếu muốn chống kẻ có cluster key phát lại ACK; P2d2 chỉ chống ACK cũ/trùng trong vận hành bình thường |

**Không dùng "replay flag" thay cho attempt.** Một ACK cũ có `IsReplay=true` vẫn có thể bị nhận nếu Server không biết nó thuộc lần gửi nào. `Attempt` là khóa đối chiếu; `IsReplay` chỉ là nhãn.

### 5.2. Tương thích

| Kết hợp | Hành vi |
|---|---|
| Server mới + Agent cũ | Agent bỏ qua `Attempt`; duplicate cùng ID không ACK; retry hết hạn. Không có false success; UI nên báo "Agent không hỗ trợ retry" nếu biết capability (nâng cao) |
| Server cũ + Agent mới | Server không gửi `Attempt`/không retry; Agent xử lý attempt 0 như hiện tại; ACK có trường mới bị Server cũ bỏ qua |
| Server mới + Agent mới | Đầy đủ hợp đồng |
| Server cũ + Agent cũ | Hành vi hiện tại; không retry/replay |

JSON hiện dùng `System.Text.Json` với `PacketEnvelope` (`src/QuanLyPhongMay.Common/Protocol/PacketEnvelope.cs:11-15`): trường lạ bị bỏ qua, trường thiếu nhận default (`Attempt=0`, `CurrentLocked=null`). Vì vậy không cần bump wire version cho P2d2. Điều kiện: không đổi nghĩa trường cũ, không đổi packet type, không yêu cầu Agent cũ hiểu `Attempt`.

**Phương án nhỏ nhất đủ đúng:** thêm `Attempt` + `CurrentLocked`, giữ nguyên packet type/framing, không version, không replay byte-by-byte, retry tường minh cho LOCK/UNLOCK/ALERT, cấm shutdown. Đây là lựa chọn của P2d2.

## 6. Ma trận kiểm thử

Ký hiệu lớp: **L** = ledger unit (`PendingAckLedgerTests`); **E** = executor/Agent unit (`RemoteControlExecutorTests`, `TcpClientAgent*Tests`); **I** = Agent↔Server loopback (`TcpClientAgentServerIntegrationTests` hoặc harness tương đương); **A** = API/telemetry; **C** = compatibility harness (Agent/Server cũ–mới).

| # | Trigger | Kết quả observable mong đợi | Lớp |
|---|---|---|---|
| T01 | Retry LOCK sau `Expired`, máy vẫn khóa | ACK attempt 1 success; `Acknowledged`; registry `IsLocked=true`; chỉ một lần thực thi | I |
| T02 | Retry LOCK sau `Expired`, fail-safe đã mở | ACK attempt 1 `Success=false`, `CurrentLocked=false`; `AckFailed`; registry `false`; detail phân biệt lịch sử/hiện tại | I |
| T03 | Retry UNLOCK sau `Expired`, máy đã bị LOCK mới | ACK `Success=false`, `CurrentLocked=true`; `AckFailed`; registry vẫn `true` | I |
| T04 | Retry khi entry còn pending | Coalesce; không frame thứ hai; kết quả cuối vẫn là kết quả attempt đang sống | L/I |
| T05 | Retry sau `Acknowledged` | Trả kết quả đã lưu; không ghi socket; không attempt mới | L/A |
| T06 | Retry sau `AckFailed` | Trả kết quả `AckFailed` đã lưu; không ghi socket; không attempt mới | L/A |
| T07 | Retry sau `WriteFailed` | Attempt+1; ghi một lần; kết quả mới thay thế theo attempt | L/I |
| T08 | Retry sau `SessionLost`, phiên mới cùng ClientId | ACK phiên cũ `WrongSession`; attempt mới trên phiên mới được nhận | I |
| T09 | Retry sau Server restart | `MissingDescriptor`; ACK cũ `UnknownCommand`; không ghi | I |
| T10 | Retry quá 10 phút hoặc quá 3 attempt | Từ chối; không ghi; thông báo phải dùng thao tác mới | L (ManualClock) |
| T11 | Descriptor bị evict do trần 128 | `MissingDescriptor`; không ghi; kết quả cũ vẫn tra cứu được nếu còn history | L |
| T12 | Cùng ID, payload khác | Server `Conflict` trước khi ghi; Agent `Conflict` ACK `Success=false`; không thực thi payload mới | L/E |
| T13 | ACK cũ attempt 0 đến khi entry mới attempt 1 đang sống | `WrongAttempt`; không đổi registry/telemetry | L/I |
| T14 | Hai retry đồng thời | Một attempt+1/ghi; yêu cầu kia coalesce; không hai frame | L |
| T15 | ACK sát deadline đua với retry | Đúng một kết quả cuối; hoặc `Acknowledged` rồi retry bị từ chối, hoặc `Expired` rồi attempt mới; không hai kết quả cho cùng attempt | L (ManualClock) |
| T16 | Agent ghi ACK thất bại rồi retry | Dedup completed còn; retry trả snapshot; không thực thi lại | E |
| T17 | Agent cũ + retry (không hiểu Attempt) | Duplicate không ACK; Server `Expired`; không false success | C |
| T18 | Agent mới + Server cũ | Attempt 0; ACK bình thường; trường mới bị bỏ qua | C |
| T19 | Retry SHUTDOWN | Bị từ chối trước khi ghi; không OS action; kết quả cũ giữ nguyên | L/A |
| T20 | `SHUTDOWN_COMPLETED` cũ đến sau khi có shutdown mới | Không khớp attempt/entry; registry `IsShutdownPending` của lệnh mới không bị xóa | L/I |
| T21 | Replay ACK LOCK cũ sau fail-safe (không retry) | `UnknownCommand`; registry không bị đặt lại `true` | I |
| T22 | Retry ALERT đã đọc | `ALERT_READ` success; telemetry chỉ đếm một lần cho `(AlertId, ClientId)`; không popup thứ hai nếu dedup còn | I/A |
| T23 | Retry khi operation đang chạy | Không ACK success giả; `ReplyAttempt` cập nhật; ACK hoàn tất mang attempt mới và được nhận | E/I |
| T24 | Retry sai ClientId/không quyền | 403/400; không ghi; không đổi registry | A |

Ghi chú test:

- Các test hiện có phải tiếp tục xanh: `Ack_Duplicate_AppliesOnce`, `Ack_DuplicateShutdown_IsRejectedAndCompletionStillApplies`, `Ack_FromReplacementSession_IsRejected`, `Ack_AfterExpiry_IsRejectedAndEntryIsPurged`, `Ack_NearDeadline_ProducesExactlyOneResult`, `WriteFailure_RemovesPendingAndClosesSession` (`tests/QuanLyPhongMay.Tests/PendingAckLedgerTests.cs`).
- T15 phải dùng `ManualClock` và chờ điều kiện, không sleep mù; vòng expiry thật vẫn chạy nên phải đẩy đồng hồ qua TTL đúng cách.
- T21 phải seed registry `IsLocked=false` trước khi replay (ví dụ sau một UNLOCK/announce) để chứng minh ACK cũ không kéo về `true`, không chỉ assert "vẫn true" một cách vô nghĩa.
- T17/T18 cần harness giả lập Agent/Server cũ (không có trường mới), không chỉ unit JSON.
- Không test OS action thật; `DryRun`/simulated như baseline.

## 7. Chia task implementation

Thứ tự phụ thuộc: **T1 → (T2, T6)**; T2 → T3 → T4; **T5 sau cả T6 và T7**; T6 → T7; T4 + T5 + T7 → T8. T3 có thể chạy song song T6 sau T1.

Vì sao T5 phải sau **cả** T6 và T7 (hiệu chỉnh WB-10): echo `Attempt` (T1/T6) chỉ làm ACK khớp đúng lần gửi. Retry LOCK/UNLOCK còn cần `CurrentLocked` được **áp** vào registry (T7) thì mới sửa được `IsLocked` sau fail-safe; nếu mở endpoint retry khi T7 chưa xong, retry sẽ trả `Success=false` + `CurrentLocked=false` mà registry vẫn giữ `true` — đúng cái sai mà P2d2 muốn chặn. Chỉ echo attempt là chưa đủ an toàn cho replay.

### T1 — Trường giao thức additive

**Việc:** thêm `Attempt` vào `LockInputPayload`, `EmergencyAlertPayload`, `ShutdownCommandPayload`, `AckResponsePayload`; thêm `CurrentLocked` (nullable) vào ACK; thêm `Attempt` vào `PendingCommandSpec`/`PendingCommandResult`; mặc định 0/null.

**Hiệu chỉnh ranh giới task (WB-09):** echo `Attempt` thuộc **T1**, không phải T6. Nếu Agent không echo thì trường chỉ là dead field và acceptance "ACK echo đúng `Attempt`" không thể kiểm được ở đâu. Vì vậy T1 sửa cả `RemoteControlExecutor` (5 chỗ tạo ACK + nhánh từ chối), nhưng **không** đụng semantics duplicate/snapshot/reply-attempt của T6.

**Acceptance:**
- JSON roundtrip giữ `Attempt`/`CurrentLocked`; JSON cũ thiếu trường đọc được với default; **tên các trường cũ không đổi** (Server/Agent cũ đọc theo tên).
- ACK echo đúng `Attempt`; LOCK/UNLOCK ACK có `CurrentLocked`.
- Không đổi hành vi khi không retry; build 0 warning/0 error.

### T2 — Ledger khóa theo attempt

**Việc:** entry lưu `Attempt`; `TryAccept` so `ack.Attempt`; thêm outcome `WrongAttempt`; result lưu `Attempt`; giữ key sống `(ClientId, CommandId)`.

**Thứ tự cổng (bắt buộc):** tồn tại → đúng phiên → **đúng attempt** → đúng loại → chưa thấy loại này. Cổng attempt phải đứng **trước** bước ghi nhận loại ACK: nếu đứng sau, một ACK lạc của lần gửi khác sẽ chiếm mất loại hợp lệ và ACK thật của attempt đang sống bị coi là `Duplicate` — mất xác nhận đúng vì một gói lạc.

Điều kiện khớp là **bằng** (`ack.Attempt != entry.Attempt` ⇒ `WrongAttempt`), không phải "nhỏ hơn": attempt cao hơn entry cũng là gói không thuộc lần gửi này.

**Acceptance:**
- ACK đúng attempt được nhận; ACK attempt cũ/sai bị `WrongAttempt`, không registry/telemetry.
- Retry chỉ đăng ký được sau khi entry cũ kết thúc; không hai attempt cùng sống.
- Result history có attempt; thứ tự mới nhất trước; API trả attempt; UI không được coi `CommandId` là duy nhất trong lịch sử.
- Các test cũ về duplicate/session/type vẫn xanh.

### T3 — Retry descriptor registry

**Việc:** registry bounded 128 entry/10 phút, lưu packet type + payload chuẩn hóa + fingerprint + family + actor + lastAttempt + terminal result; prune theo tuổi/dung lượng; xoá khi Server stop.

**Chốt khi triển khai (WB-10, hiệu chỉnh WB-10R):**

- **Thời điểm tạo:** sau khi `TryRegister` của ledger thành công và **trước** khi ghi socket. Lệnh bị từ chối đăng ký (trùng key/sổ đầy) thì **không** có descriptor vì chưa từng phát; lệnh ghi hỏng thì **có** descriptor với kết quả cuối `WriteFailed` — đúng R3 (WriteFailed được phép retry).
- **Không bao giờ chặn lệnh:** registry đầy/đóng/không đủ chỗ chỉ làm mất khả năng retry tương lai; `TryAdd` trả null và dispatcher vẫn ghi frame.
- **Đầy thì đẩy entry cũ nhất** (theo mốc phát đầu), không từ chối lệnh mới và **không** đụng sổ pending hay kết quả lệnh đang chạy.
- **Payload:** bản sao byte đã ghi lên wire ở lần phát đầu (`PacketEnvelope.Payload` copy), không giữ tham chiếu mảng mutable; đọc trả bản sao nữa.
- **Actor:** username của phiên API gọi lệnh (`ServerApiEndpoints` truyền `session.Username`), mặc định `"host"` cho lời gọi nội bộ. Không suy ra từ handshake Agent, không bịa.
- **Đồng hồ (hiệu chỉnh WB-10R/R1):** tuổi và thứ tự eviction dùng **đồng hồ đơn điệu** (`Stopwatch` production; seam `Func<TimeSpan>`), **không** dùng UTC. `FirstSentAtUtc` chỉ là mốc audit/hiển thị. Bản WB-10 dùng `DateTimeOffset.UtcNow` cho TTL/eviction và gọi đó là đơn điệu — **sai**, đã sửa.
- **Liên kết kết quả (hiệu chỉnh WB-10R/R2–R3):** mỗi entry có `PendingCommandRegistration` (generation); kết quả mang registration của entry nguồn và chỉ ghép khi `ReferenceEquals(descriptor.Registration, result.Registration)`. **Không** suy danh tính từ caller đang log: `TryAccept`/`TryRegister` purge toàn cục nên một lần log có thể chứa kết quả hết hạn của máy khác. Descriptor tạo muộn trong cửa sổ `TryRegister`→`TryAdd` đọc `registration.Terminal` để không mất kết quả cuối. Bản WB-10 ghép theo attempt + phiên và coi `session: null` là chấp nhận được — **sai**, đã sửa.
- **Đóng sổ:** `Clear()` khi Stop là một chiều; sau đó `TryAdd` luôn trả null nên callback/lần phát còn chạy không tạo lại descriptor.
- **Ràng buộc cho T4:** `TryAdd` giữ descriptor cũ khi key còn sống (tăng attempt là việc của T4). Vì descriptor bám registration, retry đăng ký lại cùng key **không** được dựa vào `TryAdd` để làm mới descriptor; T4 phải cập nhật descriptor hiện có (attempt, registration, reset terminal) bằng API riêng.

**Acceptance:**
- Trần/tuổi/eviction có test; descriptor evict ⇒ retry bị từ chối.
- Không giữ descriptor cho shutdown; hoặc giữ nhưng policy từ chối (chọn một, test rõ).
- Restart Server (instance mới) không còn descriptor.

### T4 — Quyết định retry

**Đã triển khai SUB-01/SUB-05:** `RetryDecisionPolicy` vẫn là hàm thuần trả `Allowed`, `CoalescedPending`, `CachedFinal`, `DeniedKind`, `DeniedHorizon`, `DeniedAttempts`, `MissingDescriptor`; không ghi socket khi denied. `RetryCapacityState` tách `PendingExists` và `Full`. `RetryReservationCoordinator` là primitive nội bộ recheck policy/capacity dưới synchronization, reserve đúng một ledger registration và advance descriptor generation; `Allowed` tự nó vẫn chỉ là snapshot, không phải reservation.

Reservation không giữ lock qua socket. Nếu ledger/descriptor thay đổi trước khi advance, primitive trả
`ReservationLost` và không tiêu attempt; sau khi reserve trả thành công, caller chịu trách nhiệm write,
cancel và finalize write failure theo lifecycle ledger hiện có. Không có rollback/exactly-once khi frame
đã có thể được ghi. Chỉ `Expired`, `SessionLost`, `WriteFailed` được advance; `Acknowledged`/`AckFailed`
cached và `SHUTDOWN`/`CANCEL` vẫn bị từ chối. First-sent horizon, payload/fingerprint/actor gốc không
đổi; attempt mới gắn registration mới. Đây là F2 precondition cho T5, chưa phải endpoint.

**Acceptance:**
- Bảng policy §3 được mã hóa thành test: LOCK/UNLOCK/ALERT allowed; SHUTDOWN/CANCEL denied.
- `Acknowledged`/`AckFailed` trả cached; `Expired/SessionLost/WriteFailed` allowed.
- Max 3, horizon 10 phút, payload mismatch conflict.

### T5 — API retry tường minh

**Việc:** `POST /api/control/retry` nhận `{ clientId, commandId }`; kiểm quyền như control hiện tại; tra descriptor; không nhận payload; trả outcome + attempt.

**Acceptance:**
- 403 cho Viewer/không quyền; 400 cho thiếu/sai ID; 404/409 cho descriptor không tồn tại/không retryable.
- Không ghi frame khi denied; audit log actor + commandId + attempt.
- Không thay đổi API control hiện tại; không nhận `commandId` từ caller ở các endpoint cũ.

### T6 — Agent duplicate/retry và snapshot

**Việc:** `CommandRecord` lưu reply attempt; duplicate completed trả snapshot LOCK/UNLOCK (`Success` theo trạng thái hiện tại + `CurrentLocked`) hoặc read receipt ALERT; duplicate running cập nhật reply attempt, không ACK success giả; Conflict/CapacityFull giữ nguyên; shutdown/cancel không retry. Mọi ACK LOCK/UNLOCK (kể cả rejection do conflict/capacity) mang `CurrentLocked` để Server không giữ trạng thái cũ.

**Acceptance:**
- T01–T03, T16, T22, T23 xanh ở lớp E/I.
- Không thực thi lại LOCK/UNLOCK/ALERT khi dedup còn.
- `CurrentLocked` đọc từ `GetFailSafeLocked`, không từ bản sao thứ hai.
- ACK attempt cũ không được gửi như attempt mới.

### T7 — Registry/telemetry theo snapshot

**Việc:** `UpdateAckState` áp `CurrentLocked` sau khi ACK accepted, kể cả `Success=false`; không áp lịch sử từ result history; telemetry read receipt dedup theo `(AlertId, ClientId)`.

**Acceptance:**
- T02/T03/T20/T21 xanh; LOCK fail-safe không bị đặt lại `true`.
- `SHUTDOWN_COMPLETED` cũ không xóa `IsShutdownPending` của lệnh mới.
- Alert retry không tăng đếm hai lần.

### T8 — Integration, log và tài liệu

**Việc:** nối T1–T7; thêm log `ACK-RETRY`, `ACK-STALE`, `ACK-SNAPSHOT`; `/api/overview` trả `attempt`; cập nhật tài liệu vận hành/UI; chạy full suite + mutation.

**Acceptance:**
- Toàn bộ ma trận §6 có test tương ứng hoặc ghi rõ test nào thuộc task nào.
- Full suite xanh, build 0 warning/0 error; mutation tối thiểu: bỏ attempt check, bỏ `CurrentLocked`, cho retry shutdown, bỏ horizon, bỏ coalesce — mỗi mutation đỏ đúng test.
- Không OS action thật/capture/benchmark; loopback macOS.
- Docs cập nhật tracker + sổ tay; P2d2 chỉ được đánh dấu hoàn tất sau review, không phải sau T8.

## 8. Tiêu chí nội bộ của P2d2 và hướng nâng cao

> **Hiệu chỉnh phạm vi (WB-09, 10/12/2026).** Bản trước đặt tiêu đề mục này là "Bắt buộc môn học",
> tức gán retry/`Attempt` thành **yêu cầu của giảng viên**. Điều đó **sai**: đặc tả môn học chỉ yêu
> cầu F04 (phát alert + đếm `ALERT_READ`), không có retry, attempt hay ACK replay. Toàn bộ nội dung
> dưới đây là **tiêu chí nội bộ do nhóm tự đặt** cho phần chịu lỗi và thuộc **cải tiến nâng cao**:
> làm được thì tốt, không làm cũng không thiếu yêu cầu môn học. Không dùng mục này để tuyên bố đồ án
> "đã đủ" hoặc "vượt yêu cầu".

### Tiêu chí nội bộ P2d2 (nhóm tự đặt — cải tiến nâng cao, không phải yêu cầu môn học)

- `Attempt` + `CurrentLocked`; ledger gate theo attempt.
- Retry tường minh cho LOCK/UNLOCK/ALERT; cấm SHUTDOWN/CANCEL.
- Descriptor bounded 128/10 phút; max 3 attempt; không retry sau restart/evict.
- Agent snapshot hiện tại, không replay lịch sử; registry chỉ áp accepted attempt.
- Ma trận test §6 ở mức loopback; không tuyên bố exactly-once.

### Nâng cao (không làm trong P2d2)

- Retry tự động có backoff/jitter và hàng đợi retry.
- Persist idempotency/descriptor qua Server restart (SQLite/file) để retry xuyên restart.
- Protocol version/capability handshake để biết Agent có hỗ trợ attempt/retry.
- Nonce/HMAC cho ACK để chống replay có chủ đích; bảo vệ cluster key.
- State epoch/sequence cho UDP announce + fail-safe để registry hội tụ mà không cần retry.
- Exactly-once end-to-end, đặc biệt với shutdown/OS action.

## 9. Rủi ro và câu hỏi review

1. **Fail-safe không tự hội tụ:** nếu không retry, `IsLocked` có thể còn `true`. Đây là gap hiện có; P2d2 không che. Cần task riêng (state epoch/handshake state sync) nếu muốn UI luôn đúng.
2. **Agent dedup mất sau 10 phút/restart:** LOCK/UNLOCK thực thi lại là idempotent; ALERT có thể hiện lại; SHUTDOWN không retry nên không bị. Phải ghi trong UI/help.
3. **Retry horizon 10 phút và max 3** là quyết định thiết kế, chưa đo vận hành. Nếu review muốn khác, đổi hằng số và test biên, không đổi semantics.
4. **`CurrentLocked` là ảnh chụp tại thời điểm Agent tạo ACK**, không phải trạng thái real-time khi Server nhận. Server coi là "last known state"; ACK đến sau có thể cũ hơn một announce mới, nhưng trong cùng phiên TCP thứ tự ACK được bảo toàn.
5. **Không có protocol version:** retry tới Agent cũ sẽ vô ích (không false success). Nếu muốn UX tốt hơn, làm capability handshake ở task nâng cao.
6. **Graphify không dùng được trong môi trường này** (binary chưa cài, repo không có `graphify-out/`, skill không thuộc repo) — phần rà call site trong tài liệu này là thủ công.

## 10. Bằng chứng và mốc

- Baseline OC-07/P2d1: **171/171 pass, 35 s** tại `f6f1c95`, nghiệm thu loopback ngày 10/12/2026. Chi tiết: `../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-10-oc-07.md`; kết luận review: `../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-10-review-oc-07.md`.
- T1–T2 (WB-09): **182/182 pass, 35 s**, build 0 warning/0 error, loopback macOS; đã nghiệm thu (`../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-10-review-wb-09.md`). Chi tiết + mutation: `../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-10-wb-09.md`.
- T3 (WB-10 → WB-10R): WB-10 **chưa nghiệm thu** (review `8b98492`/`bfacb55`, 193/193 nhưng có R1–R3). WB-10R sửa xong: **198/198 pass, 34 s**, build 0 warning/0 error, `git diff --check` sạch, loopback macOS; **CHỜ REVIEW LẠI**. T4 SUB-01: targeted **19/19 pass**, **CHỜ REVIEW**; T5–T8 chưa có code. Chi tiết T3: `../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-10-wb-10r.md`; T4: `2026-12-10-t4.md`.
- Tài liệu liên quan: `01-khao-sat-hien-trang-workbuddy.md` (mục 0.3, `IsLocked` không đồng bộ sau fail-safe), `04-theo-doi-trien-khai.md` (tracker).

## 11. Trạng thái triển khai T1–T2 (WB-09, đã nghiệm thu loopback 10/12/2026)

### 11.1. Đã làm

| Hạng mục | Nơi sửa |
|---|---|
| `Attempt` trên payload lệnh + ACK; `CurrentLocked` trên ACK | `src/QuanLyPhongMay.Common/Models/ControlModels.cs` |
| `Attempt` trên `PendingCommandSpec`/`PendingCommandResult`; outcome `WrongAttempt`; cổng attempt trong `TryAccept` | `src/QuanLyPhongMay.Server/TcpServer/PendingCommandLedger.cs` |
| Spec lấy `Attempt` từ chính payload; log lý do từ chối kèm attempt | `src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs`, `ClientSession.cs` |
| Agent echo `Attempt` (5 chỗ tạo ACK + nhánh từ chối); `CurrentLocked` trên ACK LOCK/UNLOCK thành công | `src/QuanLyPhongMay.Agent/Control/RemoteControlExecutor.cs` |
| `/api/overview` trả `attempt` | `src/QuanLyPhongMay.Server/Bridge/ServerApiEndpoints.cs` |

Hành vi lệnh thường **không đổi**: mọi entry production hiện có attempt 0 và mọi ACK hiện có attempt 0, nên cổng mới chỉ chặn đúng trường hợp lệch — mà trường hợp đó chưa phát sinh vì chưa có endpoint retry.

### 11.2. Chưa làm (giữ nguyên phạm vi)

T3 descriptor registry, T4 quyết định retry, T5 endpoint retry, T6 snapshot/duplicate phía Agent, T7 registry/telemetry theo snapshot, T8 integration + log `ACK-RETRY`/`ACK-STALE`/`ACK-SNAPSHOT`. Không có retry tự động, Agent replay, UI hay OS thật.

### 11.3. Bất nhất thiết kế đã hiệu chỉnh trong tài liệu này

1. **"Bắt buộc môn học"** — gán retry/`Attempt` thành yêu cầu giảng viên là sai; đã chuyển thành tiêu chí nội bộ + ghi rõ là cải tiến nâng cao (§8).
2. **Attempt key** — mô tả `(ClientId, CommandId, Attempt)` như khóa dictionary sẽ cho `UnknownCommand` thay vì `WrongAttempt` (trái T13); đã sửa thành khóa sống 2 thành phần + attempt là điều kiện khớp (§2.1).
3. **"Attempt thấp"** — chỉ nói một chiều; attempt cao hơn cũng là gói không thuộc lần gửi này, nên điều kiện là **khác** (§2.3, §7-T2).
4. **Ranh giới T1/T6** — T1 yêu cầu "ACK echo đúng `Attempt`" nhưng T6 mới là task đụng Agent; nếu giữ nguyên thì T1 không thể nghiệm thu. Echo đã chuyển vào T1, snapshot/duplicate vẫn ở T6 (§7-T1).

### 11.4. Finding chưa sửa (cần review quyết định)

- **F1 — `TryRegister` chỉ trả `bool`.** R5 cần phân biệt "đang pending nên coalesce" với "sổ đầy nên từ chối", nhưng cả hai hiện trả `false` và dispatcher ghi cùng một log. T4/T5 sẽ không thể trả `CoalescedPending` khác `DeniedCapacity` nếu không đổi chữ ký. Chưa sửa vì thuộc T4.
- **F2 — Thứ tự T5 là điều kiện an toàn, không chỉ là thứ tự tiện lợi (đã chốt ở WB-10: T5 sau cả T6 và T7).** Agent echo `Attempt` của payload; nếu Server gửi attempt 1 khi Agent chưa hiểu attempt (T6 chưa xong, hoặc Agent bản cũ) thì ACK mang attempt 0 và bị `WrongAttempt` ⇒ kết quả `Expired`. **Không** có false success, nhưng retry vô ích. Và nếu T7 chưa xong thì retry LOCK/UNLOCK trả `CurrentLocked` mà registry không áp — `IsLocked` vẫn sai sau fail-safe. Vì vậy: không mở endpoint retry trước khi cả T6 và T7 xong.
- **F3 — `CurrentLocked` mới chỉ nằm trên wire.** `WorkstationRegistry.UpdateAckState` vẫn chỉ áp `Success=true`; ACK `Success=false` + `CurrentLocked=false` **không** hạ `IsLocked`. Ca fail-safe §4.1 (t3) vì thế **chưa hội tụ** ở T1–T2. Đó là việc của T7; không được đọc T1–T2 là "đã sửa khoảng trống fail-safe".
- **F4 — Chưa có nơi tiêu thụ `commandResults`.** Đã rà Dashboard hiện tại: không có chỗ nào đọc `commandResults`, nên yêu cầu "UI không được coi `CommandId` là duy nhất trong lịch sử" hiện là ràng buộc **cho tương lai**, không phải lỗi đang tồn tại. API đã trả `attempt` để nơi tiêu thụ sau này ghép cặp `(CommandId, attempt)`.

### 11.5. Giới hạn của bằng chứng

Loopback macOS, cổng 0, capture simulated; TTL/attempt test dùng seam đồng hồ nội bộ; chưa LAN/Windows/30 máy/TLS/UI/OS thật/benchmark. Projection `/api/overview` được kiểm ở tầng DTO + serialize camelCase, **không** qua HTTP host thật (bộ test hiện không dựng host; chạy app thật sẽ bind UDP/TCP và bật simulator). Graphify vẫn không dùng được (binary chưa cài, repo không có `graphify-out/`, skill thuộc dự án khác) → rà call site thủ công.

## 12. Trạng thái triển khai T3 (WB-10 + WB-10R, CHƯA NGHIỆM THU — chờ review lại 10/12/2026)

### 12.1. Đã làm

| Hạng mục | Nơi sửa |
|---|---|
| `RetryDescriptor` (payload copy, fingerprint, family, actor, attempt, kết quả cuối, registration) + `RetryDescriptorRegistry` (128/10 phút, evict cũ nhất, `Clear` một chiều) | `src/QuanLyPhongMay.Server/TcpServer/RetryDescriptorRegistry.cs` |
| Đồng hồ: `FirstSentAtElapsed` (Stopwatch, TTL/ordering) tách khỏi `FirstSentAtUtc` (audit); seam `Func<TimeSpan>` + `Func<DateTimeOffset>` | `RetryDescriptorRegistry.cs` |
| `PendingCommandRegistration` (generation) trên mỗi entry; `PendingCommandResult.Registration`; terminal ghi lên registration | `src/QuanLyPhongMay.Server/TcpServer/PendingCommandLedger.cs` |
| Tạo descriptor trong `SendOneAsync` sau `TryRegister`, trước write; copy terminal khi descriptor tạo muộn; seam `AfterRegisterOverride`; ghép `WriteFailed`; `Clear` khi Stop; fingerprint canonical; `expiryPollInterval` | `src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs` |
| Ghép kết quả ACK/`SessionLost`/`Expired` theo registration của result, không theo caller | `ClientSession.cs`, `TcpControlServer.cs` |
| Seed cho LOCK/UNLOCK/ALERT; `seed: null` cho SHUTDOWN/CANCEL | `TcpControlServer.Send*CommandAsync` |

**Không** thêm endpoint retry, không tự gửi lại, không đổi wire/framing, không đổi hành vi phát lệnh:
descriptor là bản ghi phụ, sai/thiếu chỉ làm retry tương lai không khả dụng.

### 12.2. Quyết định đã chốt

- Danh tính `(ClientId, CommandId)`: broadcast tạo một descriptor cho **mỗi** máy, cùng `CommandId` khác `ClientId`.
- Tuổi tính từ **lần phát đầu**, đọc không gia hạn; biên dùng `>=` (đúng 10 phút là hết hạn).
- Tuổi và eviction dùng **đồng hồ đơn điệu**; UTC chỉ audit. (Hiệu chỉnh WB-10R/R1 — bản WB-10 dùng UTC.)
- Đầy 128 thì đẩy entry cũ nhất theo elapsed; **không** xoá pending, **không** đổi kết quả lệnh đang chạy.
- Payload là bản sao byte trên wire; `PayloadSnapshot` trả bản sao mỗi lần đọc.
- `Actor` lấy từ tham số `actorUsername` của lệnh (nguồn: `session.Username` ở API; `"host"` cho lời gọi nội bộ).
- Kết quả cuối ghi một lần, chỉ khi **cùng registration** với entry nguồn. Attempt được bảo đảm gián tiếp
  vì mỗi entry chỉ có một attempt. (Hiệu chỉnh WB-10R/R2 — bản WB-10 ghép theo attempt + phiên.)
- Descriptor tạo muộn trong cửa sổ `TryRegister`→`TryAdd` đọc `registration.Terminal`, không treo "đang chờ".
  (Bổ sung WB-10R/R3.)

### 12.3. Giới hạn của T3

- Descriptor giữ tham chiếu `ClientSession` để T4 biết retry đi tới phiên nào; phiên đã đóng vẫn được giữ theo descriptor tối đa 10 phút (tối đa 128 object).
- Chưa có caller production nào tạo attempt > 0, nên phần "generation cũ không ghi đè" được kiểm bằng API registry với registration thật từ ledger (T5 sẽ là caller thật).
- Descriptor **không** phải nguồn sự thật: không có nó thì lệnh vẫn chạy và vẫn có kết quả trong lịch sử; chỉ retry là không khả dụng.
- Chưa kiểm tải 128 entry đồng thời trên LAN thật; trần/tuổi là lựa chọn thiết kế.
- **Ràng buộc T4:** `TryAdd` giữ descriptor cũ khi key còn sống; retry phải cập nhật descriptor hiện có
  (attempt, registration, terminal) bằng API riêng, không dựa vào `TryAdd`.

### 12.4. Hiệu chỉnh WB-10R (giữ lịch sử)

1. **R1 — "đồng hồ đơn điệu" là sai.** WB-10 dùng `DateTimeOffset.UtcNow` cho TTL/eviction và báo cáo ghi
   là đơn điệu. WB-10R tách `FirstSentAtElapsed` (Stopwatch) khỏi `FirstSentAtUtc` (audit) và thêm
   regression UTC nhảy lùi/tiến.
2. **R2 — mất ownership khi ghép kết quả.** WB-10 truyền `this` cho cả danh sách `finalized` toàn cục của
   `TryAccept`, nên kết quả hết hạn của máy B bị từ chối vì caller là A và mất vĩnh viễn. WB-10R dùng
   `PendingCommandRegistration` của entry nguồn; `TryAttachResult` không còn nhận tham số phiên.
3. **R3 — mất terminal trong cửa sổ đăng ký.** WB-10 không có liên kết giữa entry và descriptor tạo muộn.
   WB-10R copy `registration.Terminal` khi `TryAdd` và có seam `AfterRegisterOverride` để kiểm tất định.

Bằng chứng đỏ/xanh và giới hạn: `../03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-10-wb-10r.md`.
