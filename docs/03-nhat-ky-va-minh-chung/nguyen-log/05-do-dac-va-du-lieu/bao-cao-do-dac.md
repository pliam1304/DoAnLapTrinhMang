---
title: Báo Cáo Đo Đạc Dữ Liệu & Hiệu Năng
---

# Báo Cáo Đo Đạc Dữ Liệu & Benchmark Hiệu Năng

Không gian lưu trữ toàn bộ số liệu thực nghiệm, phép đo mạng và tài nguyên hệ thống của dự án **Nega**. Mọi kết luận về "nhanh hơn", "nhẹ hơn" hay "ổn định hơn" trong báo cáo đồ án cần có dữ liệu đo thực tế tại đây làm căn cứ.

> Dữ liệu thô (`.csv`, `.json`, log console, file capture Wireshark) lưu trong thư mục [`du-lieu-tho/`](./du-lieu-tho/). Với mỗi chiến dịch đo chi tiết, tạo file theo mẫu [`_templates/mau-do-dac-du-lieu.md`](../_templates/mau-do-dac-du-lieu.md).

---

## 1. Danh Mục Phiên Đo Đạc (Benchmark Runs)

| Mã Phiên | Ngày | Kịch Bản Đo | Số Máy Trạm | Chế Độ Stream | File Dữ Liệu Thô | Tóm Tắt Kết Quả |
|---|---|---|---|---|---|---|
| `BENCH-01` | | *(VD: Đo băng thông & FPS chế độ Grid vs Zoom)* | | | | |

---

## 2. Khung Chỉ Số Trọng Tâm Cần Đo Cho Dự Án Nega

### 2.1. Hiệu Năng Truyền Thông Mạng (Network Metrics)
* **Băng thông (`BandwidthKbps`):** Đo trên 1 Agent và tổng lưu lượng trên Server khi chạy `1`, `5`, `10`, `16` máy ở `grid` (`3 FPS`) vs `zoom` (`10 FPS`).
* **Độ trễ khung hình (`Frame Latency - ms`):** Thời gian từ lúc Agent chụp/dựng ảnh đến khi Server nhận xong gói `0x02 ScreenFrame` (hoặc hiển thị trên Browser).
* **Độ trễ lệnh điều khiển (`Command RTT - ms`):** Thời gian từ lúc bấm `Lock` / `Alert` / `Cancel` trên Dashboard đến khi nhận được `ACK` từ Agent.
* **Tỉ lệ rớt/bỏ qua frame (`Dropped/Conflated Frames`):** Số khung hình được `LatestFrameSlot` ghi đè khi mạng chậm hơn tốc độ chụp.

### 2.2. Hiệu Năng Xử Lý & Tài Nguyên Hệ Thống (Compute Metrics)
* **Thời gian mã hóa JPEG (`SimpleJpegEncoder`):** Thời gian trung bình (ms) và dung lượng file đầu ra (KB) ở các mức kích thước/chất lượng (`480x270 @ 45%` vs `960x540 @ 75%`).
* **CPU & RAM (`Nega.Server` / `Nega.Agent`):** Mức sử dụng CPU (%) và Working Set RAM (MB) theo thời gian chạy liên tục (`5 phút`, `15 phút`, `30 phút`) để kiểm tra rò rỉ bộ nhớ (Memory Leak).
* **Tác động của Polling HTTP (`450 ms`):** Lượng request/s và băng thông HTTP REST API khi mở Dashboard.

---

## 3. Bảng So Sánh Trước / Sau Tối Ưu (Before vs After)

| Chỉ Số Đo | Điều Kiện Thử Nghiệm | Trước Tối Ưu (Baseline) | Sau Tối Ưu | Mức Cải Thiện (%) | Phiên Đo Tham Chiếu |
|---|---|---|---|---|---|
| *(VD: Băng thông 10 máy)* | | | | | |
| *(VD: Độ trễ lệnh Lock)* | | | | | |
| *(VD: CPU Server)* | | | | | |
