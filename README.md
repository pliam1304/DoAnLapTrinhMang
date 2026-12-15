# Quản lý phòng máy — Báo cáo bài tập nhóm môn Lập trình mạng

## 1. Mục đích và kiến trúc

Hệ thống giúp giảng viên theo dõi nhiều máy thực hành từ một trình duyệt, gửi hướng dẫn, chia sẻ màn hình, phát đề và nhận bài. Mỗi máy sinh viên chạy một chương trình **Agent**. **Server** trên máy giảng viên quản lý kết nối, kiểm tra quyền người dùng và chuyển dữ liệu đến đúng máy.

Ví dụ, nếu có ba máy đang kết nối và hỗ trợ nhận đề, trình duyệt chỉ tải tệp lên Server một lần. Server dùng `Parallel.ForEachAsync` để gửi cùng tệp qua ba kết nối TCP với số tác vụ đồng thời có giới hạn. Các máy sinh viên không cần biết địa chỉ của nhau.

```mermaid
flowchart LR
    D["Trình duyệt giảng viên"] <-->|"HTTP(S) và WebSocket · 5050"| S["Server"]
    S -.->|"UDP 9999 · DISCOVER"| A["Agent trên mỗi máy"]
    A -.->|"UDP 9999 · ANNOUNCE"| S
    S -->|"TCP 8888 · lệnh, đề bài, ảnh giảng viên"| A
    A -->|"Cùng kết nối TCP · ACK, ảnh, bài nộp"| S
```

Sơ đồ dùng các cổng mặc định. Mã nguồn C# chạy trên .NET 8 và gồm bốn dự án chính. [Client WPF](docs/04-ban-giao/20-lop-hoc-wpf.md) cung cấp giao diện Windows để nhận đề, nộp bài và yêu cầu hỗ trợ. [Server](src/QuanLyPhongMay.Server) dùng ASP.NET Core để cung cấp API và giao diện HTML, CSS, JavaScript. [Agent](src/QuanLyPhongMay.Agent) giao tiếp với hệ điều hành. [Common](src/QuanLyPhongMay.Common) định nghĩa định dạng gói tin, mô hình dữ liệu và quy tắc xác thực dùng chung.

## 2. Từ lúc tìm máy đến khi thiết lập phiên

1. **Tìm Server bằng UDP.** `UdpDiscoveryService` phát quảng bá `DISCOVER` trong mạng nội bộ. `UdpDiscoveryAgent` nhận địa chỉ và cổng TCP của Server, đồng thời gửi định kỳ `ANNOUNCE` chứa mã máy, tên máy và trạng thái. Một gói UDP quảng bá có thể đến nhiều máy. Nếu gói bị mất, máy trạm có thể nhận đợt phát tiếp theo. Khi đã biết IP, Agent có thể nhận địa chỉ trực tiếp qua `--server`.
2. **Xác thực và ghép nối.** `TcpClientAgent` chủ động mở kết nối TCP đến `TcpControlServer`. Ở chế độ LAN, hai đầu dùng `SslStream` để kiểm tra chứng chỉ của nhau và mã hóa đường truyền. Agent gửi `HANDSHAKE` để Server đối chiếu mã máy `ClientId` với danh tính đã xác thực. Khóa chung của phòng dùng để kiểm tra mã HMAC-SHA256 trên thông điệp khám phá và bắt tay. Chỉ thấy máy qua UDP chưa đủ để gửi lệnh.
3. **Duy trì phiên.** Hai đầu có thể gửi và nhận đồng thời trên cùng kết nối TCP. Server gửi `PING` và chờ `PONG` để phát hiện phiên mất phản hồi. Khi Agent kết nối lại, Server dùng `ClientId` để nhận diện máy dù kết nối TCP đã thay đổi.

### TCP phân biệt ảnh và lệnh bằng cách nào?

TCP truyền một dòng byte liên tục. Một lần đọc có thể chỉ nhận được một phần ảnh hoặc chứa dữ liệu của nhiều gói. Hai đầu dùng [PacketFramer](src/QuanLyPhongMay.Common/Protocol/PacketFramer.cs) để đọc đủ phần đầu 7 byte, kiểm tra độ dài rồi đọc đúng số byte nội dung.

```text
| AA 55 (2 byte) | Loại gói (1 byte) | Độ dài (4 byte, big-endian) | Nội dung |
```

Ví dụ, nếu phần đầu báo ảnh JPEG dài 12.000 byte nhưng lần đọc đầu chỉ nhận 8.000 byte ảnh, bên nhận chờ đủ 4.000 byte còn lại rồi mới giải mã ảnh. Byte tiếp theo sẽ thuộc gói mới.

