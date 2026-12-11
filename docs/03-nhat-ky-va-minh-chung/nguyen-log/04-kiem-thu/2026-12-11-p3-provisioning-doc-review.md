# P3 provisioning/runtime documentation review — 2026-12-11

Trạng thái: **DOCS_REVIEWED — không sửa code, không chạy full suite**

## Phạm vi

Đã đọc runtime config, `SecurityStartupLoader`, `SecurityProfile`,
`TcpTlsOptionsValidator`, `CertificateLoader`, Server/Agent `Program`, simulator
wiring và các test raw-peer. Lượt này chỉ thêm hướng dẫn vận hành/provisioning;
không đụng các file runtime/test startup đang do reviewer sở hữu, không tạo
private key/certificate thật, không đụng OS trust store, LAN hay benchmark.

## Observed

- Config names và precedence hiện có trong `QuanLyPhongMayRuntimeConfig`: process
  environment thắng `.env`; config load một lần. Profile mặc định `dev`, bind
  mặc định `127.0.0.1`.
- `SecurityStartupLoader` load CA + local identity trong `lan`, tạo typed server
  identity/expected peer identity, validate trước host/listener. Server path dùng
  Kestrel HTTPS và TCP TLS; Agent path nhận expected server identity từ config,
  không lấy UDP hint làm identity.
- `TcpTlsOptionsValidator` kiểm tra timeout, identity shape, local private key,
  validity, role EKU, CA constraint và custom trust anchor. `TargetHost` không
  thay thế typed identity validation.
- `TcpTlsNegativeCertificateTests` tạo cert ephemeral wrong client EKU và
  expired client cert, sau đó assert TLS/session bị đóng và registry không có
  client. Đây là evidence loopback test side-effect boundary, không phải LAN
  evidence.
- Server expected-client callback dựng URI
  `urn:phongmay:agent:{clientId}`; application handshake vẫn là nơi gắn
  certificate identity với ClientId. Mỗi Agent cần identity riêng; simulator
  embedded/`--simulate` bị tắt hoặc từ chối trong `lan`.

## Findings gửi reviewer

1. **Không có blocker mới trong validator theo source đọc được.** Local-vs-peer
   distinction là đúng hướng: local cần private key, peer certificate không cần.
   Wrong-EKU/expired raw-peer cases có assertion registry null. Cần reviewer
   xác nhận lại trên full suite sau khi các thay đổi startup được gộp; lượt này
   không tự tuyên bố pass mới.
2. **Mapping ClientId chưa phải startup-time proof cho mọi Agent.** Loader chỉ
   có callback `clientId -> URI`; certificate/SAN mapping được kiểm trong TLS/app
   session path. Đây là thiết kế có thể chấp nhận vì ClientId chưa tồn tại trước
   application handshake, nhưng test phải tiếp tục chứng minh mismatch không
   register/ghi side effect.
3. **Rotation/revocation chưa được hiện thực.** Certificate objects sống theo
   process options; thay cert/CA cần restart. Chưa có overlap, revoke list,
   zero-downtime hay rollback certificate. Guide đánh dấu rõ giới hạn này, không
   gọi LAN ready.
4. **Evidence của test/build là historical.** Report cũ có số liệu loopback và
   một `Results` artifact stale đã được sửa trước đó; docs mới chỉ dẫn lại với
   nhãn historical, không tạo claim full-suite/build mới.

## Không kiểm trong lượt này

Không chạy `dotnet test`/full suite, không chạy startup thật, không chạy OS trust
store, LAN/UDP broadcast thật, Windows hooks, 30-agent/throughput, certificate
provisioning hoặc rotation. Reviewer cuối chịu trách nhiệm chạy full suite và
đối chiếu diff trên HEAD hiện tại.

## Files

- Hướng dẫn vận hành: `docs/05-dinh-huong-phat-trien/10-huong-dan-cau-hinh-bao-mat-local-lan.md`
- Audit này: `docs/03-nhat-ky-va-minh-chung/nguyen-log/04-kiem-thu/2026-12-11-p3-provisioning-doc-review.md`

## Bước hữu hạn tiếp theo

Reviewer xác nhận validator/raw-peer tests trên full suite, sau đó P3 M3 cần
thiết kế riêng cho UDP capability advertisement, HTTPS credential hardening,
certificate overlap/revocation và LAN evidence theo từng host/batch. Không đánh
đấu dấu hoàn tất toàn bộ P3 bằng các test loopback hiện có.
