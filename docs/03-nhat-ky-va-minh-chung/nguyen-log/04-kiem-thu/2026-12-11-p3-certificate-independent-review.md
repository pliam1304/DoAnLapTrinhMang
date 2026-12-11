# Independent review P3 certificate identity — 2026-12-11

## Baseline và phạm vi

- Review `CertificateLoader.cs`, `CertificateIdentityRegressionTests.cs`, `SecurityProfileAndCertificateLoaderTests.cs` sau fixture EKU fix; HEAD quan sát được là `8730068` trên workspace dirty rename/delete.
- Không sửa TCP/TLS runtime/options của implementer; chỉ bổ sung regression test cert. Không stage, commit, reset, OS/LAN, certificate store hay revocation work.
- Runtime M2a đang được implementer sửa đồng thời; các compile/test lỗi của runtime trong handoff được ghi riêng, không gán cho certificate helper.

## Kết luận

Typed identity API hiện tách đúng DNS/IP/URI, peer không cần private key nhưng local identity bắt buộc private key, role/EKU và CA leaf đều fail-closed. ASN.1 trailing/malformed SAN bị reject; unknown GeneralName hợp lệ bị bỏ qua và không thể trở thành identity match. Không thấy lỗi production nhỏ nào cần sửa trong helper sau review này.

## Findings / API guidance

### PASS — Identity kind và collision

`CertificateIdentityKind` (`DnsName`, `IpAddress`, `Uri`) được giữ trong parser và `MatchesIdentity` (`src/QuanLyPhongMay.Common/Security/CertificateLoader.cs:14-21,225-260`). DNS so sánh ordinal-ignore-case; URI so sánh ordinal tuyệt đối; IP so sánh address bytes, nên IPv6 viết khác dạng vẫn match đúng, còn DNS SAN không thể giả làm IP SAN.

API guidance cho M2: không dùng overload `Validate(..., string expectedIdentity)` cho IP/URI vì overload legacy mặc định DNS (`CertificateLoader.cs:59-68`); dùng `ValidateLocalIdentity`/`ValidatePeerCertificate` với `CertificateIdentity` đúng loại.

### PASS — Local vs peer private key

`ValidateLocalIdentity` gọi `ValidateCore(... requirePrivateKey:true)`, còn `ValidatePeerCertificate` dùng `false` (`CertificateLoader.cs:70-82`). Regression kiểm public-only peer pass và local public-only bị lỗi private key. M2 server/client callback phải dùng peer API cho certificate đối phương; file identity local phải dùng local API.

### PASS — Role, EKU, time, CA leaf

Role ngoài enum trả lỗi; role hợp lệ yêu cầu ServerAuth/ClientAuth EKU; validity dùng `now` inject được; identity cert có `BasicConstraints.CertificateAuthority=true` bị reject (`CertificateLoader.cs:95-125`). Existing security tests + identity regression bao phủ wrong role, wrong EKU, expired, CA identity và private key thiếu.

### PASS — ASN.1 malformed/trailing/unknown

SAN outer sequence phải không còn bytes sau `ReadSequence`; IP SAN chỉ nhận 4/16 octets; lỗi `AsnContentException`/`ArgumentException` trả validation error (`CertificateLoader.cs:162-223`). Regression kiểm trailing outer byte và unknown `otherName` GeneralName hợp lệ: parser không coi unknown là identity, kết quả fail closed bằng identity mismatch. Unknown GeneralName không được dùng để bypass expected SAN.

### PASS — URI conservative equality

URI SAN dùng `StringComparison.Ordinal`; test exact URI pass nhưng khác case fail. Đây là policy phù hợp cho URI/agent identity, không áp dụng DNS case-folding nhầm sang URI.

### P2 limitation — custom chain scope, không phải bug đã sửa

`IsTrustedBy` dùng `CustomRootTrust`, chỉ thêm đúng trust anchor được truyền và `RevocationMode.NoCheck` (`CertificateLoader.cs:144-159`). Regression mới thêm leaf ký bởi CA khác và anchor không phải CA: đều reject. API hiện không nhận `ExtraStore`/intermediate collection và không có verification-time parameter cho chain build; M2 fixture nên dùng leaf trực tiếp dưới test CA hoặc bổ sung chain API có chủ ý. Không mở rộng PKI/revocation trong review này.

### P2 limitation — caller phải kết hợp identity + trust

`ValidatePeerCertificate` chỉ kiểm format/role/EKU/time/SAN; `IsTrustedBy` kiểm chain. Không được coi một kết quả riêng lẻ là TLS acceptance. M2 callback phải yêu cầu cả hai pass, đồng thời map ClientId sau application Handshake; không dùng callback `true` hoặc chỉ dựa SslPolicyErrors.

## Tests added / evidence

Regression bổ sung trong `tests/QuanLyPhongMay.Tests/CertificateIdentityRegressionTests.cs`:

- unknown GeneralName không match, null identity value và invalid identity enum fail closed;
- custom root không tin leaf ký bởi CA khác;
- existing DNS/IP/URI collision, IPv6 canonicalization, peer/local private-key distinction, malformed trailing SAN và invalid role giữ nguyên.

Lần targeted đầu sau khi thêm test không compile vì fixture gọi helper CA/leaf chưa có trong file; helper cục bộ đã được bổ sung. Một fixture `otherName` tự viết cũng bị Apple crypto reject khi tạo self-signed certificate, nên đã đổi sang `SubjectAlternativeNameBuilder.AddUserPrincipalName` để tạo unknown GeneralName hợp lệ. Sau khi M2a constructor/Dispose seam chốt, targeted cert/profile pass **11/11**.

Full suite sau handoff M2a chạy một lượt và lộ regression runtime, không phải certificate helper:

```text
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false
Failed: 2, Passed: 233, Skipped: 0, Total: 235, khoảng 35 s
```

Hai lỗi là `TcpClientAgentLifecycleTests.Eof_WhileBackgroundAckWaitingForWriteLock_CancelsOldSessionAndNewSessionStaysAlive` và `Stop_WhileAckWaitingForWriteLock_CancelsBeforeSendDeadline`: M2a gọi `TcpConnection.Dispose()` và dispose `WriteLock` ngay sau abort/task cleanup, trong khi test đang giữ `ActiveWriteLockForTest` để nhả lock sau khi stop/reconnect; `Release()` nhận `ObjectDisposedException`. Đây là ownership/lifetime blocker của implementer (`TcpClientAgent.cs:346-347,1028-1039`), cần họ sửa hoặc thay seam/test trước khi claim M2 full xanh. Không sửa runtime trong review cert.

## Limitations

- Chưa claim TLS handshake, mTLS, SAN callback, Kestrel/`SslStream`, LAN, OS trust store, rotation hay revocation; full suite hiện còn 2 M2a lifecycle failures nêu trên.
- Chưa độc lập review hoàn chỉnh runtime M2a; report này chỉ cung cấp API contract/guidance để implementer dùng đúng helper.
- Workspace có rename/untracked/staged deletion ngoài task; không stage/commit/reset.
