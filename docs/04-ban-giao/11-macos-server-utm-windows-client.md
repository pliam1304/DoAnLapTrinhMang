# Chạy Mac Server và Windows 11 UTM Client trên cùng LAN

Ngày cập nhật: 12/12/2026. Đây là hướng dẫn thao tác, chưa phải biên bản kiểm thử trên VM. Không cần Tailscale. Hai máy dùng IP khác nhau trong cùng subnet; tuyệt đối không đặt trùng IP.

## 1. Mục tiêu và giới hạn

```text
Mac hiện tại                         Windows 11 trong UTM
Server .NET + Dashboard HTTPS        Agent .NET
IP LAN của Mac  <------------>  IP LAN của Windows
TCP 8888: mTLS, JPEG, heartbeat, lệnh và ACK
TCP 5050: Dashboard HTTPS (mở trên Mac)
```

Chạy **một Server trên Mac, một Agent trong Windows**. Không chạy launcher simulator trên Mac. Dùng mạng UTM Bridged để Windows tham gia LAN của Mac.

Ca chính chạy Agent không có `--server`: Server phát UDP DISCOVER, Agent nhận và gửi ANNOUNCE, sau đó thiết lập TCP mTLS. Cần quan sát cả UDP lẫn TCP để nghiệm thu discovery tự động.

Ở source hiện tại, Agent Windows thật vẫn có các giới hạn:

- JPEG có thể truyền được nhưng ảnh được dựng bởi chương trình; chưa có chụp desktop Windows thật.
- Adapter khóa input và hiển thị cảnh báo native chưa hoàn chỉnh; kết quả unsupported/failed phải được ghi nhận đúng, không tính là chức năng đã đạt.
- Giữ tắt máy thật ở chế độ an toàn trong runbook này. ACK hoặc đồng hồ đếm ngược không chứng minh Windows đã shutdown.

Một VM chạy chung tài nguyên với Server chỉ đủ kiểm tra chức năng và giao thức cơ bản, không chứng minh tải 30 máy.

## 2. Chuẩn bị UTM, SDK và source

