#!/usr/bin/env bash
# Thêm MiNa-Tube vào menu Linux Mint. Chạy lại nếu bạn chuyển thư mục.
set -e
DIR="$(cd "$(dirname "$0")" && pwd)"
mkdir -p ~/.local/share/applications
cat > ~/.local/share/applications/mina-tube.desktop <<END
[Desktop Entry]
Type=Application
Name=MiNa-Tube
Exec="$DIR/minatube"
Icon=$DIR/icon.png
Categories=AudioVideo;Video;
Terminal=false
END
echo "Đã tạo lối tắt MiNa-Tube trong menu."
