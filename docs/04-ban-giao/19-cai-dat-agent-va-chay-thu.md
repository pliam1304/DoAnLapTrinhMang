# Cài đặt Agent và chạy thử hệ thống

## Chạy nhanh

Code target **.NET 8**, còn solution `.slnx` cần **.NET SDK 10** để build/điều phối.

```sh
dotnet build QuanLyPhongMay.slnx
dotnet run --project src/QuanLyPhongMay.Server
```

Mở dashboard tại `http://127.0.0.1:5050` (profile `dev`, loopback). Server đã có simulator nội bộ; không cần mở thêm Agent trùng ID. Xem [hướng dẫn Windows](../04-ban-giao/06-huong-dan-chay-va-test-windows.md) để cấu hình môi trường và chạy Agent ngoài tiến trình.

Profile `lan` yêu cầu CA, certificate/key, identity và cluster key hợp lệ trước khi mở listener. Xem [hướng dẫn cài đặt](../02-ket-qua-dat-duoc/04-huong-dan-cai-dat-khoi-chay.md) và [cấu hình bảo mật local/LAN](../05-dinh-huong-phat-trien/10-huong-dan-cau-hinh-bao-mat-local-lan.md). Không expose profile `dev` ra LAN.

## Gói Agent nhẹ cho máy Windows

Từ thư mục gốc dự án trên Mac, chạy `./scripts/package-agent.sh` rồi chuyển `out/Agent-Windows.zip` sang máy client. Gói này dùng .NET Runtime 8 có sẵn trên máy và không cần SDK, Git hay Server.

1. Kiểm tra `dotnet --list-runtimes`. Nếu thiếu `Microsoft.NETCore.App 8.x`, cài [.NET Runtime 8 cho Windows](https://dotnet.microsoft.com/download/dotnet/8).
2. Giải nén ZIP. Nhận riêng `ca.pem`, `agent.pem`, `agent.key` và `cluster.txt` từ quản trị viên qua kênh riêng rồi đặt trong `C:\PhongMayCerts`.
3. Mở PowerShell trong thư mục vừa giải nén và chạy lệnh dưới đây. Thay IP ví dụ bằng IP Server khớp với chứng chỉ.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\lan-agent-windows.ps1 -ServerIp 172.16.1.67
```

Giữ cửa sổ mở trong lúc sử dụng. Nhấn Ctrl+C để dừng Agent.

## Cài Agent từ GitHub Releases

Cấp riêng bộ chứng chỉ và khóa như hướng dẫn bên trên. Trong PowerShell, sửa IP rồi chạy một dòng sau. Máy sẽ chia sẻ màn hình và cho phép giáo viên điều khiển trong phiên Agent.

```powershell
$p="$env:TEMP\install-agent.ps1"; curl.exe -fsSL https://github.com/pliam1304/DoAnLapTrinhMang/releases/latest/download/install-agent.ps1 -o $p; if ($LASTEXITCODE -eq 0 -and (Get-FileHash $p).Hash -eq '6b055979c51d4e9598ed27f9f7f5b231927478bcd355afd055f1f2ba1bcf1d84') { powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File $p -ServerIp 172.16.1.67 } else { throw 'Check installer hash' }
```

Dùng phiên PowerShell cho phép chạy script nội bộ. Nếu thiếu .NET Runtime 8, script gọi WinGet. Thêm `-InstallOnly` sau IP để chỉ cài. Chạy lại Agent bằng `& "$env:LOCALAPPDATA\PhongMay\Agent\lan-agent-windows.ps1" -ServerIp 172.16.1.67`.

Để phát hành, đẩy tag mới từ phiên bản đã kiểm tra, ví dụ `git tag agent-v1.0.1 && git push origin agent-v1.0.1`. Workflow chạy test rồi phát hành ZIP, script và SHA256SUMS.txt. Cập nhật mã SHA-256 trong lệnh trên khi thay đổi script cài đặt. Checksum ZIP giúp phát hiện lỗi tải xuống và phụ thuộc vào độ tin cậy của tài khoản phát hành.