1. Tắt VM trước khi sửa cấu hình UTM. Vào Edit → Network → chọn **Bridged**, chọn interface Mac đang nối LAN. Ưu tiên Ethernet nếu có; bridge Wi-Fi có thể cần cấu hình thêm. Không bật Isolate Guest from Host. Tên lựa chọn tùy backend: [UTM QEMU network](https://docs.getutm.app/settings-qemu/devices/network/network/), [UTM Apple network](https://docs.getutm.app/settings-apple/devices/network/). Shared Network cũng cho host/guest giao tiếp trong một số backend, không được kết luận mọi Shared Network đều chặn broadcast; runbook này chọn Bridged và xác minh bằng gói tin thực tế.
2. Khởi động Windows, kiểm tra trình duyệt truy cập Internet. Nếu chưa có mạng, xử lý driver/card mạng guest trước khi chạy ứng dụng.
3. Cài .NET 8 SDK phù hợp kiến trúc guest, không chỉ Runtime. Windows ARM64 trên Apple Silicon dùng SDK ARM64; kiểm tra bằng `dotnet --info`. Project hiện target `net8.0`.
4. Copy/clone cùng phiên bản dự án vào Windows, ví dụ `C:\Projects\DoAnLapTrinhMang`. Không copy `bin/obj` của Mac sang dùng như bản build Windows. Nếu Mac có sửa đổi chưa commit, chỉ checkout cùng commit chưa đủ: cần đồng bộ cả source đang test hoặc chốt một bản source chung trước.
5. Ghi `git rev-parse HEAD`, `git status --short` và `dotnet --info` trên hai máy. Các lệnh build bên dưới dùng `.csproj`, không phụ thuộc SDK hỗ trợ định dạng solution `.slnx`.

Mac, Terminal tại repo:

```bash
cd /Users/caotiendattx/Developer/DoAnLapTrinhMang
dotnet build src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj
```

Windows, PowerShell:

```powershell
Set-Location C:\Projects\DoAnLapTrinhMang
dotnet build .\src\QuanLyPhongMay.Agent\QuanLyPhongMay.Agent.csproj
$ClientId = 'host-' + [Environment]::MachineName.ToLowerInvariant()
$ClientId
```

Ghi lại ClientId chính xác để cấp chứng thư. Ví dụ `host-win11-utm`; không dùng ví dụ nếu hostname thực khác. Không đổi tên Windows sau khi cấp cert, trừ khi cấp lại cert tương ứng.

## 3. Xác nhận cùng subnet và mở UDP

Cho Windows nhận IP bằng DHCP của LAN. Ví dụ Mac `192.168.1.20/24`, Windows `192.168.1.45/24`, subnet mask `255.255.255.0`. Đây chỉ là ví dụ; không tự gán các IP này nếu mạng thật khác. Nếu cần IP ổn định, dùng DHCP reservation trên router hoặc IP tĩnh đã kiểm tra không trùng và đúng subnet/gateway. Không chỉ sửa IP để che việc bridge chưa hoạt động.

Trên Mac lấy interface và địa chỉ:

```text
networksetup -listallhardwareports
ifconfig
```

Trên Windows chạy `ipconfig /all`; đối chiếu IPv4 và subnet mask với interface Mac đã chọn. IP `169.254.x.x` thường cho thấy chưa nhận được DHCP. Nếu bridge Wi-Fi không hoạt động, kiểm tra hạn chế AP/client isolation hoặc thử Ethernet; không giả định có cùng prefix IP là broadcast chắc chắn đi được.

Điền bảng trước khi tiếp tục:

| Giá trị | Giá trị thật của phiên test |
|---|---|
| IP LAN Mac Server | … |
| IP LAN Windows | … |
| ClientId Windows | … |
| Commit và thay đổi chưa commit | … |

Trong toàn bộ ví dụ bên dưới, **thay `192.168.1.20` bằng IP LAN Mac thật**.

Windows:

```powershell
ping 192.168.1.20
```

Ping bị firewall chặn không tự chứng minh mạng hỏng. Kiểm tra TCP ở bước 7 và UDP bằng log/capture riêng.

PowerShell Administrator trên Windows, thay IP Mac thật:

```powershell
New-NetFirewallRule -DisplayName 'PhongMay-UTM-UDP-Discovery' -Direction Inbound -Action Allow -Protocol UDP -LocalPort 9999 -RemoteAddress 192.168.1.20 -Profile Any
```

Nếu máy có policy chặn outbound, cho phép Agent gửi UDP 9999 và nối TCP 8888 tới Mac. Trên Mac cho phép ứng dụng Server nhận UDP 9999 và TCP 8888/5050 qua firewall hiện có; không tắt toàn bộ firewall. Đặt `PHONGMAY_UDP_PORT=9999` ở cả hai process nếu `.env` đang dùng cổng khác.

Để kiểm chứng, trên Mac chọn đúng interface từ `ifconfig` (ví dụ `en0`) và chạy `sudo tcpdump -ni en0 udp port 9999`. Trên Windows dùng Wireshark ở card mạng bridged, filter `udp.port == 9999`. Cần thấy DISCOVER đến Windows và ANNOUNCE trả về Mac. Capture có thể chứa thông tin nhận dạng máy, chỉ lưu phần cần cho báo cáo.

## 4. Chuẩn bị chứng thư lab trên Mac

Nếu nhóm đã có cert đúng CA/SAN/EKU, dùng bộ đó và bỏ qua bước sinh mới. Nếu chưa có, các lệnh dưới tạo CA lab riêng và cert cho đúng một Windows client. Cần OpenSSL hỗ trợ các lệnh `req`, `x509`, `-extfile`; kiểm tra `openssl version` trước. Không chạy lại để ghi đè bộ cert đang dùng.

Trong Terminal Mac, thay hai giá trị đầu bằng dữ liệu thật:

```bash
SERVER_IP='192.168.1.20'
CLIENT_ID='host-win11-utm'
CERT_DIR="$(mktemp -d "$HOME/phongmay-utm-certs.XXXXXX")"
chmod 700 "$CERT_DIR"
cd "$CERT_DIR"
umask 077

cat > ca.cnf <<'EOF'
[req]
prompt = no
distinguished_name = dn
x509_extensions = ca_ext
[dn]
CN = PhongMay UTM Lab CA
[ca_ext]
basicConstraints = critical,CA:TRUE
keyUsage = critical,keyCertSign,cRLSign
subjectKeyIdentifier = hash
EOF
openssl req -x509 -newkey rsa:3072 -nodes -days 30 -sha256 \
  -keyout ca.key -out ca.pem -config ca.cnf

openssl req -new -newkey rsa:2048 -nodes -sha256 \
  -keyout server.key -out server.csr -subj '/CN=PhongMay Mac Server'
cat > server.ext <<EOF
basicConstraints = critical,CA:FALSE
keyUsage = critical,digitalSignature,keyEncipherment
extendedKeyUsage = serverAuth
subjectAltName = IP:$SERVER_IP
EOF
openssl x509 -req -in server.csr -CA ca.pem -CAkey ca.key \
  -CAcreateserial -out server.pem -days 14 -sha256 -extfile server.ext

openssl req -new -newkey rsa:2048 -nodes -sha256 \
  -keyout agent.key -out agent.csr -subj '/CN=PhongMay Windows Agent'
cat > agent.ext <<EOF
basicConstraints = critical,CA:FALSE
keyUsage = critical,digitalSignature,keyEncipherment
extendedKeyUsage = clientAuth
subjectAltName = URI:urn:phongmay:agent:$CLIENT_ID
EOF
openssl x509 -req -in agent.csr -CA ca.pem -CAkey ca.key \
  -CAserial ca.srl -out agent.pem -days 14 -sha256 -extfile agent.ext
openssl verify -CAfile ca.pem -purpose sslserver server.pem
openssl verify -CAfile ca.pem -purpose sslclient agent.pem
openssl x509 -in server.pem -noout -text
openssl x509 -in agent.pem -noout -text
printf 'Certificate directory: %s\n' "$CERT_DIR"
```

Kiểm tra hai dòng `OK`, Server SAN chứa đúng IP và Agent SAN chứa đúng `urn:phongmay:agent:<ClientId>`. Lưu đường dẫn thư mục để dùng lại khi mở Terminal mới. Đây là cert lab có thời hạn ngắn, cần cấp lại khi hết hạn hoặc đổi IP/ClientId.

Chỉ chuyển **`ca.pem`, `agent.pem`, `agent.key`** vào `C:\PhongMayCerts` trong Windows qua kênh chia sẻ file riêng của bạn. Không chuyển `ca.key` hoặc `server.key`; không commit cert/private key vào repo. Chỉ cho tài khoản chạy Agent quyền đọc private key, xóa bản key trung gian khỏi thư mục chia sẻ sau khi copy.

## 5. Chạy Server trên Mac — Terminal chính

Quay lại repo. Nếu mở Terminal mới, gán lại `CERT_DIR` bằng đường dẫn thật ở bước 4. Chọn cluster key riêng và dùng cùng giá trị trên Windows; PIN chỉ dùng đăng nhập Dashboard.

```bash
cd /Users/caotiendattx/Developer/DoAnLapTrinhMang
export PHONGMAY_SECURITY_PROFILE=lan
export PHONGMAY_BIND_HOST='192.168.1.20'
export PHONGMAY_CLUSTER_KEY='<THAY-BANG-KEY-RIENG-CHUNG-HAI-MAY>'
export PHONGMAY_ADMIN_PIN='<THAY-BANG-PIN-RIENG>'
export PHONGMAY_REQUIRE_PIN_ON_LOCALHOST=true
export PHONGMAY_CA_CERTIFICATE_PATH="$CERT_DIR/ca.pem"
export PHONGMAY_SERVER_CERTIFICATE_PATH="$CERT_DIR/server.pem"
export PHONGMAY_SERVER_PRIVATE_KEY_PATH="$CERT_DIR/server.key"
export PHONGMAY_SERVER_IDENTITY_TYPE=ip
export PHONGMAY_SERVER_IDENTITY="$PHONGMAY_BIND_HOST"
export PHONGMAY_TCP_PORT=8888
export PHONGMAY_HTTP_PORT=5050
export PHONGMAY_ALLOW_REAL_SHUTDOWN=false
export PHONGMAY_ALLOW_OS_CAPTURE=false
export PHONGMAY_DEMO_LOG_DIR="$(mktemp -d /tmp/phongmay-utm-logs.XXXXXX)"
printf 'Log directory: %s\n' "$PHONGMAY_DEMO_LOG_DIR"
dotnet run --project src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj --no-launch-profile
```

Không chạy nguyên khối với secrets placeholder chưa thay. Biến môi trường chỉ có hiệu lực trong Terminal hiện tại và process con. `.env` có thể cung cấp giá trị còn thiếu; kiểm tra cấu hình cũ nếu kết quả khác dự kiến, không đưa nội dung secrets vào ảnh báo cáo.

Nếu macOS Firewall hỏi quyền kết nối đến, cho phép đúng process Server/.NET đang dùng. Không tắt toàn bộ firewall. Kiểm tra ở Terminal khác:

```bash
lsof -nP -iTCP:8888 -sTCP:LISTEN
lsof -nP -iTCP:5050 -sTCP:LISTEN
```

Phải có process Server nghe trên IP đã chọn. Trong cấu hình này URL là `https://<IP-LAN-Mac>:5050`, không dùng `http://localhost:5050`.

## 6. Mở bảy Terminal xem log trên Mac

Giữ Terminal Server chạy. Mở Terminal mới, thay đường dẫn log bằng đường dẫn Server vừa in:

```bash
cd /Users/caotiendattx/Developer/DoAnLapTrinhMang
LOG_DIR='/tmp/phongmay-utm-logs.THAY-GIA-TRI-THAT'
for group in startup discovery connection heartbeat commands stream auth; do
  touch "$LOG_DIR/$group.log"
  osascript - "$PWD/scripts/demo-logs-macos.sh" "$LOG_DIR" "$group" <<'APPLESCRIPT'
on run argv
    tell application "Terminal"
        do script "bash " & quoted form of (item 1 of argv) & " view " & quoted form of (item 2 of argv) & " " & quoted form of (item 3 of argv)
    end tell
end run
APPLESCRIPT
done
```

Cho phép Terminal điều khiển Terminal nếu macOS hỏi Automation. Nếu không mở tự động, mở từng cửa sổ bằng tay và chạy:

```bash
bash scripts/demo-logs-macos.sh view '/tmp/phongmay-utm-logs.THAY-GIA-TRI-THAT' heartbeat
```

Đổi `heartbeat` sang từng nhóm sau:

| Terminal | Theo dõi |
|---|---|
| Server chính | Lỗi startup, cấu hình không hợp lệ, dừng process |
| startup | Vòng đời Server |
| discovery | Sự kiện discovery cục bộ; theo dõi DISCOVER và ANNOUNCE qua LAN |
| connection | Kết nối TCP/TLS, mở/đóng session |
| heartbeat | PING/PONG, RTT và dấu hiệu mất kết nối |
| commands | Gửi lệnh, retry, ACK và kết quả |
| stream | Hoạt động truyền ảnh/cấu hình luồng khi có sự kiện |
| auth | Sự kiện xác thực được ghi nhận |

Một số log cố ý rút gọn để tránh lộ dữ liệu; kết hợp Dashboard và console Agent khi điều tra. File trống khi chưa có sự kiện không tự động là lỗi.

**Không dùng `bash scripts/demo-logs-macos.sh --open-terminals` cho ca này:** launcher đó ép `dev`, loopback và simulator. Chỉ dùng nhánh `view` như trên; không khởi động Server lần hai.

## 7. Chạy Agent trong Windows

PowerShell tại repo, thay IP và key chung. ClientId tự tính đúng với nhánh host Agent trong code:

```powershell
Set-Location C:\Projects\DoAnLapTrinhMang
$ServerIp = '192.168.1.20'
$ClientId = 'host-' + [Environment]::MachineName.ToLowerInvariant()
$env:PHONGMAY_SECURITY_PROFILE = 'lan'
$env:PHONGMAY_BIND_HOST = '127.0.0.1'
$env:PHONGMAY_CLUSTER_KEY = '<CUNG-KEY-DA-DAT-TREN-MAC>'
$env:PHONGMAY_MASK_HOST_IDENTITY = 'false'
$env:PHONGMAY_CA_CERTIFICATE_PATH = 'C:\PhongMayCerts\ca.pem'
$env:PHONGMAY_AGENT_CERTIFICATE_PATH = 'C:\PhongMayCerts\agent.pem'
$env:PHONGMAY_AGENT_PRIVATE_KEY_PATH = 'C:\PhongMayCerts\agent.key'
$env:PHONGMAY_AGENT_IDENTITY_TYPE = 'uri'
$env:PHONGMAY_AGENT_IDENTITY = "urn:phongmay:agent:$ClientId"
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY_TYPE = 'ip'
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY = $ServerIp
$env:PHONGMAY_TCP_PORT = '8888'
$env:PHONGMAY_ALLOW_REAL_SHUTDOWN = 'false'
$env:PHONGMAY_ALLOW_OS_CAPTURE = 'false'
Test-NetConnection $ServerIp -Port 8888
Test-NetConnection $ServerIp -Port 5050
dotnet run --project .\src\QuanLyPhongMay.Agent\QuanLyPhongMay.Agent.csproj --no-launch-profile
```

`TcpTestSucceeded` cần là `True` trước khi điều tra mTLS. Kết nối probe có thể tạo log TCP mở rồi đóng mà chưa handshake: đây không phải session Agent thành công.

Không thêm `--simulate` hay `--name`: `--simulate` không được phép trong LAN; nhánh `--name` hiện tạo workstation synthetic. `PHONGMAY_BIND_HOST=127.0.0.1` ở Agent không đổi đích kết nối: đích được tìm qua UDP discovery. Agent chủ động nối ra Mac nên không cần mở inbound 8888 trên Windows cho ca này.

## 8. Mở Dashboard trên Mac

1. Import **CA public `ca.pem`** của lab vào Keychain Access trên Mac, trong keychain `login`; thiết lập trust cho SSL của CA lab nếu trình duyệt yêu cầu. Không import `ca.key`.
2. Mở `https://<IP-LAN-Mac>:5050`. Địa chỉ phải trùng IP SAN; kiểm tra không còn lỗi chứng thư. Không bỏ qua cảnh báo rồi ghi nhận HTTPS đạt.
3. Đăng nhập tài khoản `admin`, mật khẩu là `PHONGMAY_ADMIN_PIN` đã đặt.
4. Xác nhận một Agent với ClientId Windows thật xuất hiện, trạng thái online và ảnh cập nhật.

Nếu muốn mở Dashboard trong Windows, cần thêm CA public vào kho Trusted Root của tài khoản Windows theo quy trình lab; Agent mTLS tự đọc CA từ đường dẫn cấu hình, không phụ thuộc việc browser đã trust CA hay chưa.

## 9. Kịch bản kiểm tra và thuyết trình khoảng 10 phút

| Bước | Thao tác | Minh chứng/kết quả cần ghi |
|---|---|---|
| 1 — 1 phút | Giới thiệu Mac Server, Windows UTM Agent, IP LAN | Hai IP khác nhau cùng subnet; Agent không có --server |
| 2 — 1 phút | Chạy Agent khi Server đang chạy | TCP/TLS và đăng ký ClientId thành công, không chỉ TCP probe |
| 3 — 2 phút | Hiển thị Dashboard và log heartbeat | Online, PING/PONG tiếp tục; ghi RTT quan sát |
| 4 — 1 phút | Mở ảnh máy trạm/zoom nếu UI hỗ trợ | JPEG cập nhật; nói rõ ảnh dựng, chưa phải desktop Windows |
| 5 — 2 phút | Gửi một thông báo, thử khóa/mở khóa | Đối chiếu command ID/ACK với kết quả unsupported/failed; không tuyên bố side effect thành công |
| 6 — 1 phút | Ctrl+C Agent trong Windows | Session đóng; ghi thời gian UI chuyển offline thực tế |
| 7 — 1 phút | Chạy lại lệnh Agent trong cùng PowerShell | Cùng ClientId kết nối lại, heartbeat phục hồi, không tăng thành hai máy giả |
| 8 — 1 phút | Tổng kết bằng bảng pass/fail | Ghi kết quả UDP, TCP và các OS adapter riêng |

Kiểm tra thêm sau demo: giữ chạy 10–15 phút, quan sát reconnect bất thường, tài nguyên Mac/VM, stream có dừng hay không. Nếu cần thử mất mạng đột ngột, ngắt card mạng **trong VM** rồi nối lại khi bạn đang điều khiển VM bằng cửa sổ UTM; đo thời gian phát hiện thực tế, không áp ngưỡng tự suy đoán. Không nhầm graceful Ctrl+C với mất mạng đột ngột.

Không đưa shutdown thật vào vòng đầu. Tham khảo [runbook Windows](06-huong-dan-chay-va-test-windows.md) để tổ chức một ca riêng có lưu dữ liệu và xác nhận tác động OS khi sẵn sàng.

Lời dẫn đề xuất: “Mac là Server, Windows UTM là một máy trạm riêng. Hai máy dùng mạng LAN qua bridge UTM, kết nối TCP được xác thực bằng mTLS. Hôm nay kiểm tra giao thức, JPEG, heartbeat và đường lệnh/ACK. UDP broadcast tự tìm máy được đối chiếu bằng DISCOVER và ANNOUNCE; tác động Windows native được đánh giá riêng.”

## 10. Chẩn đoán theo thứ tự

| Lỗi | Kiểm tra / xử lý |
|---|---|
| Windows không vào Internet | NIC/driver UTM, bridge, DHCP và gateway |
| Không thấy peer | Cùng subnet, bridge đúng interface, không có client isolation |
| Ping được nhưng TCP fail | Server còn chạy, bind IP đúng, `lsof`, cấu hình bridge và firewall Mac |
| Address already in use | Có Server cũ chiếm 8888/5050; dừng đúng process, không chạy hai launcher |
| Cannot assign requested address | IP bind không thuộc Mac hoặc card mạng chưa lên |
| TLS/cert lỗi | Đường dẫn, key tương ứng cert, CA, hạn cert, giờ hai máy, EKU và SAN |
| TLS lên nhưng Agent không online | URI SAN đúng ClientId chữ thường, cùng cluster key, xem log handshake/console Agent |
| Máy nhận tên host-master-pc | Biến mask chưa đặt đúng process; chạy lại Agent sau khi đặt false và dùng cert phù hợp |
| Browser cert lỗi | Trust CA public, URL đúng IP SAN; không dùng localhost với cert chỉ có IP LAN |
| Không tự tìm Server | Kiểm capture DISCOVER và ANNOUNCE, UDP 9999, firewall, cluster key; --server chỉ dùng chẩn đoán TCP riêng |
| Windows không bị khóa/không có popup | Giới hạn native adapter hiện tại; ghi failed/unsupported, không chỉnh firewall để chữa lỗi này |
| Chậm, RTT cao | Tải host và VM, đường mạng bridge; ghi điều kiện đo |

## 11. Lưu kết quả và kết thúc

Lưu biên bản riêng, ví dụ `docs/04-ban-giao/evidence/utm-YYYY-MM-DD.md`, chỉ khi đã chạy thật:

```text
Thời gian / người chạy:
Commit Mac / Windows và thay đổi chưa commit:
macOS / UTM / Windows / kiến trúc / .NET:
CPU, RAM cấp VM; tải nền của Mac:
IP Server / IP Agent / ClientId:
Chế độ UTM, interface, subnet mask:
TCP / mTLS / đăng ký / JPEG / heartbeat: PASS, FAIL hoặc CHƯA TEST
Lệnh + ACK: kết quả giao thức và tác động OS ghi riêng
Ngắt / nối lại: thời gian và kết quả thực tế
UDP broadcast: PASS, FAIL hoặc CHƯA TEST; đính kèm DISCOVER và ANNOUNCE
Native capture / khóa input / alert / shutdown: trạng thái từng mục
Log, ảnh minh chứng đã che secrets:
Lỗi còn lại và bước tái hiện:
```

Dừng Agent, sau đó Server bằng Ctrl+C; các cửa sổ tail dừng riêng bằng Ctrl+C. Copy log khỏi `/tmp` nếu cần giữ bằng chứng vì thư mục tạm không phải nơi lưu lâu dài. Gỡ trust CA lab khi không còn dùng, xóa private key/bản chia sẻ không cần thiết và vô hiệu hóa rule firewall riêng của phiên test khi không còn dùng.

Hướng dẫn này đã đối chiếu cách tạo ClientId, cấu hình bảo mật, launcher log và giới hạn adapter trong source. Chưa xác nhận UTM, UDP qua bridge, browser trust hoặc thao tác native bằng một phiên chạy thực tế trên Windows.