## 3. Cơ chế xử lý các chức năng chính

### Quản lý nhiều máy và xử lý bất đồng bộ

`TcpControlServer` dùng `AcceptTcpClientAsync` để tiếp nhận kết nối. Mỗi máy có một `ClientSession` với tác vụ nhận dữ liệu và tác vụ kiểm tra kết nối riêng. Server lưu các phiên trong `ConcurrentDictionary<string, ClientSession>` để nhiều tác vụ có thể tra cứu theo `ClientId`. `WorkstationRegistry` lưu trạng thái máy phục vụ giao diện.

Khi máy A gửi ảnh chậm, `await` cho phép Server tiếp tục xử lý máy B. Nếu lệnh và gói `PING` cùng cần ghi xuống máy B, `SemaphoreSlim` cho từng phiên đảm bảo ghi xong gói này mới ghi gói tiếp theo. `CancellationToken` giúp dừng các tác vụ khi phiên đóng.

### Gửi lệnh và xác nhận kết quả

Server kiểm tra quyền, ghi lệnh vào `PendingCommandLedger` rồi gửi đến máy được chọn. Agent dùng `RemoteControlExecutor` để kiểm tra lệnh trùng, gọi chức năng tương ứng và gửi kết quả qua `ACK`. TCP bảo đảm thứ tự byte. ACK ở tầng ứng dụng cho biết Agent đã xử lý lệnh ra sao.

**Ví dụ khi mất ACK.** Máy A đã thực hiện lệnh khóa nhưng kết nối đứt trước khi Server nhận phản hồi. Server đánh dấu lệnh chưa được xác nhận. Khi gửi lại, hệ thống giữ mã lệnh và phân biệt lần thử. Nếu Agent còn lưu kết quả của lệnh đó, nó trả lại kết quả đã lưu, tránh thực hiện lần thứ hai.

### Theo dõi và chia sẻ màn hình

- **Máy sinh viên → giảng viên.** `ScreenCaptureService` tạo ảnh JPEG theo kích thước và chất lượng được cấu hình. `LatestFrameSlot` chỉ giữ ảnh mới nhất đang chờ gửi. Nếu mạng chậm và ảnh thứ ba đã sẵn sàng khi ảnh thứ hai còn chờ, Agent thay ảnh thứ hai bằng ảnh thứ ba để giảm độ trễ.
- **Giảng viên → các máy sinh viên.** Trình duyệt gọi `getDisplayMedia()` để giảng viên chọn nội dung chia sẻ, dùng Canvas tạo ảnh JPEG rồi gửi qua WebSocket đến Server. Server chuyển ảnh qua TCP tới tất cả Agent đã báo hỗ trợ nhận màn hình. `TeacherScreenViewer` hiển thị ảnh trên Windows.

### Phát đề, thu bài và theo dõi thực hành

- **Truyền tệp.** `ClassroomFile` đóng gói tên và nội dung tệp, kiểm tra tên hợp lệ và giới hạn mỗi tệp ở 5 MiB. Khi sinh viên nộp bài, `ClassroomFileInbox` gắn tệp với `ClientId` của phiên gửi. Nhờ đó giảng viên phân biệt được hai bài cùng tên. Chức năng này yêu cầu Agent Windows thật có kết nối TLS.
- **Nhật ký hoạt động.** Sau khi người dùng đồng ý theo dõi, `ClassroomMonitor` định kỳ đọc trạng thái cửa sổ ứng dụng. `DriveMonitor` dùng `FileSystemWatcher` để nhận sự kiện thay đổi trong thư mục được cấu hình. Trên Server, `MonitorJournal` dùng `Dictionary` để tìm hoạt động đang diễn ra và `Queue` để lưu các sự kiện theo thứ tự.

### Tài khoản và phân quyền

`AccountManager` quản lý tài khoản và phiên đăng nhập trong bộ nhớ bằng hai `ConcurrentDictionary`. Mật khẩu được băm bằng PBKDF2-SHA256 với giá trị ngẫu nhiên riêng cho từng mật khẩu. Khi đăng nhập thành công, Server cấp mã phiên. `ServerApiEndpoints` kiểm tra vai trò của phiên trước khi xử lý yêu cầu. **Viewer** được xem, **CoAdmin** được điều khiển và **Host** có thêm quyền quản lý tài khoản.

## 4. Công cụ và mức hỗ trợ từng hệ điều hành

Phần mạng dùng `System.Net.Sockets`, `System.Net.Security` và `System.Text.Json` của .NET. Các thao tác trực tiếp trên máy trạm phụ thuộc vào API của từng hệ điều hành.

