# WinTuner — Công cụ tối ưu CPU, GPU & DNS (Windows 10/11)

**WinTuner** là một tiện ích Windows gọn nhẹ, mã nguồn mở, tự động nhận diện phần cứng (CPU Intel/AMD, GPU NVIDIA, card mạng Wi-Fi/LAN/USB) giúp kiểm soát nhiệt độ, Undervolt/OC GPU và chuyển nhanh DNS 1-click.

> Không cần cài đặt, không chạy nền chiếm RAM (trừ MSI Afterburner khi bật Undervolt GPU), mã nguồn duy nhất 1 file C# dễ kiểm tra và tự build bằng công cụ có sẵn của Windows.

---

## Tính năng chính

### 1. Chế độ nhanh 1-Click (Cả máy)
- **Chơi Game Mát:** Giới hạn CPU về xung gốc (tắt Turbo Boost giảm nhiệt mạnh) + bật GPU Undervolt Profile cân bằng (`P3`).
- **Office & Pin:** Hạ xung CPU nhẹ (~80%) + tự đóng MSI Afterburner để GPU rời ngủ hoàn toàn khi làm văn phòng.
- **Mặc định hãng:** Trả CPU về Full Turbo mặc định + đóng MSI Afterburner.

### 2. Tinh chỉnh CPU (Intel & AMD — Windows 10/11)
- Tự nhận diện tên CPU và xung gốc thực tế để tính mức xung hiển thị.
- 4 chế độ nhanh (**Siêu mát**, **Mát & Game**, **Cân bằng mát**, **Mặc định hãng**) + mục **Tinh chỉnh CPU nâng cao** (giới hạn % xung, Turbo Boost Mode 0–4, Power Overlay Windows, áp dụng cả khi dùng pin).
- Tích hợp nút **Test tải CPU 2s** để kiểm tra xung đỉnh thực tế ngay lập tức.

### 3. GPU Undervolt & Overclock tự động (Card NVIDIA qua MSI Afterburner)
- Tự động tìm MSI Afterburner và đọc bảng đường cong điện áp/xung gốc (`[Defaults] VFCurve`) của **chính chiếc GPU trên máy bạn**.
- **Tự sinh 5 Profile mặc định an toàn** (`P1` Cực mát → `P5` Hiệu năng, offset bảo thủ `+120 MHz` phù hợp đa số máy).
- **Bảng Chỉnh tay UV / OC:**
  - Chọn chính xác từng nấc điện áp phần cứng (`mV`), xung Core (`MHz`) và VRAM (`+MHz`).
  - Tự tính độ lệch OC so với xung gốc tại mức `mV` đó kèm cảnh báo màu an toàn.
  - Tự tạo file backup `*.wintuner_orig.bak` trước khi ghi và luôn giữ nguyên 5 Profile mặc định khi bạn thử nghiệm chỉnh tay.
- **Cảnh báo thông minh:**
  - Tự báo nếu máy **chưa cài MSI Afterburner** (kèm nút tải trang chủ, nút **Chọn file `.exe` thủ công** cho bản Portable/thư mục lạ, và nút kiểm tra lại).
  - Tự báo nếu Afterburner chưa xuất bảng `VFCurve` gốc (hướng dẫn mở Afterburner → `Ctrl+F` → kéo nhẹ 1 chấm → `Apply (✓)` → `Lưu (💾)` vào ô số 1).
  - Tự vô hiệu hóa gọn gàng nếu máy không có GPU NVIDIA (CPU & DNS vẫn dùng bình thường).

### 4. Mạng & DNS 1-Click (Wi-Fi · Ethernet · USB Điện thoại)
- **Chọn nhanh 5 máy chủ DNS (kèm IPv4 + IPv6 + DoH trên Windows 11):**
  - **AdGuard (`94.140.14.140` — Khuyên dùng cho Steam ★)**
  - **AdGuard Chặn quảng cáo (`94.140.14.14`)**
  - **Cloudflare (`1.1.1.1`)**, **Google (`8.8.8.8`)**, **OpenDNS (`208.67.222.222`)**
- Áp dụng đồng thời cho Wi-Fi, mạng dây LAN và chia sẻ mạng USB từ điện thoại, tự động nhận diện DNS hiện tại.
- **Mặc định ISP:** Trả về DHCP tự động 1-click khi cần đăng nhập Wi-Fi công cộng / khách sạn.

---

## Yêu cầu hệ thống
- **Windows 10 / Windows 11 (64-bit)** (chạy quyền Administrator để chỉnh Power Plan, DNS và file cấu hình Afterburner).
- **MSI Afterburner** *(tùy chọn — chỉ cần nếu muốn dùng tính năng Undervolt/OC GPU NVIDIA)*. Tải tại: https://www.msi.com/Landing/afterburner/graphics-cards

---

## Cách tự build từ mã nguồn (không cần Visual Studio)
Mọi máy Windows 10/11 đều có sẵn trình biên dịch `.NET Framework 4.x` (`csc.exe`):
1. Tải toàn bộ mã nguồn về máy.
2. Chạy file **`build.bat`** → file **`WinTuner.exe`** sẽ được tạo ngay trong cùng thư mục.

---

## Lưu ý an toàn & Miễn trừ trách nhiệm
- Khi tải file `.exe` chưa có chữ ký số từ Internet, Windows SmartScreen có thể hiện cảnh báo. Bạn nên kiểm tra trực tiếp mã nguồn [WinTuner.cs](WinTuner.cs) và tự chạy `build.bat` để yên tâm 100%.
- Mỗi GPU có chất lượng silicon khác nhau (silicon lottery). Nếu chỉnh tay OC quá cao gây văng game, chỉ cần đóng MSI Afterburner (bấm **Tắt / Ngủ GPU**) hoặc khởi động lại máy là GPU trở về mặc định hoàn toàn.
- Công cụ được cung cấp theo giấy phép **MIT** — người dùng tự chịu trách nhiệm khi tinh chỉnh phần cứng của mình.
