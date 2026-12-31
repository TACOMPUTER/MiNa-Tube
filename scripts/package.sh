#!/usr/bin/env bash
# Đóng gói bản Linux Mint portable vào dist/. Cần: go, curl, jq. (Windows: thư mục windows/)
set -euo pipefail
cd "$(dirname "$0")/.."
VER=$(cat VERSION)
DATE=$(TZ=Asia/Saigon date +%d/%m/%Y)
LD="-s -w -X main.version=$VER -X main.buildDate=$DATE"
rm -rf dist build && mkdir -p dist build/linux/MiNa-Tube build/addons

# Add-on lấy thẳng từ addons.mozilla.org, kiểm tra sha256
for slug in ublock-origin adblock-plus adguard-adblocker; do
  meta=$(curl -fsSL "https://addons.mozilla.org/api/v5/addons/addon/$slug/")
  curl -fsSL -o "build/addons/$slug.xpi" "$(jq -r .current_version.file.url <<<"$meta")"
  echo "$(jq -r .current_version.file.hash <<<"$meta" | cut -d: -f2)  build/addons/$slug.xpi" | sha256sum -c
done

curl -fsSL -o build/ff-linux.tar "https://download.mozilla.org/?product=firefox-esr-latest-ssl&lang=vi&os=linux64"
tar -xf build/ff-linux.tar -C build/linux/MiNa-Tube

d=build/linux/MiNa-Tube
CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go build -ldflags "$LD" -o "$d/minatube" .
cp -r build/addons "$d/addons"
mkdir -p "$d/firefox/distribution"
cp scripts/policies.json "$d/firefox/distribution/"
cp web/icon.png scripts/tao-shortcut.sh "$d/"
chmod +x "$d/minatube" "$d/tao-shortcut.sh"

tar -czf "dist/MiNa-Tube-$VER-linux-x64.tar.gz" -C build/linux MiNa-Tube
ls -lh dist