| Hệ điều hành của Agent | Thư viện, công cụ và nguyên tắc hoạt động |
| --- | --- |
| Windows | C# gọi Win32 qua P/Invoke. `user32.dll` cung cấp `BlockInput` để khóa hoặc mở bàn phím và chuột, `MessageBoxW` để hiện thông báo. `gdi32.dll` sao chép và thu nhỏ ảnh màn hình. `SimpleJpegEncoder` mã hóa ảnh. PowerShell dùng Windows Forms và System.Drawing để hiển thị màn hình giảng viên. Tắt máy thật dùng `shutdown.exe` khi cấu hình cho phép. |
| macOS | Agent gọi `screencapture` để chụp ảnh và `sips` để đổi kích thước, chất lượng JPEG khi được cấp quyền. Chưa có phần khóa đầu vào hoặc hiện cảnh báo hệ thống tương đương Windows. |
| Linux | Có thể chạy phần mạng và mô phỏng bằng .NET. Agent hiện dựng ảnh mô phỏng, chưa tích hợp API chụp màn hình thật, khóa đầu vào hoặc hiện cảnh báo hệ thống. |

Khi không lấy được ảnh thật, Agent có thể dựng ảnh thay thế. Vì vậy, thấy ảnh trên giao diện chưa đủ để kết luận máy trạm đã cấp quyền chụp màn hình.

## 5. Kiểm thử và chạy thử

Dự án dùng xUnit để kiểm thử và GitHub Actions để tự động build, chạy test và đóng gói Agent khi phát hành. Các ca kiểm thử tự động và mô phỏng giúp kiểm tra giao thức, quản lý phiên và xử lý lệnh trùng. Khả năng đáp ứng của 30 máy vật lý cần được đo riêng trong phòng máy.

Từ thư mục gốc, dùng .NET SDK 10 để mở solution `.slnx` và .NET 8 để chạy ứng dụng.

```sh
dotnet build QuanLyPhongMay.slnx
dotnet test tests/QuanLyPhongMay.Tests
dotnet run --project src/QuanLyPhongMay.Server
```

