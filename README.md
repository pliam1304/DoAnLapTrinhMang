# QuanLyPhongMay

Đồ án Lập trình mạng: giám sát phòng máy bằng UDP discovery, kết nối TCP song công, truyền ảnh JPEG và điều khiển có ACK. Bản demo local chạy được với simulator; LAN thật, Windows native input/capture/UI và tải 30 máy vật lý vẫn phải nghiệm thu riêng trên môi trường đích.

## Chạy nhanh

Code target **.NET 8**, còn solution `.slnx` cần **.NET SDK 10** để build/điều phối.

```sh
dotnet build QuanLyPhongMay.slnx
dotnet run --project src/QuanLyPhongMay.Server
```

Mở dashboard tại `http://127.0.0.1:5050` (profile `dev`, loopback). Server đã có simulator nội bộ; không cần mở thêm Agent trùng ID. Xem [hướng dẫn Windows](docs/04-ban-giao/06-huong-dan-chay-va-test-windows.md) để cấu hình môi trường và chạy Agent ngoài tiến trình.

Profile `lan` yêu cầu CA, certificate/key, identity và cluster key hợp lệ trước khi mở listener. Xem [hướng dẫn cài đặt](docs/02-ket-qua-dat-duoc/04-huong-dan-cai-dat-khoi-chay.md) và [cấu hình bảo mật local/LAN](docs/05-dinh-huong-phat-trien/10-huong-dan-cau-hinh-bao-mat-local-lan.md). Không expose profile `dev` ra LAN.

## Gói Agent nhẹ cho máy Windows

Trên Mac, chạy `./scripts/package-agent.sh` từ thư mục gốc rồi chuyển `out/Agent-Windows.zip` sang máy client. Gói này dùng .NET Runtime 8 có sẵn trên máy và không cần SDK, Git hay Server.

