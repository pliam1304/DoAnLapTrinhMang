# Kết nối Mac Server với máy Windows thật qua Tailscale

Ngày 14/12/2026, người vận hành xác nhận Agent trên laptop Windows thật đã kết nối được với Server trên Mac. Phiên này dùng profile `lan`, xác thực hai chiều bằng chứng chỉ (mTLS) và khóa cụm HMAC. Agent kết nối trực tiếp bằng `--server`, nên không cần chờ UDP broadcast trên cổng 9999.

| Vai trò | Tên máy | IPv4 Tailscale |
|---|---|---|
| Server macOS | macbook-pro-2 | 100.94.179.116 |
| Agent Windows | laptop-3a0cog18 | 100.111.189.56 |

## 1. Xác định địa chỉ trên Mac

Hai máy đã đăng nhập cùng mạng Tailscale. Trên Mac chạy trong Terminal:

```zsh
tailscale ip -4
tailscale status
tailscale ping --c 1 100.111.189.56
```

Laptop phản hồi trực tiếp sau 9 ms. Script `scripts/lan-server-macos.sh` mặc định chọn IP Wi-Fi nên phiên này đặt trực tiếp IP Tailscale cho cả địa chỉ lắng nghe và danh tính Server.

## 2. Cấp chứng chỉ cho đúng máy

Chứng chỉ Agent cũ dành cho máy khác. Với `PHONGMAY_MASK_HOST_IDENTITY=false`, Agent tạo ClientId bằng tiền tố `host-` và tên máy viết thường. Kiểm tra bằng `$env:COMPUTERNAME` trên Windows. Tên tài khoản ASUS không phải tên máy.

Phiên thử dùng thư mục tạm `/private/tmp/phongmay.Y9fJ1YM8` trên Mac. Nếu chỉ khởi động lại với chứng chỉ còn hạn, dùng lại thư mục đó ở bước 3. Các lệnh dưới đây tái tạo bộ mới bằng OpenSSL trên Mac. Khi tạo lại, cần thay cả gói trên Windows. Chứng chỉ có hạn 7 ngày.

```zsh
umask 077
d=$(mktemp -d /private/tmp/phongmay.XXXXXXXX)
echo "$d"
cd "$d"
mkdir client
openssl req -x509 -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes \
  -keyout ca.key -out client/ca.pem -subj /CN=PhongMay-Test -days 7 \
  -addext 'basicConstraints=critical,CA:TRUE'

cat > server.ext <<'EOF'
extendedKeyUsage=serverAuth
subjectAltName=IP:100.94.179.116
EOF
cat > client/agent.ext <<'EOF'
basicConstraints=critical,CA:FALSE
keyUsage=critical,digitalSignature,keyEncipherment
extendedKeyUsage=clientAuth
subjectAltName=URI:urn:phongmay:agent:host-laptop-3a0cog18
EOF

for name in server client/agent; do
  openssl req -new -newkey ec -pkeyopt ec_paramgen_curve:P-256 -nodes \
    -keyout "$name.key" -out "$name.csr" -subj "/CN=${name:t}"
  openssl x509 -req -in "$name.csr" -CA client/ca.pem -CAkey ca.key \
    -CAcreateserial -extfile "$name.ext" -days 7 -out "$name.pem"
done
openssl verify -CAfile client/ca.pem server.pem client/agent.pem
openssl rand -hex 32 > client/cluster.txt
zip -j PhongMay.zip client/ca.pem client/agent.pem client/agent.key client/cluster.txt
```

Cả hai chứng chỉ phải báo `OK`. Chỉ chuyển `PhongMay.zip` cho laptop đích qua kênh riêng như Taildrop. Giữ `ca.key` và `server.key` trên Mac. Không đưa ZIP, khóa hay PIN vào Git.

## 3. Chạy Server trên Mac

Lượt build mới trong phiên thử thất bại sau 5 phút, nên Server chạy bằng DLL Debug .NET 8 có sẵn. Nếu chưa có DLL, chạy `dotnet build src/QuanLyPhongMay.Server` từ thư mục gốc dự án trước. Máy khác cần sửa đường dẫn dự án trong script.

Nếu Server vẫn chạy thì chuyển sang bước 4. Để dùng lại thư mục phiên cũ trong Terminal mới, đặt `d=/private/tmp/phongmay.Y9fJ1YM8`. Nếu vừa tạo chứng chỉ mới thì giữ nguyên biến `d` của bước 2.

