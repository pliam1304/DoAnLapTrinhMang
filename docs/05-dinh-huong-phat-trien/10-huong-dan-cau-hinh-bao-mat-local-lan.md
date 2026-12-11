---
id: huong-dan-cau-hinh-bao-mat-local-lan
title: Hướng dẫn cấu hình bảo mật local và LAN
---

# Hướng dẫn cấu hình bảo mật local và LAN

Ngày ghi nhận: 11/12/2026
Trạng thái: **OPERATIONAL_DRAFT — cần reviewer xác nhận trên HEAD hiện tại**

Tài liệu này mô tả cách đọc cấu hình và chuẩn bị certificate cho nhánh P3. Nó
không phải bằng chứng đã triển khai trên LAN 30 máy, không thay thế nghiệm thu
Windows/OS, và không biến test loopback thành production readiness. P3 TLS/mTLS,
fail-closed và rotation là hardening bổ sung; yêu cầu môn học về UDP discovery,
TCP framing/JPEG, control/ACK và Dashboard phải được chứng minh bằng evidence
riêng.

## 1. Hai profile và nguyên tắc an toàn

`QuanLyPhongMayRuntimeConfig` đọc biến môi trường của process trước, sau đó đọc
`.env` đầu tiên tìm thấy khi đi ngược từ current directory hoặc
`AppContext.BaseDirectory` (tối đa sáu cấp). Cấu hình được nạp một lần khi
process khởi động; đổi file khi process đang chạy không reload.

| Profile | Bind được phép | HTTP/TCP | Simulator | Ý nghĩa |
|---|---|---|---|---|
| `dev` | loopback (`127.0.0.1`, `::1`, hoặc `localhost` chỉ khi mọi DNS result là loopback) | HTTP và TCP compatibility | Server simulator được phép; Agent `--simulate` được phép | Demo/test local, không phải LAN |
| `lan` | địa chỉ bind literal được cấu hình | Dashboard HTTPS và TCP mTLS | Embedded Server simulator tắt; Agent `--simulate` bị từ chối | Đường triển khai có cert/trust/key bắt buộc |

Không để `lan` rơi về `dev` khi thiếu file. Không dùng `RemoteCertificateValidationCallback`
luôn trả `true`, không gửi private key vào repo/log, và không chuyển LAN về
plaintext để “rollback nhanh”. UDP source address/`ServerName` chỉ là discovery
hint; identity cuối phải là TLS typed identity và application handshake.

## 2. Chạy local an toàn

Mặc định source dùng `PHONGMAY_SECURITY_PROFILE=dev` và bind
`127.0.0.1`. Một cấu hình minh họa ( **EXAMPLE_NOT_RUN** ):

```sh
export PHONGMAY_SECURITY_PROFILE=dev
export PHONGMAY_BIND_HOST=127.0.0.1
export PHONGMAY_ALLOW_REAL_SHUTDOWN=false
export PHONGMAY_ALLOW_OS_CAPTURE=false
dotnet run --project src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj --no-restore --no-launch-profile
```

Trong profile này, endpoint dashboard là `http://127.0.0.1:<PHONGMAY_HTTP_PORT>`
và TCP là plaintext loopback để giữ compatibility. Server có thể bật simulator
nội bộ theo `PHONGMAY_DEFAULT_SIMULATED_COUNT`; đó là mô phỏng source-level,
không phải 30 máy thật. Không bật các cờ OS trong buổi demo.

Nếu chạy Agent riêng, dùng target loopback explicit ( **EXAMPLE_NOT_RUN** ) và
không truyền địa chỉ LAN khi profile là `dev`:

```sh
export PHONGMAY_SECURITY_PROFILE=dev
export PHONGMAY_BIND_HOST=127.0.0.1
dotnet run --project src/QuanLyPhongMay.Agent/QuanLyPhongMay.Agent.csproj --no-restore -- --simulate 3 --server 127.0.0.1
```

Các lệnh trên chỉ là ví dụ. Chưa có lệnh nào trong mục này được chạy trong lượt
soạn tài liệu; không dùng chúng làm evidence mới.

## 3. Provisioning cho profile `lan`

### 3.1. Chuẩn bị trust và identity

Provision ngoài repo, tốt nhất bằng một private CA riêng cho lab/phòng:

1. Giữ CA private key ở máy cấp phát/offline; chỉ phân phối CA certificate
   public cho Server và từng Agent.
2. Cấp một server certificate có SAN đúng identity đã chọn và EKU Server
   Authentication.
3. Cấp một agent certificate riêng cho mỗi Agent, có SAN URI đúng
   `urn:phongmay:agent:<ClientId>` và EKU Client Authentication.
4. Đặt certificate và private key ở đường dẫn chỉ service account đọc được.
   Không import vào OS trust store trong workflow này; loader dùng file và
   custom CA trust anchor.
