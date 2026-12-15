#!/usr/bin/env bash
set -euo pipefail
cert_dir=$(cd "${1:?Cần đường dẫn thư mục chứng chỉ Server}" && pwd)
server_ip=${2:-$(tailscale ip -4)}
[[ -n "$server_ip" ]] || exit 1
shared="$cert_dir"
if [[ -f "$cert_dir/client/ca.pem" ]]; then shared="$cert_dir/client"; fi
for path in "$cert_dir/server.pem" "$cert_dir/server.key" "$shared/ca.pem" "$shared/cluster.txt"; do
  [[ -s "$path" ]] || { echo "Thiếu hoặc trống $path" >&2; exit 1; }
done
export PHONGMAY_SECURITY_PROFILE=lan PHONGMAY_BIND_HOST="$server_ip"
export PHONGMAY_SERVER_IDENTITY_TYPE=ip PHONGMAY_SERVER_IDENTITY="$server_ip"
export PHONGMAY_CA_CERTIFICATE_PATH="$shared/ca.pem"
export PHONGMAY_SERVER_CERTIFICATE_PATH="$cert_dir/server.pem"
export PHONGMAY_SERVER_PRIVATE_KEY_PATH="$cert_dir/server.key"
PHONGMAY_CLUSTER_KEY=$(tr -d '\r\n' < "$shared/cluster.txt")
export PHONGMAY_CLUSTER_KEY PHONGMAY_ALLOW_REAL_SHUTDOWN=false
cd "$(dirname "$0")/../src/QuanLyPhongMay.Server"
exec dotnet run --no-launch-profile
