# MiNa-Tube

Xem YouTube trên Windows và Linux Mint, bản portable. Tác giả: TACOMPUTER (Bố Mi Na).

| | Windows | Linux Mint |
|---|---|---|
| Nhân | Microsoft Edge WebView2 (thư mục `windows/`) | Firefox ESR đi kèm (mã Go) |
| Chạy | `MiNa-Tube.exe` | `./minatube` (menu: `./tao-shortcut.sh`) |
| Chặn quảng cáo | uBlock Origin Lite (bật sẵn), Adblock Plus | uBlock Origin (bật sẵn), Adblock Plus, AdGuard |
| Dữ liệu | `%LOCALAPPDATA%\MiNa-Tube\WebView2\` | `~/.local/share/MiNa-Tube/` |

## Dùng
- **Guest**: YouTube giao diện máy tính, đóng là xoá.
- **QR 1 lần**: giao diện TV, quét QR bằng điện thoại, đóng là xoá.
- **Đăng nhập / Thêm tài khoản**: lưu vĩnh viễn, mỗi tài khoản một thư mục. Windows chọn đăng nhập Google (giao diện máy tính, nên dùng) hoặc quét QR (giao diện TV).
- Thanh Back / Refresh / Home; Home = trang chủ YouTube, đóng cửa sổ để về màn "Ai đang xem?".
- Nút giao diện: Tự động / Sáng / Tối (giao diện TV luôn tối).
- Bỏ qua đoạn tài trợ và tự quảng cáo theo dữ liệu [SponsorBlock](https://sponsor.ajay.app) (CC BY-NC-SA 4.0); bật/tắt trong Add-on. Đoạn chưa ai đánh dấu thì không bỏ được.
- Cuối màn "Ai đang xem?" có đường dẫn thư mục dữ liệu tài khoản, bấm để mở.
- Đổi sáng/tối khi đang xem sẽ mở lại trang YouTube (video tiếp tục từ chỗ đang xem).

Lỗi không mở được: xem `launcher.log` trong thư mục dữ liệu.

## Build
Push lên `main`: GitHub Actions build cả hai bản, chạy thử bản Windows và đăng pre-release.