5. Kiểm tra trước khi khởi động rằng identity được khai báo có cùng **type**
   với SAN: DNS không được thay cho IP/URI; URI so sánh conservative ordinal;
   DNS không phân biệt hoa thường; IP so sánh bytes.

Không tạo private key/certificate thật bằng các lệnh trong tài liệu này. Các test
của P3 dùng certificate ephemeral trong process; chúng không cho biết quyền file,
firewall, Windows certificate store hay quy trình cấp phát thật.

### 3.2. Mapping ClientId

Server tạo expected client identity sau TLS theo quy tắc:

```text
ClientId = may-01  ->  URI SAN = urn:phongmay:agent:may-01
```

Application handshake phải gửi đúng `ClientId`; certificate SAN URI phải khớp
mapping đó trước khi session được đưa vào registry. Với host Agent, source hiện
chọn `host-master-pc` khi che identity (mặc định) hoặc `host-<hostname>` khi
`PHONGMAY_MASK_HOST_IDENTITY=false`. Với nhánh `--name`, source tạo ID dạng
`lan-<hostname lowercase>`; đây là một agent synthetic có identity riêng, không
phải embedded simulator dùng chung cert. Cấp phát certificate theo ID thực tế,
không đoán từ IP/UDP announce.

### 3.3. Biến môi trường

Giá trị dưới đây là tên thật trong `QuanLyPhongMayRuntimeConfig`; dấu `<...>` là
placeholder, không phải secret có thể commit.

| Biến | `dev` | `lan` | Ghi chú |
|---|---|---|---|
| `PHONGMAY_SECURITY_PROFILE` | `dev` | `lan` | Giá trị khác hai lựa chọn bị từ chối |
| `PHONGMAY_BIND_HOST` | loopback | IP literal của host (hoặc wildcard theo policy vận hành) | `dev` không được bind LAN |
| `PHONGMAY_CLUSTER_KEY` | tùy chọn compatibility; nên đặt key local | bắt buộc khác rỗng | HMAC discovery/handshake; không ghi vào log |
| `PHONGMAY_CA_CERTIFICATE_PATH` | không dùng | `<public-ca.pem>` | CA public, không phải CA private key |
| `PHONGMAY_SERVER_CERTIFICATE_PATH` | không dùng | `<server-cert.pem>` | Server certificate |
| `PHONGMAY_SERVER_PRIVATE_KEY_PATH` | không dùng | `<server-key.pem>` | private key ngoài repo |
| `PHONGMAY_SERVER_IDENTITY_TYPE` | không dùng | `dns`, `ip`, hoặc `uri` | Phải khớp SAN server |
| `PHONGMAY_SERVER_IDENTITY` | không dùng | `<server.lab>` | Identity được kiểm trong certificate |
| `PHONGMAY_AGENT_CERTIFICATE_PATH` | không dùng | `<agent-cert.pem>` | Certificate riêng từng Agent |
| `PHONGMAY_AGENT_PRIVATE_KEY_PATH` | không dùng | `<agent-key.pem>` | private key ngoài repo |
| `PHONGMAY_AGENT_IDENTITY_TYPE` | không dùng | thường `uri` | URI SAN gắn với ClientId |
| `PHONGMAY_AGENT_IDENTITY` | không dùng | `<urn:phongmay:agent:...>` | Bỏ trống chỉ cho phép source derive URI từ ClientId |
| `PHONGMAY_EXPECTED_SERVER_IDENTITY_TYPE` | không dùng | phải trùng server type | Expected peer identity của Agent |
| `PHONGMAY_EXPECTED_SERVER_IDENTITY` | không dùng | `<server.lab>` | Không lấy từ UDP hint |
| `PHONGMAY_TLS_HANDSHAKE_TIMEOUT_MS` | default 5000 | 100–60000 ms | Giá trị quá nhỏ bị từ chối |
| `PHONGMAY_HTTP_PORT` | HTTP | HTTPS | Cùng tên biến nhưng scheme đổi theo profile |
| `PHONGMAY_TCP_PORT` | TCP plaintext | TCP mTLS | `PHONGMAY_UDP_PORT` vẫn là discovery hint |

Server và Agent phải dùng cùng CA trust, cluster key và server identity; mỗi Agent
không được dùng chung private key/certificate với Agent khác. `lan` phải được
khởi động từ cấu hình đã provision đầy đủ cho cả phía Server và Agent.

## 4. Trình tự startup và failure expected

Startup loader chạy trước khi host/listener được tạo:

1. Parse profile, bind literal và timeout; reject profile lạ, bind dev không
   loopback, hoặc `lan` thiếu cluster key/path/identity.
2. Load CA, server/client certificate và private key từ file; validate validity,
   không-CA leaf, private key cho local identity, EKU và typed SAN.
3. Server giữ server certificate + CA trong startup options rồi cấu hình Kestrel
   HTTPS và TCP TLS. Embedded simulator bị tắt trong `lan` để không chia sẻ agent
   identity.