```zsh
cd "$d"
cat > start.sh <<'EOF'
cd /Users/caotiendattx/Developer/DoAnLapTrinhMang/src/QuanLyPhongMay.Server || exit 1
d=${0:A:h}
export PHONGMAY_SECURITY_PROFILE=lan
export PHONGMAY_BIND_HOST=100.94.179.116
export PHONGMAY_SERVER_IDENTITY_TYPE=ip
export PHONGMAY_SERVER_IDENTITY=100.94.179.116
export PHONGMAY_CLUSTER_KEY=$(cat "$d/client/cluster.txt")
export PHONGMAY_CA_CERTIFICATE_PATH="$d/client/ca.pem"
export PHONGMAY_SERVER_CERTIFICATE_PATH="$d/server.pem"
export PHONGMAY_SERVER_PRIVATE_KEY_PATH="$d/server.key"
exec dotnet bin/Debug/net8.0/QuanLyPhongMay.Server.dll
EOF
launchctl submit -l local.phongmay.test74519 -o "$d/live.log" -e "$d/error.log" -- /bin/zsh -l "$d/start.sh"
lsof -nP -iTCP:8888 -iTCP:5050 -sTCP:LISTEN
```

Server chạy nền bằng launchctl. Mở [dashboard](https://100.94.179.116:5050) trên Mac và xem PIN của phiên trong `live.log`. Trình duyệt có thể cảnh báo do CA riêng. Kiểm tra bằng CA đã tạo:

```zsh
curl --cacert "$d/client/ca.pem" -sS -o /dev/null -w '%{http_code}\n' https://100.94.179.116:5050/
openssl s_client -connect 100.94.179.116:8888 -CAfile "$d/client/ca.pem" \
  -cert "$d/client/agent.pem" -key "$d/client/agent.key" \
  -verify_ip 100.94.179.116 -brief </dev/null
```

Trên Mac, dashboard trả HTTP 200 và OpenSSL báo `Verification: OK` với TLS 1.2. Phép thử này chỉ kiểm tra TLS, chưa thực hiện handshake ứng dụng của Agent.

## 4. Chạy Agent trên Windows thật

Giải nén bốn file vào thẳng `C:\PhongMayCerts`. PowerShell từng báo `CommandNotFoundException` khi gọi `.\scripts\lan-agent-windows.ps1`. Cách đã dùng là đặt biến môi trường trong cùng cửa sổ PowerShell rồi gọi trực tiếp dự án Agent. Máy cần có .NET SDK phù hợp.

Chỉ chạy trên máy được phép giám sát. Cấu hình dưới đây cho phép chụp màn hình thật và vô hiệu hóa lệnh tắt máy thật.

```powershell
Set-Location 'C:\Users\ASUS\Downloads\DoAnLapTrinhMang'
$cert = 'C:\PhongMayCerts'
$env:PHONGMAY_SECURITY_PROFILE = 'lan'
$env:PHONGMAY_BIND_HOST = '127.0.0.1'
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY_TYPE = 'ip'
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY = '100.94.179.116'
$env:PHONGMAY_CA_CERTIFICATE_PATH = "$cert\ca.pem"
$env:PHONGMAY_AGENT_CERTIFICATE_PATH = "$cert\agent.pem"
$env:PHONGMAY_AGENT_PRIVATE_KEY_PATH = "$cert\agent.key"
$env:PHONGMAY_AGENT_IDENTITY_TYPE = 'uri'
$env:PHONGMAY_MASK_HOST_IDENTITY = 'false'
$env:PHONGMAY_ALLOW_OS_CAPTURE = 'true'
$env:PHONGMAY_ALLOW_REAL_SHUTDOWN = 'false'
$env:PHONGMAY_CLUSTER_KEY = (Get-Content "$cert\cluster.txt" -Raw).Trim()

dotnet run --project .\src\QuanLyPhongMay.Agent\QuanLyPhongMay.Agent.csproj --no-launch-profile -- --server 100.94.179.116
```

Giữ cửa sổ PowerShell mở. Kiểm tra laptop xuất hiện trực tuyến trên dashboard. Phiên này đã xác nhận kết nối hai máy. Chưa có kết quả kiểm thử riêng cho truyền ảnh hoặc từng lệnh điều khiển.

## 5. Xử lý lỗi và kết thúc

- Nếu thiếu project, chạy `Get-ChildItem -Recurse -Filter QuanLyPhongMay.Agent.csproj` rồi sửa đường dẫn sau `--project`.
- Nếu không kết nối được, chạy `Test-NetConnection 100.94.179.116 -Port 8888` trên Windows. Nếu TCP thất bại, kiểm tra Tailscale, cổng lắng nghe trên Mac và quyền truy cập giữa hai máy.
- Nếu TCP thông nhưng Agent bị từ chối, kiểm tra tên máy, IP trong chứng chỉ Server, hạn chứng chỉ, đồng hồ hai máy và việc dùng cùng bộ khóa. Không in khóa ra log.
- Nhấn Ctrl+C ở Windows để dừng Agent. Trên Mac chạy `launchctl remove local.phongmay.test74519` để dừng Server trước khi đổi cấu hình hoặc cấp lại chứng chỉ. Thư mục tạm có thể bị hệ điều hành dọn dẹp.
