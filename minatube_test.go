package main

import (
	"archive/zip"
	"bytes"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"os/exec"
	"path/filepath"
	"testing"
	"time"
)

func fakeXPI(version string) []byte {
	var b bytes.Buffer
	z := zip.NewWriter(&b)
	w, _ := z.Create("manifest.json")
	fmt.Fprintf(w, `{"version":%q}`, version)
	z.Close()
	return b.Bytes()
}

func TestAddonUpdateChecksHash(t *testing.T) {
	data := fakeXPI("2.0")
	hash := fmt.Sprintf("sha256:%x", sha256.Sum256(data))
	var srv *httptest.Server
	srv = httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/dl" {
			w.Write(data)
			return
		}
		json.NewEncoder(w).Encode(map[string]any{"current_version": map[string]any{
			"version": "2.0", "file": map[string]string{"url": srv.URL + "/dl", "hash": hash},
		}})
	}))
	defer srv.Close()
	amoAPI = srv.URL + "/"

	m := newAddonManager(t.TempDir(), t.TempDir(), openStore(t.TempDir()))
	good := hash
	hash = "sha256:00"
	if m.update(catalog[0]) == nil || xpiVersion(m.path(catalog[0])) != "" {
		t.Fatal("bản sai mã kiểm tra không được cài")
	}
	hash = good
	if err := m.update(catalog[0]); err != nil {
		t.Fatal(err)
	}
	if v := xpiVersion(m.path(catalog[0])); v != "2.0" {
		t.Fatal("phiên bản:", v)
	}
}

func TestAccounts(t *testing.T) {
	dir := t.TempDir()
	s := openStore(dir)
	a, _ := s.addAccount()
	b, _ := s.addAccount()
	if a != "Tài khoản 1" || b != "Tài khoản 2" {
		t.Fatal(a, b)
	}
	s.rename(a, "Tên tôi đặt", true)
	s.rename(a, "Tên YouTube", false)
	if n := openStore(dir).accounts()[0].Name; n != "Tên tôi đặt" {
		t.Fatal("tên đặt tay bị ghi đè:", n)
	}
	if s.remove("../..") == nil {
		t.Fatal("không được xoá đường dẫn lạ")
	}
	if err := s.remove(a); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(s.profileDir(a)); !os.IsNotExist(err) {
		t.Fatal("thư mục tài khoản chưa xoá")
	}
}

// Chạy Firefox thật: tiện ích cầu nối (chưa ký) phải còn nguyên sau khi khởi động.
func TestFirefoxKeepsBridge(t *testing.T) {
	ff := os.Getenv("MINATUBE_FIREFOX")
	if ff == "" {
		t.Skip("đặt MINATUBE_FIREFOX để chạy")
	}
	dir := t.TempDir()
	m := newAddonManager(t.TempDir(), t.TempDir(), openStore(t.TempDir()))
	if err := prepareProfile(dir, profileTV, m); err != nil {
		t.Fatal(err)
	}
	cmd := exec.Command(ff, "--headless", "-no-remote", "-profile", dir, "about:blank")
	if err := cmd.Start(); err != nil {
		t.Fatal(err)
	}
	time.Sleep(20 * time.Second)
	cmd.Process.Kill()
	cmd.Wait()
	b, err := os.ReadFile(filepath.Join(dir, "extensions.json"))
	if err != nil {
		t.Fatal(err)
	}
	var db struct {
		Addons []struct {
			ID     string
			Active bool
		}
	}
	json.Unmarshal(b, &db)
	for _, a := range db.Addons {
		if a.ID == bridgeID && a.Active {
			return
		}
	}
	t.Fatal("Firefox không nạp tiện ích cầu nối (nút Back/Refresh/Home sẽ mất)")
}