4. Agent load client material và expected server identity trước khi tạo TCP
   connection. UDP không được nâng thành identity.
5. TLS/mTLS hoàn tất trước application handshake; ClientId/SAN mapping và HMAC
   phải hợp lệ trước registry/command side effect.

Các lỗi sau phải làm startup hoặc connection fail rõ ràng, không mở đường plaintext
thay thế: profile lạ; `lan` thiếu key/CA/cert/key/identity; PEM hỏng; certificate
hết hạn/chưa đến hạn; unknown CA; sai identity type/SAN; sai EKU; thiếu client
certificate; ClientId không khớp URI SAN. Negative test loopback có thể quan sát
server đóng session trước registry; điều đó chưa chứng minh firewall/LAN behavior.

## 5. HTTPS, simulator và ownership

- Server `lan` dùng Kestrel HTTPS bằng server certificate; code path `dev` mới
  dùng `UseUrls(http://...)`. Dashboard HTTPS không đồng nghĩa API credential,
  cookie/session hay password đã được harden đầy đủ; password hashing/rate limit
  vẫn là P3 tiếp theo.
- Embedded `LabSimulatorService` nhận `EnableSimulator=false` trong `lan`.
  Agent CLI `--simulate` cũng bị từ chối trong `lan`. Chỉ một Agent synthetic có
  certificate riêng mới được xem là cấu hình chủ đích; không nhân bản identity
  simulator để gọi đó là LAN evidence.
- Certificate objects được loader giữ trong startup options suốt process
  lifetime; không có rotation nóng hiện tại. Không ghi certificate content,
  private key, cluster key hay PIN vào log. Việc dispose/ownership khi shutdown
  và rotation có overlap là hardening cần reviewer xác nhận.

## 6. Migration, rollback và rotation hiện tại

Migration an toàn là chuẩn bị CA/cert/path/identity trước, chạy validation, rồi
restart host. Agent cũ chỉ chạy trong dev/loopback; không đưa Agent plaintext cũ
vào profile `lan`.

Rollback chỉ có nghĩa là quay về dev trên một môi trường **đã cô lập loopback**
để chẩn đoán. Không rollback một LAN đang chạy bằng cách xóa cert, đặt profile
`dev` trên bind LAN, hoặc tắt callback validation. Những hành động đó chỉ che lỗi
và làm mất fail-closed.

Giới hạn rotation hiện tại:

- Chưa có rotation tự động, revocation list/OCSP policy, manifest overlap hoặc
  zero-downtime coordinator.
- Thay cert/CA cần provision file mới và restart theo kế hoạch; trust cũ/mới
  phải được thống nhất trước khi restart peer.
- Không thể tuyên bố “rotate 30 máy không gián đoạn”. Cần một thiết kế M3 riêng
  cho overlap, thu hồi private key bị lộ, rollback certificate và evidence từng
  batch.

## 7. Evidence và giới hạn của tài liệu

Các con số sau là **evidence được ghi ở lượt trước**, không chạy lại trong lượt
soạn guide này:

| Hạng mục | Evidence lịch sử | Giới hạn |
|---|---|---|
| Startup loader + HTTPS loopback | `SecurityStartupLoaderTests` 7/7 | ephemeral cert, local loopback |
| TLS TCP loopback + compatibility | 9/9 | không OS trust store, không LAN |
| Raw peer wrong-EKU/expired | negative tests assert session đóng và registry null | không chứng minh firewall/30 Agent |
| Build | kết quả build đã ghi ở handoff trước | không phải một build mới trong lượt này |

Một artifact `Results` cũ từng stale trong handoff đã được sửa/ghi nhận ở lượt
trước; guide này không tự tạo lại kết quả và không tuyên bố full-suite pass mới.
Reviewer vẫn phải chạy full suite cuối trên HEAD được review. Chưa có OS thật,
LAN thật, throughput/30-agent benchmark, certificate rotation hay Windows hooks.

## 8. Checklist bàn giao cho reviewer/người trình bày

- [ ] Xác nhận HEAD hiện tại và full-suite output mới; không dùng số liệu stale.
- [ ] Provision CA/cert/key ngoài repo và kiểm quyền file; không gửi private key
      qua chat hoặc commit.
- [ ] Kiểm server identity type/value và từng Agent URI SAN đúng ClientId.
- [ ] Chạy trước trên loopback với profile explicit; lưu log startup/failure.
- [ ] Nếu mở LAN, ghi riêng host/port/firewall/cert manifest và evidence UDP hint
      + TLS identity; không gọi guide này là LAN acceptance.
- [ ] Giữ simulator disabled trên LAN và giữ các cờ shutdown/capture an toàn.
- [ ] Lập kế hoạch M3 cho discovery capability, HTTPS credential hardening,
      rotation/revocation và rollback certificate; không đánh dấu roadmap hoàn tất.