Mở [giao diện giảng viên](http://127.0.0.1:5050) để thử với các máy mô phỏng tích hợp. Xem [hướng dẫn cài Agent và triển khai LAN](docs/04-ban-giao/19-cai-dat-agent-va-chay-thu.md) và [tài liệu dự án](docs/README.md).

## 6. Hướng dẫn vận hành cho người dùng

### Cài đặt lần đầu

Máy Server là máy của giảng viên. Máy này cần .NET SDK 10 để build solution, .NET Runtime 8 để chạy ứng dụng, bộ CA/chứng chỉ Server và khóa phòng. Máy Client chỉ cần .NET Runtime 8, gói Agent từ [GitHub Releases](https://github.com/pliam1304/DoAnLapTrinhMang/releases), và bộ tệp chứng chỉ riêng được cấp ngoài repository.

Thực hiện theo thứ tự sau:

1. Trên Server, chuẩn bị `ca.pem`, `server.pem`, `server.key`, `cluster.txt`, đặt profile `lan`, rồi chạy [script khởi động Server LAN](scripts/lan-server-macos.sh). Với bản chạy thử trên cùng máy, dùng profile `dev` và lệnh `dotnet run --project src/QuanLyPhongMay.Server`.
2. Trên mỗi Client, đặt `ca.pem`, `agent.pem`, `agent.key`, `cluster.txt` vào `C:\PhongMayCerts`. Mỗi Client phải có một cặp `agent.pem` và `agent.key` riêng.
3. Cài và chạy Agent bằng [hướng dẫn cài Agent](docs/04-ban-giao/19-cai-dat-agent-va-chay-thu.md), truyền IP hiện tại của Server qua `-ServerIp` nếu không dùng UDP discovery.
4. Mở dashboard bằng HTTPS ở profile `lan`, đăng nhập và chờ Client xuất hiện. Tài liệu kiểm thử đầy đủ giữa Mac và Windows nằm trong [runbook Mac–Windows](docs/04-ban-giao/11-macos-server-utm-windows-client.md).

### Khi địa chỉ mạng thay đổi

Nếu chỉ IP của Server thay đổi, không cần cấp lại chứng chỉ Agent. Dừng Server, chạy lại [script tự cập nhật chứng chỉ theo IP](scripts/lan-server-macos.sh), kiểm tra `server.pem` có SAN chứa IP mới, rồi khởi động Server lại. Trên Client, chạy lại Agent với `-ServerIp <IP-mới>` hoặc để Agent tìm Server bằng UDP. Không sửa `agent.pem` và `agent.key` chỉ vì IP Server đổi.

Nếu đổi CA, đổi `ClientId`, chứng chỉ hết hạn hoặc private key bị lộ, phải cấp lại chứng chỉ liên quan. Khi đổi CA, cập nhật `ca.pem` ở cả Server và tất cả Client. Xem [quy trình cấp chứng chỉ](docs/04-ban-giao/18-ket-noi-mac-windows-that-qua-tailscale.md) và [các biến cấu hình LAN](docs/05-dinh-huong-phat-trien/10-huong-dan-cau-hinh-bao-mat-local-lan.md).

### Thêm một Client mới

1. Đặt tên và tạo `ClientId` duy nhất, ví dụ `host-pc-07`.
2. Cấp cặp `agent.pem`/`agent.key` có URI SAN `urn:phongmay:agent:host-pc-07`, cùng CA với Server.
3. Chuyển `ca.pem`, cặp chứng chỉ Agent và `cluster.txt` qua kênh riêng đến Client. Không chuyển `ca.key` hoặc `server.key`.
4. Cài Agent, chạy với IP Server và kiểm tra Client xuất hiện trong dashboard. Nếu ClientId đã được dùng ở máy khác, cấp lại chứng chỉ với tên khác.

### Lỗi thường gặp

| Hiện tượng | Cách kiểm tra và khắc phục |
| --- | --- |
| Agent báo thiếu certificate | Kiểm tra đủ `ca.pem`, `agent.pem`, `agent.key` trong `C:\PhongMayCerts`, tên file đúng và tài khoản chạy Agent có quyền đọc `agent.key`. |
| TLS handshake thất bại | Kiểm tra CA giống nhau, chứng chỉ chưa hết hạn, giờ hệ thống đúng, EKU phù hợp, URI SAN đúng ClientId và Server certificate có SAN trùng IP đang dùng. Không tắt kiểm tra chứng chỉ. |
| Client không xuất hiện | Kiểm tra Server đang chạy profile `lan`, IP/port `9999` UDP và `8888` TCP được firewall cho phép, cùng mạng hoặc dùng IP trực tiếp với `-ServerIp`. |
| Dashboard không mở được | Dùng HTTPS và đúng IP có trong SAN của `server.pem`. Không dùng `http://` hoặc `localhost` cho phiên LAN. |
| Agent kết nối rồi mất | Kiểm tra `cluster.txt` giống Server, tránh chạy hai Agent cùng ClientId, xem log heartbeat và đảm bảo port TCP không bị chặn. |
| Không khóa được bàn phím hoặc chuột | Tính năng native hiện dành cho Windows, cần phiên người dùng tương tác và quyền phù hợp. macOS/Linux hiện không có adapter tương đương đầy đủ. |
| Ảnh màn hình là ảnh mô phỏng | Kiểm tra `PHONGMAY_ALLOW_OS_CAPTURE=true`, quyền chụp màn hình của hệ điều hành và Agent đang chạy ở chế độ máy thật, không phải simulator. |

Các kiểm tra an toàn và giới hạn môi trường được ghi trong [hướng dẫn chạy và test Windows](docs/04-ban-giao/06-huong-dan-chay-va-test-windows.md) và [runbook lỗi LAN](docs/04-ban-giao/10-demo-mang-rieng-tailscale.md).

## 7. Sử dụng AI trong quá trình thực hiện

Nhóm xác định bài toán, phạm vi và tiêu chí nghiệm thu. AI, trong đó có Codex, tham gia phân tích mã nguồn, đề xuất giải pháp, viết và sửa một phần mã, tạo kiểm thử, thiết lập quy trình phát hành và soạn tài liệu. Nhóm chịu trách nhiệm lựa chọn giải pháp, kiểm chứng kết quả và giải thích mã khi bảo vệ.

**Quy trình sử dụng.** Nhóm mô tả yêu cầu và môi trường chạy, yêu cầu AI phân tích mã liên quan, xem xét thay đổi rồi đối chiếu kết quả build và kiểm thử với yêu cầu ban đầu. Các nội dung cần thử trên máy thật được ghi riêng.

**Một số yêu cầu tiêu biểu đã rút gọn từ quá trình làm việc**

- “Tách riêng gói Agent để máy client tải nhanh và không phải cài toàn bộ dự án.”
- “Dùng tài khoản và repo hiện tại để phát hành Agent qua GitHub Releases, cho phép cài từ một dòng lệnh.”
- “Đối chiếu mã nguồn để giải thích luồng UDP, TCP và thư viện điều khiển trên Windows, Linux, macOS. Minh họa những luồng khó bằng ví dụ.”
