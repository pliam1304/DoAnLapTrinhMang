---
id: noi-dung-so-do
title: Nội dung sơ đồ kiến trúc và luồng mạng
---

# Nội dung sơ đồ kiến trúc và luồng mạng

Tài liệu này là chú thích để vẽ lại sơ đồ trong báo cáo môn học. Các tên lớp, cổng và packet lấy từ source hiện hành; các nhãn “hypothetical complete” chỉ mô tả semantics mong muốn khi đủ môi trường nghiệm thu, không phải kết quả test đã đạt.

## 1. Ngữ cảnh hệ thống

```mermaid
flowchart TB
    Teacher[Giáo viên / quản trị viên]
    Browser[Dashboard browser]
    Server[QuanLyPhongMay.Server]
    Agent[QuanLyPhongMay.Agent]
    OS[OS thật hoặc simulator]
    Teacher --> Browser
    Browser <-->|HTTP :5050 / HTTPS lan| Server
    Server -- UDP :9999 --> Agent
    Agent -- UDP :9999 --> Server
    Server <-->|TCP :8888| Agent
    Agent --> OS
```

Browser gọi API/dashboard; Server sở hữu registry, telemetry, discovery, TCP control và HTTP bridge; Agent sở hữu capture, frame sender, command receiver, fail-safe và adapter side effects. Simulator dùng overlay JPEG, không đại diện cho Windows native effect.

## 2. Component view

```mermaid
flowchart LR
    subgraph Server
      UDS[UdpDiscoveryService]
      TCS[TcpControlServer]
      CS[ClientSession]
      L[PendingCommandLedger]
      R[RetryReservationCoordinator]
      WR[WorkstationRegistry]
      TEL[TelemetryService]
      API[ServerApiEndpoints]
    end
    subgraph Agent
      UDA[UdpDiscoveryAgent]
      TCA[TcpClientAgent]
      CAP[ScreenCaptureService]
      EX[RemoteControlExecutor]
      AD[Input/Alert adapters]
    end
    UDS --> WR
    TCS --> CS --> L
    TCS --> R
    CS --> WR
    TCS --> TEL
    API --> WR
    API --> TEL
    UDA --> TCA
    TCA --> CAP
    TCA --> EX --> AD
    TCA <-->|TCP packets| CS
    UDS <-->|UDP discovery| UDA
```

## 3. Deployment view

```mermaid
flowchart LR
    subgraph Host_Server[Server host]
      SVC[Server process<br/>HTTP 5050 · UDP 9999 · TCP 8888]
    end
    subgraph Host_Agent[Agent host(s)]
      AG1[Agent process]
      AG2[Agent process / simulator]
    end
    SVC <-->|same LAN broadcast domain| AG1
    SVC <-->|loopback demo or LAN| AG2
    N[CA/cert/key + firewall/NIC prerequisites] -.-> SVC
    N -.-> AG1
```

`dev` mặc định bind loopback và simulator có thể chạy cùng host. `lan` cần certificate/trust material và firewall/NIC phù hợp. Sơ đồ không tuyên bố LAN two-host hay 30 physical agents đã nghiệm thu.

## 4. Discovery sequence

```mermaid
sequenceDiagram
    participant S as UdpDiscoveryService
    participant A as UdpDiscoveryAgent
    participant R as WorkstationRegistry
    S->>A: DISCOVER broadcast :9999 (TCP port/profile metadata)
    A->>S: ANNOUNCE/heartbeat :9999 (ClientId, hostname, IP, locked)
    S->>R: UpsertFromUdpDiscovery(announce, remote IP)
    Note over S,A: UDP loss is tolerated; periodic announce/broadcast repeats
```

UDP source IP là discovery hint. Identity cuối của profile LAN thuộc TLS/application handshake, không được suy ra chỉ từ broadcast.

## 5. TCP, JPEG và control/ACK sequence

