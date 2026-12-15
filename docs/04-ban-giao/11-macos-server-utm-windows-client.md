# Cài đặt Mac Server và Windows Client

Tài liệu này hướng dẫn lần chạy đầu tiên với Mac chạy Server và Windows 11 chạy Agent trong UTM. Hai máy cần liên lạc được trong cùng mạng LAN hoặc cùng mạng bridged của UTM.

## 1. Chuẩn bị certificate trên Mac

Nếu chưa có certificate, tạo một thư mục chứng thư bằng bộ lệnh OpenSSL trong [hướng dẫn cấp certificate](18-ket-noi-mac-windows-that-qua-tailscale.md). Thư mục thường có tên dạng `~/phongmay-utm-certs.XXXXXX`.

Thư mục phải có tối thiểu:

```text
ca.pem       CA công khai
ca.key       private key của CA, chỉ giữ trên Mac
server.pem   certificate của Mac Server
server.key   private key của Server, chỉ giữ trên Mac
cluster.txt  khóa dùng chung của phòng
```

Bộ lệnh tạo certificate đầy đủ cũng tạo `agent.pem` và `agent.key` cho một Client. Mỗi Client mới cần một cặp Agent riêng.

## 2. Chuẩn bị biến môi trường trên Mac

Mở một Terminal mới và chạy:

```bash
export REPO_DIR=/Users/caotiendattx/Developer/DoAnLapTrinhMang
export PHONGMAY_NETWORK_INTERFACE=en0
export PHONGMAY_CERT_DIR="$HOME/phongmay-utm-certs.kvhTpM"
export PHONGMAY_SECURITY_PROFILE=lan

cd "$REPO_DIR"
SERVER_IP="$(ipconfig getifaddr "$PHONGMAY_NETWORK_INTERFACE")"
printf 'Mac Server IP = %s\n' "$SERVER_IP"
```

Nếu đây là lần cài đầu tiên và chưa có `cluster.txt`, tạo khóa phòng:

```bash
umask 077
openssl rand -hex 32 > "$PHONGMAY_CERT_DIR/cluster.txt"
```

Nếu đã có Client đang chạy, không tạo khóa mới. Hãy tìm và dùng lại file cũ, vì Server và các Agent phải dùng cùng một nội dung `cluster.txt`.

`en0` phải là card đang có mạng. Nếu IP rỗng, chạy `networksetup -listallhardwareports`, tìm `Device` của Wi-Fi hoặc Ethernet đang dùng rồi thay lại `PHONGMAY_NETWORK_INTERFACE`.

Nạp khóa phòng vào phiên Terminal:

```bash
export PHONGMAY_CLUSTER_KEY="$(tr -d '\r\n' < "$PHONGMAY_CERT_DIR/cluster.txt")"
```

Kiểm tra khóa đã được nạp:

```bash
printf 'Cluster key length: %s\n' "${#PHONGMAY_CLUSTER_KEY}"
```

Kết quả của khóa được tạo bằng lệnh trên là `64`. Nếu file không tồn tại, Server profile `lan` sẽ không khởi động. Xem thêm [hướng dẫn xử lý lỗi](20-xu-ly-loi-macos-windows.md).

## 3. Kiểm tra certificate và khởi động Server

Kiểm tra thời hạn và IP mà certificate Server xác nhận:

```bash
openssl x509 -in "$PHONGMAY_CERT_DIR/server.pem" \
  -noout -dates -ext subjectAltName
```

Lệnh này kiểm tra `notAfter` và SAN IP của **Server**. IP trong SAN phải trùng `SERVER_IP`. Lệnh này không kiểm tra `ClientId` của Agent.

Khởi động Server:

```bash
cd "$REPO_DIR"
zsh scripts/lan-server-macos.sh
```

Nếu Terminal đang ở `~`, phải chạy `cd "$REPO_DIR"` trước hoặc dùng:

```bash
zsh /Users/caotiendattx/Developer/DoAnLapTrinhMang/scripts/lan-server-macos.sh
```

Script sẽ tự cấp lại `server.pem` nếu IP hiện tại khác IP trong SAN. Giữ Terminal này mở. Dashboard là `https://<SERVER_IP>:5050`.

## 4. Chuẩn bị Windows Client

Tạo thư mục chứa các tệp bí mật:

```powershell
New-Item -ItemType Directory -Force C:\PhongMayCerts
```

Chép vào đó `ca.pem`, `agent.pem`, `agent.key` và `cluster.txt`. `cluster.txt` phải giống trên Server. Không chép `ca.key`, `server.key` hoặc toàn bộ thư mục certificate của Mac sang Windows. `agent.pem` phải có URI SAN phù hợp với `ClientId`, ví dụ `urn:phongmay:agent:host-pc-01`.

Tải và giải nén Agent từ [GitHub Releases](https://github.com/pliam1304/DoAnLapTrinhMang/releases). Mở PowerShell trong thư mục Agent rồi kiểm tra đường truyền:

```powershell
$ServerIp = '172.20.10.4'
Test-NetConnection $ServerIp -Port 8888
```

`Test-NetConnection` chỉ kiểm tra TCP port `8888`, chưa ghép nối Agent. Khi có `TcpTestSucceeded : True`, chạy:

```powershell
.\lan-agent-windows.ps1 -ServerIp $ServerIp -CertDir C:\PhongMayCerts
```

Agent sẽ đọc certificate, mở TLS đến Server, gửi handshake và đăng ký Client. Nếu thành công, máy xuất hiện trên Dashboard.

## 5. Khi Mac đổi địa chỉ mạng

Chạy lại bước 2 và bước 3 với IP mới. Script sẽ cấp lại `server.pem` nếu SAN còn IP cũ. Không cần cấp lại `agent.pem` hoặc `agent.key` chỉ vì IP Server thay đổi.

Dừng Agent cũ bằng `Ctrl+C`, rồi chạy lại trên Windows:

```powershell
.\lan-agent-windows.ps1 -ServerIp <IP-MAC-MOI> -CertDir C:\PhongMayCerts
```

Chỉ cấp lại certificate Agent khi đổi CA, đổi `ClientId`, certificate hết hạn hoặc private key bị lộ.

## 6. Thêm Client mới

Tạo `ClientId` duy nhất, cấp một cặp `agent.pem`/`agent.key` riêng có URI SAN tương ứng, rồi chép `ca.pem`, cặp Agent và `cluster.txt` vào `C:\PhongMayCerts` của máy mới. Cài và chạy Agent bằng IP Server như bước 4.

## 7. Khi gặp lỗi

Mở [tài liệu xử lý lỗi Mac–Windows](20-xu-ly-loi-macos-windows.md). Tài liệu này phân loại lỗi theo thông báo hiển thị, gồm thiếu `cluster.txt`, sai IP SAN, không mở được port TCP, lỗi TLS và Client không xuất hiện trên Dashboard.
