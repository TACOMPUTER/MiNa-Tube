package main

import (
	"encoding/base64"
	"io"
	"net/http"
	"net/url"
	"strings"
	"time"
)

// downloadAvatar tải ảnh kênh thành data: URL; chỉ nhận địa chỉ ảnh của Google.
func downloadAvatar(address string) string {
	if strings.HasPrefix(address, "//") {
		address = "https:" + address
	}
	u, err := url.Parse(address)
	if err != nil || u.Scheme != "https" ||
		!(strings.HasSuffix(u.Hostname(), ".ggpht.com") || strings.HasSuffix(u.Hostname(), ".googleusercontent.com")) {
		return ""
	}
	res, err := (&http.Client{Timeout: 10 * time.Second}).Get(u.String())
	if err != nil {
		return ""
	}
	defer res.Body.Close()
	kind := res.Header.Get("Content-Type")
	b, err := io.ReadAll(io.LimitReader(res.Body, 500_000))
	if err != nil || res.StatusCode != http.StatusOK || !strings.HasPrefix(kind, "image/") {
		return ""
	}
	return "data:" + kind + ";base64," + base64.StdEncoding.EncodeToString(b)
}
