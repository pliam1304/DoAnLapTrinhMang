# Xử lý lỗi Mac Server và Windows Client

## `zsh: can't open input file: scripts/lan-server-macos.sh`

Terminal đang ở thư mục Home hoặc thư mục khác:

```bash
cd /Users/caotiendattx/Developer/DoAnLapTrinhMang
zsh scripts/lan-server-macos.sh
```

## `lan security profile requires cluster key`

Server chưa nhận `PHONGMAY_CLUSTER_KEY`. Tìm khóa cũ:

```bash
find "$HOME" -name cluster.txt -type f -print 2>/dev/null
export PHONGMAY_CLUSTER_KEY="$(tr -d '\r\n' < /duong/dan/cluster.txt)"
```

Nếu đây là phòng mới, tạo khóa một lần:

```bash
openssl rand -hex 32 > "$PHONGMAY_CERT_DIR/cluster.txt"
chmod 600 "$PHONGMAY_CERT_DIR/cluster.txt"
export PHONGMAY_CLUSTER_KEY="$(tr -d '\r\n' < "$PHONGMAY_CERT_DIR/cluster.txt")"
```

Chép cùng `cluster.txt` sang từng Client. Không tạo khóa mới khi đã có Client đang chạy.

## SAN của Server khác IP Mac

```bash
SERVER_IP="$(ipconfig getifaddr "$PHONGMAY_NETWORK_INTERFACE")"
openssl x509 -in "$PHONGMAY_CERT_DIR/server.pem" -noout -ext subjectAltName
```

Chạy lại `zsh scripts/lan-server-macos.sh`. Script sẽ cấp lại `server.pem` bằng `ca.key`. Nếu thiếu `ca.key` hoặc `server.key`, cần khôi phục khóa hoặc tạo bộ certificate mới.

## `TcpTestSucceeded : False`

Kiểm tra Server đã chạy, IP đúng, UTM đang bridged đúng card mạng và firewall cho phép TCP `8888`. Trên Mac có thể kiểm tra:

```bash
nc -vz "$SERVER_IP" 8888
```

## Lỗi TLS hoặc handshake

Kiểm tra `ca.pem` giống nhau, certificate chưa hết hạn, giờ hệ thống đúng, `agent.key` khớp `agent.pem`, và URI SAN của Agent khớp `ClientId`. Không tắt kiểm tra certificate để né lỗi.

## Agent chạy nhưng không xuất hiện

Kiểm tra Agent dùng đúng `-ServerIp`, `cluster.txt` giống Server, ClientId không bị trùng và firewall không chặn TCP `8888`. Nếu dùng UDP discovery, mở UDP `9999` và bảo đảm hai máy cùng broadcast domain.

## Không mở được Dashboard

Dùng URL có IP nằm trong SAN của Server:

```text
https://<SERVER_IP>:5050
```

Không dùng `http://` hoặc `localhost` cho phiên LAN nếu certificate chỉ cấp cho IP LAN.
