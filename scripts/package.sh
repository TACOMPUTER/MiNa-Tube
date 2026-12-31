#!/usr/bin/env bash
# Đóng gói 2 bản portable vào dist/. Cần: go, curl, jq, 7z, zip.
set -euo pipefail
cd "$(dirname "$0")/.."
VER=$(cat VERSION)
DATE=$(TZ=Asia/Saigon date +%d/%m/%Y)
LD="-s -w -X main.version=$VER -X main.buildDate=$DATE"
rm -rf dist build && mkdir -p dist build/win/MiNa-Tube build/linux/MiNa-Tube build/addons

# Add-on lấy thẳng từ addons.mozilla.org, kiểm tra sha256
for slug in ublock-origin adblock-plus adguard-adblocker; do
  meta=$(curl -fsSL "https://addons.mozilla.org/api/v5/addons/addon/$slug/")
  curl -fsSL -o "build/addons/$slug.xpi" "$(jq -r .current_version.file.url <<<"$meta")"
  echo "$(jq -r .current_version.file.hash <<<"$meta" | cut -d: -f2)  build/addons/$slug.xpi" | sha256sum -c
done

FF="https://download.mozilla.org/?product=firefox-esr-latest-ssl&lang=vi"
curl -fsSL -o build/ff-win.exe "$FF&os=win64"
curl -fsSL -o build/ff-linux.tar "$FF&os=linux64"
7z x -y -obuild/ffwin build/ff-win.exe >/dev/null
mv build/ffwin/core build/win/MiNa-Tube/firefox
tar -xf build/ff-linux.tar -C build/linux/MiNa-Tube

go run github.com/akavel/rsrc@v0.10.2 -ico assets/icon.ico -arch amd64 -o rsrc_windows_amd64.syso
CGO_ENABLED=0 GOOS=windows GOARCH=amd64 go build -ldflags "$LD -H=windowsgui" -o build/win/MiNa-Tube/MiNa-Tube.exe .
CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go build -ldflags "$LD" -o build/linux/MiNa-Tube/minatube .

for d in build/win/MiNa-Tube build/linux/MiNa-Tube; do
  cp -r build/addons "$d/addons"
  mkdir -p "$d/firefox/distribution"
  cp scripts/policies.json "$d/firefox/distribution/"
done
cp web/icon.png scripts/tao-shortcut.sh build/linux/MiNa-Tube/
chmod +x build/linux/MiNa-Tube/{minatube,tao-shortcut.sh}

(cd build/win && zip -qr9 "../../dist/MiNa-Tube-$VER-windows-x64.zip" MiNa-Tube)
tar -czf "dist/MiNa-Tube-$VER-linux-x64.tar.gz" -C build/linux MiNa-Tube
ls -lh dist
