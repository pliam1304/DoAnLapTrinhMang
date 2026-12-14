#!/bin/zsh
set -euo pipefail

# Khởi chạy Server LAN và tự cập nhật certificate theo IP Wi-Fi hiện tại.
repo_dir="$(cd "$(dirname "$0")/.." && pwd)"
cert_dir="${PHONGMAY_CERT_DIR:-$HOME/phongmay-utm-certs.kvhTpM}"
interface_name="${PHONGMAY_NETWORK_INTERFACE:-en0}"

server_ip="$(ipconfig getifaddr "$interface_name" 2>/dev/null || true)"
if [[ -z "$server_ip" ]]; then
  server_ip="$(route get default 2>/dev/null | awk '/interface:/{print $2; exit}' | xargs -I{} ipconfig getifaddr {} 2>/dev/null || true)"
fi
if [[ ! "$server_ip" =~ ^([0-9]{1,3}\.){3}[0-9]{1,3}$ ]]; then
  print -u2 "Không tìm thấy IPv4 đang hoạt động trên $interface_name."
  exit 1
fi

for file in "$cert_dir/ca.pem" "$cert_dir/ca.key" "$cert_dir/server.key"; do
  [[ -f "$file" ]] || { print -u2 "Thiếu file bắt buộc: $file"; exit 1; }
done

current_san="$(openssl x509 -in "$cert_dir/server.pem" -noout -ext subjectAltName 2>/dev/null | sed -n 's/.*IP Address:\([^,]*\).*/\1/p' | tr -d '[:space:]' || true)"
if [[ "$current_san" != "$server_ip" ]]; then
  timestamp="$(date +%Y%m%d-%H%M%S)"
  [[ -f "$cert_dir/server.pem" ]] && cp "$cert_dir/server.pem" "$cert_dir/server.pem.$timestamp.bak"
  [[ -f "$cert_dir/server.csr" ]] && cp "$cert_dir/server.csr" "$cert_dir/server.csr.$timestamp.bak"
  openssl req -new -key "$cert_dir/server.key" -out "$cert_dir/server.csr" \
    -subj "/CN=PhongMay Mac Server"
  ext_file="$(mktemp)"
  trap 'rm -f "$ext_file"' EXIT
  cat > "$ext_file" <<EOF
basicConstraints = critical,CA:FALSE
keyUsage = critical,digitalSignature,keyEncipherment
extendedKeyUsage = serverAuth
subjectAltName = IP:$server_ip
EOF
  openssl x509 -req -in "$cert_dir/server.csr" \
    -CA "$cert_dir/ca.pem" -CAkey "$cert_dir/ca.key" -CAcreateserial \
    -out "$cert_dir/server.pem" -days "${PHONGMAY_CERT_DAYS:-14}" \
    -sha256 -extfile "$ext_file"
  openssl verify -CAfile "$cert_dir/ca.pem" -purpose sslserver "$cert_dir/server.pem"
  print "Đã cấp lại server.pem cho $server_ip. Không cần chép lại certificate Agent."
else
  print "Giữ certificate hiện tại, SAN đã là $server_ip."
fi

export PHONGMAY_SECURITY_PROFILE="${PHONGMAY_SECURITY_PROFILE:-lan}"
export PHONGMAY_BIND_HOST="$server_ip"
export PHONGMAY_SERVER_IDENTITY_TYPE=ip
export PHONGMAY_SERVER_IDENTITY="$server_ip"
export PHONGMAY_CA_CERTIFICATE_PATH="$cert_dir/ca.pem"
export PHONGMAY_SERVER_CERTIFICATE_PATH="$cert_dir/server.pem"
export PHONGMAY_SERVER_PRIVATE_KEY_PATH="$cert_dir/server.key"
export PHONGMAY_TCP_PORT="${PHONGMAY_TCP_PORT:-8888}"
export PHONGMAY_UDP_PORT="${PHONGMAY_UDP_PORT:-9999}"
export PHONGMAY_HTTP_PORT="${PHONGMAY_HTTP_PORT:-5050}"
export PHONGMAY_ALLOW_REAL_SHUTDOWN="${PHONGMAY_ALLOW_REAL_SHUTDOWN:-false}"
export PHONGMAY_ALLOW_OS_CAPTURE="${PHONGMAY_ALLOW_OS_CAPTURE:-true}"

cd "$repo_dir"
exec dotnet run --project src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj --no-launch-profile