1. Kiểm tra `dotnet --list-runtimes`. Nếu thiếu `Microsoft.NETCore.App 8.x`, cài [.NET Runtime 8 cho Windows](https://dotnet.microsoft.com/download/dotnet/8).
2. Giải nén ZIP. Nhận riêng `ca.pem`, `agent.pem`, `agent.key` và `cluster.txt` từ quản trị viên qua kênh riêng rồi đặt trong `C:\PhongMayCerts`.
3. Mở PowerShell trong thư mục vừa giải nén và chạy lệnh dưới đây. Thay IP ví dụ bằng IP Server khớp với chứng chỉ.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\lan-agent-windows.ps1 -ServerIp 172.16.1.67
```

Giữ cửa sổ mở trong lúc sử dụng. Nhấn Ctrl+C để dừng Agent.

## Mô hình mạng

```mermaid
flowchart LR
    A[Agent / simulator] -- "UDP ANNOUNCE<br/>heartbeat :9999" --> S[Server]
    S -- "UDP DISCOVER<br/>broadcast :9999" --> A
    A <-->|"TCP song công :8888<br/>HANDSHAKE · JPEG · command · ACK"| S
    S <--> D[Dashboard HTTP :5050<br/>HTTPS ở profile lan]
```

UDP broadcast không bảo đảm giao hàng, thứ tự hay chống giả mạo; nó chỉ mang `DISCOVER`/`ANNOUNCE` và heartbeat để gợi ý endpoint, sau đó Server vẫn phải kiểm tra handshake, identity và quyền. `ANNOUNCE` hiện mang `ClientId`, hostname, OS, địa chỉ IP, kích thước màn hình, trạng thái lock/simulator, timestamp và auth tag; TCP port dùng theo cấu hình discovery hiện hành, không phải một trường trong ANNOUNCE.

TCP là byte stream nên một lần `Write` không đồng nghĩa một packet đến nguyên vẹn. `PacketFramer` dùng magic `[AA55]`, `PacketType`, độ dài payload big-endian và payload để xử lý dính/tách byte; payload JPEG có thể bị chia qua nhiều lần đọc nhưng được tái lập thành một `SCREEN_FRAME`. `LatestFrameSlot` ưu tiên frame mới nhất để tránh dồn trễ, còn command/ACK được giữ theo `ClientId`, command ID và attempt.

Ví dụ trên lớp: Server phát `DISCOVER`, Agent trả `ANNOUNCE` với metadata nhận diện, sau đó Agent mở TCP theo port đã cấu hình và gửi `HANDSHAKE` + frame JPEG đầu tiên. Khi giáo viên bấm LOCK, Server ghi lệnh vào ledger; Agent kiểm tra dedup/attempt, áp dụng simulator policy hoặc báo unsupported native OS, rồi trả `ACK`. Mất kết nối kích hoạt watchdog/fail-safe theo snapshot; retry phải giữ đúng `ClientId`, command ID và attempt.

## Kiểm thử và giới hạn

```sh
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj
```

CI ở `.github/workflows/ci.yml` chạy restore, Release build và test. Test local không tự chứng minh UDP hai host, certificate provisioning/rotation, Windows input hook, native alert/capture, firewall/NIC hay benchmark 1/10/30 máy vật lý.

## Hồ sơ báo cáo

- [Tổng quan chức năng](docs/06-bao-cao-mon-hoc/01-tong-quan-chuc-nang.md)
- [Chi tiết chức năng](docs/06-bao-cao-mon-hoc/02-chi-tiet-chuc-nang.md)
- [Câu hỏi ôn tập và bảo vệ](docs/06-bao-cao-mon-hoc/03-cau-hoi-on-tap-va-bao-ve.md)
- [Nội dung sơ đồ](docs/06-bao-cao-mon-hoc/04-noi-dung-so-do.md)
- [Nội dung báo cáo Word](docs/06-bao-cao-mon-hoc/05-noi-dung-bao-cao-word.md)
- [Tuyên bố AI và vai trò sinh viên](docs/06-bao-cao-mon-hoc/06-tuyen-bo-ai-va-vai-tro-sinh-vien.md)
- [Tài liệu dự án](docs/README.md)
- [Bàn giao kỹ thuật](docs/04-ban-giao/01-ban-giao-ky-thuat.md)
- [Trạng thái bàn giao agent](docs/05-dinh-huong-phat-trien/09-ban-giao-agent-tiep-quan.md)

## Cài Agent từ GitHub Releases

Cấp riêng bộ chứng chỉ và khóa như hướng dẫn bên trên. Trong PowerShell, sửa IP rồi chạy một dòng sau. Máy sẽ chia sẻ màn hình và cho phép giáo viên điều khiển trong phiên Agent.

```powershell
$p="$env:TEMP\install-agent.ps1"; curl.exe -fsSL https://github.com/pliam1304/DoAnLapTrinhMang/releases/latest/download/install-agent.ps1 -o $p; if ($LASTEXITCODE -eq 0 -and (Get-FileHash $p).Hash -eq '6b055979c51d4e9598ed27f9f7f5b231927478bcd355afd055f1f2ba1bcf1d84') { powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File $p -ServerIp 172.16.1.67 } else { throw 'Check installer hash' }
```

Dùng phiên PowerShell cho phép chạy script nội bộ. Nếu thiếu .NET Runtime 8, script gọi WinGet. Thêm `-InstallOnly` sau IP để chỉ cài. Chạy lại Agent bằng `& "$env:LOCALAPPDATA\PhongMay\Agent\lan-agent-windows.ps1" -ServerIp 172.16.1.67`.

Để phát hành, đẩy tag mới từ phiên bản đã kiểm tra, ví dụ `git tag agent-v1.0.1 && git push origin agent-v1.0.1`. Workflow chạy test rồi phát hành ZIP, script và SHA256SUMS.txt. Cập nhật mã SHA-256 trong lệnh trên khi thay đổi script cài đặt. Checksum ZIP giúp phát hiện lỗi tải xuống và phụ thuộc vào độ tin cậy của tài khoản phát hành.
