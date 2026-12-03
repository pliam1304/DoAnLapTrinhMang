---
title: Nhật Ký Làm Việc Cá Nhân — Cao Khôi Nguyên
---

# Nhật Ký Quá Trình Làm Việc — Cao Khôi Nguyên (`Nguyen06-CSE`)

Không gian lưu trữ toàn bộ quá trình nghiên cứu, lập trình, thử nghiệm, xử lý lỗi và đo đạc dữ liệu của **Cao Khôi Nguyên** trong đồ án môn học **Lập Trình Mạng — Hệ thống Nega**.

* **Kho lưu trữ chính:** [DoAnLapTrinhMang](https://github.com/pliam1304/DoAnLapTrinhMang)
* **Tài khoản Git:** `Nguyen06-CSE`
* **Phạm vi hệ thống liên quan:** `Nega.Common`, `Nega.Server`, `Nega.Agent`, `Nega.Tests`, `website/` (Docusaurus)

---

## 1. Bản Đồ Cấu Trúc Thư Mục

| Thư Mục / Tệp | Mục Đích Sử Dụng | Tệp Chính |
|---|---|---|
| `01-tien-trinh/` | Theo dõi kế hoạch, mốc tiến độ (milestone) và nhật ký theo ngày/phiên làm việc | [ke-hoach-va-tien-do.md](./01-tien-trinh/ke-hoach-va-tien-do.md) · [nhat-ky-lam-viec.md](./01-tien-trinh/nhat-ky-lam-viec.md) |
| `02-y-tuong/` | Ghi lại ý tưởng mới, cải tiến kiến trúc/UI, phân tích ưu nhược điểm trước khi code | [danh-sach-y-tuong.md](./02-y-tuong/danh-sach-y-tuong.md) |
| `03-loi-va-khac-phuc/` | Ghi nhận lỗi gặp phải, phân tích nguyên nhân gốc rễ (RCA) và cách khắc phục | [nhat-ky-loi.md](./03-loi-va-khac-phuc/nhat-ky-loi.md) |
| `04-kiem-thu/` | Kế hoạch test, kịch bản kiểm thử thủ công (LAN/UI) và kết quả chạy `dotnet test` | [ke-hoach-va-ket-qua-test.md](./04-kiem-thu/ke-hoach-va-ket-qua-test.md) |
| `05-do-dac-du-lieu/` | Benchmark hiệu năng, đo băng thông, FPS, độ trễ, CPU/RAM và lưu dữ liệu thô | [bao-cao-do-dac.md](./05-do-dac-du-lieu/bao-cao-do-dac.md) · `du-lieu-tho/` |
| `06-minh-chung/` | Lưu ảnh chụp màn hình, capture gói tin, terminal log làm bằng chứng báo cáo | [danh-muc-minh-chung.md](./06-minh-chung/danh-muc-minh-chung.md) · `hinh-anh/` · `logs/` |
| `07-ghi-chu-ky-thuat/` | Tổng hợp lệnh hay dùng, kiến thức mạng/C#/.NET và ghi chú nghiên cứu | [ghi-chu-va-lenh-hay-dung.md](./07-ghi-chu-ky-thuat/ghi-chu-va-lenh-hay-dung.md) |
| `_templates/` | Các mẫu Markdown chuẩn để nhân bản khi cần tách bài ghi chi tiết | `mau-*.md` |

---

## 2. Quy Ước Ghi Chép & Đặt Tên Tệp

1. **Nguyên tắc trung thực dữ liệu:** Chỉ ghi nhận số liệu, kết quả test và lỗi đã thực sự kiểm chứng; ghi rõ ngày giờ, commit hash và môi trường thực thi (OS, .NET SDK, mạng LAN/Wi-Fi).
2. **Khi nào ghi vào file tổng hợp vs tách file riêng:**
   * Các đầu việc ngắn, bug nhỏ, số liệu nhanh: ghi trực tiếp vào file bảng tổng hợp trong từng thư mục.
   * Các hạng mục lớn (ý tưởng kiến trúc lớn, lỗi phức tạp cần nhiều log, đợt benchmark quy mô): nhân bản file từ `_templates/` vào đúng thư mục và đặt tên theo chuẩn `YYYY-MM-DD-mo-ta-ngan.md`, sau đó gắn link vào file tổng hợp.
3. **Quy ước mã định danh (ID) để liên kết chéo giữa các mục:**
   * Tiến trình / Tác vụ: `TASK-01`, `TASK-02`, ...
   * Ý tưởng: `IDEA-01`, `IDEA-02`, ...
   * Lỗi / Sự cố: `BUG-01`, `BUG-02`, ...
   * Đợt kiểm thử: `TEST-01`, `TEST-02`, ...
   * Phiên đo đạc: `BENCH-01`, `BENCH-02`, ...
   * Minh chứng: `EVD-01`, `EVD-02`, ...
4. **Lưu ý tương thích Docusaurus:** Khi viết Markdown trong `docs/`, đặt các ký tự như `<port>`, `<ip>`, `<10ms` trong dấu backtick (`` `...` ``) để tránh trình biên dịch MDX hiểu nhầm thành thẻ JSX.
