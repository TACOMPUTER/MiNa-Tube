# MiNa-Tube

Xem YouTube trên Windows và Linux Mint, bản portable, chạy trên Firefox ESR đi kèm.
Tác giả: TACOMPUTER (Bố Mi Na).

## Dùng
- Tải ở mục **Releases** (pre-release). Windows: giải nén, chạy `MiNa-Tube.exe`. Mint: giải nén, chạy `./minatube` (menu: `./tao-shortcut.sh`).
- **Guest**: YouTube giao diện máy tính, đóng là xoá.
- **QR 1 lần**: YouTube giao diện TV, quét QR bằng điện thoại, đóng là xoá.
- **Đăng nhập QR / Thêm tài khoản**: lưu vĩnh viễn, mỗi tài khoản một thư mục.
- Trong trang xem: rê chuột để hiện Back / Refresh / Home (Home = trang chủ YouTube; đóng cửa sổ để về màn "Ai đang xem?").
- Giao diện TV: lăn chuột để lên/xuống, Shift + lăn để sang ngang; tự co theo cửa sổ.
- Cửa sổ mở dạng thường và nhớ kích thước lần trước (F11 để toàn màn hình).
- Add-on: uBlock Origin (bật sẵn), Adblock Plus, AdGuard.

## Dữ liệu
- Windows: `%LOCALAPPDATA%\MiNa-Tube\`
- Mint: `~/.local/share/MiNa-Tube/`

Lỗi không mở được: xem `launcher.log` trong thư mục dữ liệu.

## Build
`./scripts/package.sh` (hoặc để GitHub Actions tự build khi push lên `main`).