```mermaid
sequenceDiagram
    participant A as TcpClientAgent
    participant C as ClientSession
    participant T as TcpControlServer
    participant L as PendingCommandLedger
    A->>C: TCP connect :8888
    opt Profile LAN
        A->>C: TLS/mTLS authenticate (CA + identity)
        Note over A,C: Reject trước application handshake nếu TLS không hợp lệ
    end
    A->>C: HANDSHAKE(ClientId, metadata)
    C->>T: validate handshake/session identity
    A->>C: SCREEN_FRAME(JPEG) framed packet
    C->>T: update latest frame/telemetry
    T->>L: register command(ClientId, CommandId, attempt, ACK types)
    T->>C: CmdLockInput / CmdAlert / CmdShutdown
    C->>A: command packet
    A->>A: dedup + adapter/policy result
    A->>C: ACK(success/failure, ClientId, CommandId, attempt)
    C->>L: accept only matching session/id/type/attempt
```

Framing do `PacketFramer` xử lý: magic `0xAA55`, một byte `PacketType`, payload length 4 byte big-endian và payload. JPEG là payload của `SCREEN_FRAME`; không có HTTP endpoint invent thêm cho luồng ảnh.

Các nhãn HANDSHAKE/SCREEN_FRAME trong sơ đồ là tên diễn giải; enum thực là `Handshake`/`ScreenFrame`. ACK ALERT_READ là loại kết quả trong payload `Ack`, không phải enum packet riêng. Dashboard lấy ảnh từ API Server; sơ đồ trên chỉ vẽ kênh TCP Agent–Server.

## 6. Reconnect và state machine

```mermaid
stateDiagram-v2
    [*] --> Discovering
    Discovering --> Connecting: DISCOVER/target endpoint
    Connecting --> Handshaking: TCP connected
    Handshaking --> Streaming: valid HANDSHAKE + initial JPEG
    Handshaking --> Backoff: timeout/rejected TLS/identity
    Streaming --> Streaming: JPEG/PING/PONG/command
    Streaming --> Backoff: EOF/write/read failure
    Backoff --> Connecting: bounded reconnect delay
    Streaming --> FailSafeUnlock: inbound liveness timeout while locked
    FailSafeUnlock --> Streaming: adapter Applied (hypothetical complete)
    FailSafeUnlock --> Backoff: session lost/stop
```

State `Applied` trong bản hoàn chỉnh nghĩa là adapter side effect đã xác nhận. Hiện simulator có adapter Applied cho overlay/policy; real input lock và native alert chưa có OS adapter nên trả unsupported/failed, không được gọi là Windows acceptance.

## 7. Security boundaries

```mermaid
flowchart LR
    D[dev profile<br/>loopback only] -->|no LAN claim| S[Startup validation]
    L[lan profile] --> S
    S --> CA[CA + cert/key + typed identity]
    CA --> TLS[TCP mTLS / HTTPS]
    TLS --> APP[Handshake + ClientId + ACK ledger]
    UDP[UDP DISCOVER/ANNOUNCE] -. hint only .-> APP
```

- Startup loader validate profile/material trước listener.
- Server map Agent identity theo contract `urn:phongmay:agent:{ClientId}`; custom unmapped identity bị reject sớm.
- ACK chỉ được ledger chấp nhận khi đúng command ID, loại ACK, ClientId/session và attempt.
- HMAC/discovery metadata không thay thế trust identity của TLS.
- Không đưa private key, invite secret hoặc raw credentials vào sơ đồ/báo cáo.

## 8. Legend và hướng dẫn trình bày

| Ký hiệu | Nghĩa |
|---|---|
| Mũi tên liền | Luồng runtime hoặc dependency chính |
| Mũi tên hai chiều | Kênh song công TCP |
| Mũi tên nét đứt | Metadata, trust prerequisite hoặc discovery hint |
| `:9999` | UDP discovery/announce |
| `:8888` | TCP JPEG/control/ACK |
| `:5050` | Dashboard HTTP; HTTPS khi profile `lan` |
| `Applied` | Side effect adapter đã xác nhận; simulator có thể đạt, OS thật cần acceptance riêng |
| `Failed/Unsupported` | Không được nâng thành success hoặc Windows readiness |

Khi đưa vào báo cáo, đặt bốn sơ đồ chính theo thứ tự: context → components → deployment → sequence/state. Phần security đặt sau luồng runtime để người đọc phân biệt “đã có trong source” với “cần môi trường đích để nghiệm thu”.
