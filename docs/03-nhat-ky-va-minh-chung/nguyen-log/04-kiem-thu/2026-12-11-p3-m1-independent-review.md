# Independent review P3 M1 security foundation — 2026-12-11

## Baseline và phạm vi

- Review các file `SecurityProfile.cs`, `CertificateLoader.cs`, `SecurityProfileAndCertificateLoaderTests.cs` và report foundation `2026-12-11-p3-m1-security-foundation.md`.
- HEAD khi review: `8730068`. Workspace vẫn dirty với rename/delete lớn `Nega` → `QuanLyPhongMay` và các thay đổi của agent khác. Ba file M1 và report foundation đang là untracked input của luồng này; không stage, commit, reset hoặc sửa file unrelated.
- Không chạy TLS runtime, listener LAN, Windows/OS, DNS/LAN acceptance hay benchmark.

## Kết luận

M1 là helper nền tảng, không phải enforcement runtime. Sau hai sửa nhỏ, validation local của profile/certificate an toàn hơn; targeted security suite pass. Chưa có caller nào nối validator/loader vào `Program`, Kestrel, `TcpControlServer`, `ClientSession` hoặc `TcpClientAgent`, nên **không được claim LAN fail-closed, TLS trust, mTLS identity hay plaintext refusal đã hoạt động**.

## Findings và thay đổi

### P1 — Profile `dev` chấp nhận `localhost` mà không kiểm tra DNS (đã sửa)

Trước review, `IsLoopback` coi chuỗi `localhost` luôn là loopback. Hosts/DNS override có thể làm tên này resolve tới địa chỉ LAN trong khi validator vẫn cho phép profile dev. Guard hiện chỉ chấp nhận `localhost` khi `Dns.GetHostAddresses` trả ít nhất một địa chỉ và **mọi** địa chỉ là loopback; lỗi resolve trả invalid. Literal IPv4/IPv6 vẫn dùng `IPAddress.IsLoopback`, bao gồm `::1`.

File sửa: `src/QuanLyPhongMay.Common/Security/SecurityProfile.cs:91-118`.

### P1 — Identity certificate có thể đồng thời là CA (đã sửa)

`CertificateLoader.Validate` kiểm private key, validity, EKU và SAN nhưng trước review không loại `BasicConstraints.CertificateAuthority=true`. Một CA có private key, SAN và Server/Client EKU phù hợp có thể được coi là identity leaf. Validator hiện trả lỗi `identity certificate must not be a CA`; test regression tạo CA-flagged leaf và yêu cầu reject.

File sửa: `src/QuanLyPhongMay.Common/Security/CertificateLoader.cs:60-69`; test: `tests/QuanLyPhongMay.Tests/SecurityProfileAndCertificateLoaderTests.cs:65-86,125-156`.

### P2 — API foundation chưa tự tạo fail-closed runtime

`SecurityProfileValidator.Validate` chỉ trả `Errors`; `CertificateLoader.Validate` và `IsTrustedBy` là các helper độc lập. `rg` không tìm thấy caller production. `Program.cs` vẫn `UseUrls("http://...")`, TCP vẫn chưa `SslStream`, UDP/HMAC vẫn dùng `ClusterKey` tùy chọn. Đây là integration blocker của bước M2/M3, không phải lỗi được che bằng test M1.

Next action: tích hợp một startup gate cho profile `lan` (non-empty key, file/certificate validation, expected identity và trust chain) trước khi mở listener; sau đó thêm loopback TLS/mTLS integration. Không gọi M1 hiện tại là LAN enforcement.

### P2 — SAN identity đang là string-set, chưa phân biệt DNS/URI/IP

Parser đọc DNS SAN, URI SAN và IP SAN vào cùng `HashSet<string>`. Vì vậy một expected identity dạng IP có thể khớp chuỗi DNS SAN trùng văn bản; IPv6 tương đương khác cách viết cũng bị xử lý như string. Đây là hạn chế policy identity cần giải quyết khi nối TLS, chưa sửa trong lượt này để không mở rộng API M1 ngoài yêu cầu. Next action: giữ loại SAN và match IP bằng `IPAddress.Equals`, DNS bằng hostname rules, URI bằng URI exact match.

### P3 — Trust/revocation và thời gian

`IsTrustedBy` dùng `CustomRootTrust` và kiểm CA flag của anchor; `RevocationMode.NoCheck` được ghi rõ là helper nền tảng, chưa phải policy LAN. `Validate` cho phép truyền `now` để test validity deterministic nhưng chain build dùng clock runtime. Đây là giới hạn đã nêu trong foundation report, không phải bằng chứng đã có rotation/revocation/clock-skew policy.

### PASS — Resource ownership

`IsTrustedBy` dispose `X509Chain` bằng `using`. Loader trả `X509Certificate2` cho caller sở hữu; test dùng `using` cho identity/trust/fixtures và temporary directory cleanup. Không thấy native handle leak trong phạm vi helper. Caller runtime tương lai phải giữ ownership/dispose các certificate đã load khi shutdown/reload.

## Evidence

Targeted command (lần đầu bị sandbox chặn socket nội bộ của vstest; chạy lại ngoài sandbox thành công):

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false --filter FullyQualifiedName~SecurityProfileAndCertificateLoaderTests --logger "console;verbosity=minimal"
Passed: 5/5, Failed: 0, Skipped: 0, khoảng 1 s
```

Các case pass gồm profile lạ/non-loopback dev, IPv6 `::1`, resolved `localhost`, LAN thiếu trường bắt buộc, PEM identity, chain CA explicit, private key/validity/EKU/SAN/role, CA anchor không hợp lệ và identity CA bị reject.

Full suite do reviewer này sở hữu chạy sau khi targeted regression AckFailed của `finalize_p2d2` hoàn tất, trên cùng dirty baseline; không chạy song song:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
Passed: 229/229, Failed: 0, Skipped: 0, khoảng 34 s
```

Build/runtime của các project `QuanLyPhongMay.*` đều pass. Đây là kết quả trên dirty rename tree, không phải clean checkout của một commit riêng.

## Limitations trước báo cáo

- Chưa chạy TLS handshake, Kestrel HTTPS, `SslStream`, mTLS, SAN hostname verification của OS, certificate rotation/revocation, LAN/UDP hoặc OS thật.
- Chưa sửa SAN typed matching hoặc nối startup gate; các claim LAN fail-closed/TLS trust phải để **chưa đạt/chưa chứng minh**.
- Không sửa retry, tracker/snapshot, rename/delete của agent khác; không stage/commit trong lượt này.
