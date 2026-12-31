package main

import (
	"archive/zip"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"
)

type addon struct{ ID, Slug, Name string }

// Danh sách cố định, chỉ gồm trình chặn quảng cáo.
var catalog = []addon{
	{"uBlock0@raymondhill.net", "ublock-origin", "uBlock Origin"},
	{"{d10d0bf8-f5b5-c8b4-a8b2-2b9879e08c5d}", "adblock-plus", "Adblock Plus"},
	{"adguardadblocker@adguard.com", "adguard-adblocker", "AdGuard"},
}

var amoAPI = "https://addons.mozilla.org/api/v5/addons/addon/"

type addonManager struct {
	mu       sync.Mutex // bảo vệ việc thay / chép file .xpi
	updating sync.Mutex
	dir      string
	store    *store
}

type addonInfo struct {
	ID      string `json:"id"`
	Name    string `json:"name"`
	Version string `json:"version"`
	Enabled bool   `json:"enabled"`
}

// newAddonManager chép các .xpi đi kèm bản portable sang thư mục dữ liệu (lần đầu chạy).
func newAddonManager(data, bundled string, s *store) *addonManager {
	m := &addonManager{dir: filepath.Join(data, "Addons"), store: s}
	os.MkdirAll(m.dir, 0o700)
	for _, a := range catalog {
		if _, err := os.Stat(m.path(a)); err != nil {
			if err := copyFile(filepath.Join(bundled, a.Slug+".xpi"), m.path(a)); err != nil {
				log.Print("thiếu add-on đi kèm: ", err)
			}
		}
	}
	return m
}

func (m *addonManager) path(a addon) string { return filepath.Join(m.dir, a.Slug+".xpi") }

func xpiVersion(path string) string {
	z, err := zip.OpenReader(path)
	if err != nil {
		return ""
	}
	defer z.Close()
	f, err := z.Open("manifest.json")
	if err != nil {
		return ""
	}
	defer f.Close()
	var man struct{ Version string }
	json.NewDecoder(f).Decode(&man)
	return man.Version
}

func (m *addonManager) list() []addonInfo {
	on := m.store.settings().Addons
	var out []addonInfo
	for _, a := range catalog {
		out = append(out, addonInfo{a.ID, a.Name, xpiVersion(m.path(a)), on[a.ID]})
	}
	return out
}

func (m *addonManager) updateAll() error {
	m.updating.Lock()
	defer m.updating.Unlock()
	var errs []error
	for _, a := range catalog {
		if err := m.update(a); err != nil {
			log.Print(a.Name, ": ", err)
			errs = append(errs, fmt.Errorf("%s: %w", a.Name, err))
		}
	}
	return errors.Join(errs...)
}

var httpClient = &http.Client{Timeout: 60 * time.Second}

func get(url string) (io.ReadCloser, error) {
	res, err := httpClient.Get(url)
	if err != nil {
		return nil, err
	}
	if res.StatusCode != http.StatusOK {
		res.Body.Close()
		return nil, fmt.Errorf("HTTP %d", res.StatusCode)
	}
	return res.Body, nil
}

func (m *addonManager) update(a addon) error {
	body, err := get(amoAPI + a.Slug + "/")
	if err != nil {
		return err
	}
	var info struct {
		CurrentVersion struct {
			Version string
			File    struct{ URL, Hash string }
		} `json:"current_version"`
	}
	err = json.NewDecoder(body).Decode(&info)
	body.Close()
	if err != nil {
		return err
	}
	cur := info.CurrentVersion
	if cur.Version == "" || cur.Version == xpiVersion(m.path(a)) {
		return nil
	}
	dl, err := get(cur.File.URL)
	if err != nil {
		return err
	}
	defer dl.Close()
	tmp, err := os.CreateTemp(m.dir, "dl-*")
	if err != nil {
		return err
	}
	defer os.Remove(tmp.Name())
	h := sha256.New()
	_, err = io.Copy(io.MultiWriter(tmp, h), io.LimitReader(dl, 100<<20))
	tmp.Close()
	if err != nil {
		return err
	}
	if want := strings.TrimPrefix(cur.File.Hash, "sha256:"); want != hex.EncodeToString(h.Sum(nil)) {
		return errors.New("sai mã kiểm tra, bỏ qua bản tải")
	}
	m.mu.Lock()
	defer m.mu.Unlock()
	return os.Rename(tmp.Name(), m.path(a))
}

func copyFile(src, dst string) error {
	in, err := os.Open(src)
	if err != nil {
		return err
	}
	defer in.Close()
	out, err := os.Create(dst)
	if err != nil {
		return err
	}
	_, err = io.Copy(out, in)
	if cerr := out.Close(); err == nil {
		err = cerr
	}
	return err
}
