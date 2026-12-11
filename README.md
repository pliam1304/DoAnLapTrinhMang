# QuanLyPhongMay

Đồ án Lập trình mạng: giám sát phòng máy qua UDP discovery, TCP stream JPEG và lệnh điều khiển có ACK. Đây là ứng dụng phòng máy trong LAN; các chức năng hệ điều hành thật và nghiệm thu 30 máy cần đánh giá theo đúng nền tảng/môi trường.

## Chạy demo local

Cần .NET SDK 10 để build solution `.slnx`; các project target .NET 8.

```sh
dotnet build QuanLyPhongMay.slnx
dotnet run --project src/QuanLyPhongMay.Server
```

Mở `http://127.0.0.1:5050`. Profile mặc định `dev` chỉ bind loopback. Để thêm Agent giả lập, trong terminal khác:

```sh
dotnet run --project src/QuanLyPhongMay.Agent -- --simulate 10 --server 127.0.0.1
```

Để chạy LAN, cần provision CA và certificate riêng cho Server/Agent, đặt profile `lan`, cấu hình các identity và cluster key. Xem [hướng dẫn cài đặt](docs/02-ket-qua-dat-duoc/04-huong-dan-cai-dat-khoi-chay.md) và [cấu hình bảo mật local/LAN](docs/05-dinh-huong-phat-trien/10-huong-dan-cau-hinh-bao-mat-local-lan.md). Không expose HTTP profile dev ra mạng.

## Kiểm thử

```sh
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj
```

CI workflow ở `.github/workflows/ci.yml` chạy restore, Release build và full test. LAN thật, Windows input/capture hooks và tải 30 máy vật lý chưa được xác nhận bởi test local.

## Hồ sơ

- [Tài liệu dự án](docs/README.md)
- [Báo cáo ngắn](docs/04-ban-giao/02-bao-cao-ngan-2026-12-11.md)
- [Trạng thái và bàn giao agent](docs/05-dinh-huong-phat-trien/09-ban-giao-agent-tiep-quan.md)

