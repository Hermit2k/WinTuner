# WinTuner — Công cụ tối ưu CPU, GPU & DNS (Windows 10/11)

[🇬🇧 English](README.md) | 🇻🇳 **Tiếng Việt**

**WinTuner** là tiện ích Windows gọn nhẹ, mã nguồn mở, tự động nhận diện phần cứng (CPU Intel/AMD, GPU NVIDIA, card mạng Wi-Fi/LAN/USB) giúp kiểm soát nhiệt độ, Undervolt/OC GPU qua MSI Afterburner và chuyển nhanh DNS + DoH chỉ bằng 1 click.

- **Không chạy nền tốn RAM:** File `.exe` độc lập (~80 KB), không cài service rác.
- **Giao diện song ngữ (`VI / EN`):** Tự động nhận theo ngôn ngữ Windows lần đầu mở, có nút **`🌐 EN / VI`** góc trên phải để đổi ngôn ngữ ngay lập tức.
- **Minh bạch 100%:** Toàn bộ mã nguồn nằm trong 1 file duy nhất ([WinTuner.cs](WinTuner.cs)), ai cũng có thể tự biên dịch lại bằng `build.bat` (dùng sẵn công cụ của Windows, không cần Visual Studio).

---

## Tính năng chính

### 1. Chế độ nhanh 1-Click (Cả máy)
- **Chơi Game Mát:** Giới hạn CPU về xung gốc (tắt Turbo Boost giảm nhiệt mạnh) + bật GPU Undervolt Profile cân bằng (`P3`).
- **Office & Pin:** Hạ xung CPU nhẹ (~80%) + tự đóng MSI Afterburner để GPU rời ngủ hoàn toàn khi làm văn phòng.
- **Mặc định hãng:** Trả CPU về Full Turbo mặc định + đóng MSI Afterburner.

### 2. Tinh chỉnh CPU (Intel & AMD — Windows 10/11)
- Tự nhận diện tên CPU và xung gốc thực tế để tính mức xung hiển thị.
- 4 chế độ nhanh (**Siêu mát**, **Mát & Game**, **Cân bằng mát**, **Mặc định hãng**) + mục **Tinh chỉnh CPU nâng cao** (giới hạn % xung, Turbo Boost Mode `0–4`, Power Overlay Windows, áp dụng cả khi dùng pin).
- Tích hợp nút **Test tải CPU 2s** đo xung đỉnh thực tế ngay lập tức.

### 3. GPU Undervolt & Overclock tự động (Card NVIDIA qua MSI Afterburner)
- **Tự dò MSI Afterburner 7 lớp:** Đọc tiến trình đang chạy, quét Registry 32/64-bit & Uninstall, đọc shortcut Start Menu/Desktop, quét mọi ổ đĩa (`C:`, `D:`, `E:`...), kèm nút **`📂 Chọn file .exe...`** cho bản Portable hoặc thư mục tùy chỉnh.
- **Đọc bảng đường cong điện áp/xung gốc (`VFCurve`) của chính card trên máy bạn** từ file `VEN_10DE*.cfg` (hỗ trợ cả fallback từ `[Profile1..5]` và `VirtualStore`) → **tự sinh 5 Profile mặc định an toàn** (`P1` Cực mát → `P5` Hiệu năng, offset bảo thủ `+120 MHz`).
- **Bảng Chỉnh tay UV / OC:**
  - Chọn chính xác từng nấc điện áp phần cứng (`mV`), xung Core (`MHz`, bước `15 MHz`) và VRAM (`-500` → `+2000 MHz`).
  - Tự tính độ lệch OC so với xung gốc tại mức `mV` đó kèm cảnh báo màu an toàn.
  - Tự tạo file backup `*.wintuner_orig.bak` trước khi ghi và luôn giữ nguyên 5 Profile mặc định.
- **Cảnh báo thông minh:** Tự báo nếu chưa cài MSI Afterburner, máy không dùng GPU NVIDIA, hoặc Afterburner chưa xuất bảng `VFCurve` gốc (tự đánh thức GPU rời trên laptop Optimus và hướng dẫn khởi tạo 1 lần qua `Ctrl+F`).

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
- **MSI Afterburner** *(tùy chọn — chỉ cần nếu muốn dùng Undervolt/OC GPU NVIDIA)*. Tải tại: https://www.msi.com/Landing/afterburner/graphics-cards
  - *Lưu ý lần đầu nếu tool báo chưa có bảng VF gốc:* Bấm **Mở Afterburner ↗** → bấm **`Ctrl+F`** (Curve Editor) → kéo nhẹ 1 chấm bất kỳ → bấm **Apply (`✓`)** → bấm **Lưu (`💾`)** vào **ô số 1** → bấm **↻ Kiểm tra** trong WinTuner.

---

## Tải về hoặc Tự build từ mã nguồn
- **Tải file chạy sẵn:** Tải `WinTuner.exe` tại trang [Releases](https://github.com/Hermit2k/WinTuner/releases).
- **Tự build (không cần Visual Studio):**
  1. Tải toàn bộ mã nguồn về máy.
  2. Chạy **`build.bat`** → file `WinTuner.exe` sẽ được biên dịch tự động trong ~1 giây.

---

## Lưu ý an toàn & Miễn trừ trách nhiệm
- Khi tải file `.exe` chưa có chữ ký số từ Internet, Windows SmartScreen có thể hiện cảnh báo. Bạn nên kiểm tra trực tiếp [WinTuner.cs](WinTuner.cs) và tự chạy `build.bat` để yên tâm 100%.
- Mỗi GPU có chất lượng silicon khác nhau (silicon lottery). Nếu chỉnh tay OC quá cao gây văng game, chỉ cần bấm **Tắt / Ngủ GPU** (đóng Afterburner) hoặc khởi động lại máy là GPU về zin 100%.
- Phát hành theo giấy phép **MIT** — người dùng tự chịu trách nhiệm khi tinh chỉnh phần cứng.
