// MiNa-Tube: launcher portable cho YouTube, chạy trên Firefox ESR đi kèm.
package main

import (
	"crypto/rand"
	"embed"
	"encoding/hex"
	"encoding/json"
	"io/fs"
	"log"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
)

//go:embed web bridge
var assets embed.FS

var (
	version   = "v7"
	buildDate = "dev" // dd/mm/yyyy, gán lúc build
)

const listenAddr = "127.0.0.1:47651"

type app struct {
	store   *store
	addons  *addonManager
	token   string
	pending chan string // "guest", "once", "add" hoặc ID tài khoản
	viewing string      // ID tài khoản đang mở (rỗng nếu khách / 1 lần)
}

func dataDir() string {
	if d := os.Getenv("MINATUBE_DATA"); d != "" {
		return d
	}
	if runtime.GOOS == "windows" {
		return filepath.Join(os.Getenv("LOCALAPPDATA"), "MiNa-Tube")
	}
	if d := os.Getenv("XDG_DATA_HOME"); d != "" {
		return filepath.Join(d, "MiNa-Tube")
	}
	home, _ := os.UserHomeDir()
	return filepath.Join(home, ".local", "share", "MiNa-Tube")
}

func appDir() string {
	exe, err := os.Executable()
	if err != nil {
		return "."
	}
	return filepath.Dir(exe)
}

func firefoxPath() string {
	if p := os.Getenv("MINATUBE_FIREFOX"); p != "" {
		return p
	}
	name := "firefox"
	if runtime.GOOS == "windows" {
		name = "firefox.exe"
	}
	return filepath.Join(appDir(), "firefox", name)
}

func startFirefox(profile, url string) (*exec.Cmd, error) {
	args := []string{"-no-remote", "-new-instance", "-profile", profile}
	if runtime.GOOS == "windows" {
		args = append(args, "-wait-for-browser")
	}
	cmd := exec.Command(firefoxPath(), append(args, url)...)
	return cmd, cmd.Start()
}

func main() {
	dir := dataDir()
	if err := os.MkdirAll(dir, 0o700); err != nil {
		log.Fatal(err)
	}
	if f, err := os.OpenFile(filepath.Join(dir, "launcher.log"), os.O_CREATE|os.O_WRONLY|os.O_TRUNC, 0o600); err == nil {
		log.SetOutput(f)
	}
	// Cổng cố định: vừa phục vụ giao diện, vừa chặn mở 2 lần.
	l, err := net.Listen("tcp", listenAddr)
	if err != nil {
		log.Fatal("MiNa-Tube đang chạy hoặc cổng bị chiếm: ", err)
	}
	if _, err := os.Stat(firefoxPath()); err != nil {
		log.Fatal("không tìm thấy Firefox: ", firefoxPath())
	}
	cleanTemp(dir) // dọn phiên khách còn sót nếu lần trước bị tắt ngang

	b := make([]byte, 16)
	rand.Read(b)
	a := &app{store: openStore(dir), token: hex.EncodeToString(b), pending: make(chan string, 1)}
	a.addons = newAddonManager(dir, filepath.Join(appDir(), "addons"), a.store)
	if a.store.settings().AutoUpdate {
		go a.addons.updateAll()
	}
	go func() { log.Fatal(http.Serve(l, a.routes())) }()
	a.run(dir)
}

// run: trang chủ -> (chọn hồ sơ, trang chủ đóng) -> xem YouTube -> (đóng) -> trang chủ.
func (a *app) run(dir string) {
	homeDir := filepath.Join(dir, "Home")
	for {
		if err := prepareProfile(homeDir, profileHome, nil); err != nil {
			log.Fatal(err)
		}
		saved := filepath.Join(dir, "window-home.json")
		if err := restoreWindow(saved, homeDir); err != nil {
			log.Print(err)
		}
		home, err := startFirefox(homeDir, "http://"+listenAddr+"/#"+a.token)
		if err != nil {
			log.Fatal(err)
		}
		home.Wait()
		rememberWindow(homeDir, saved)
		select {
		case id := <-a.pending:
			a.view(dir, id)
		default:
			return // người dùng đóng trang chủ
		}
	}
}

func (a *app) view(dir, id string) {
	a.addons.mu.Lock() // không thay file add-on giữa lúc đang chép vào hồ sơ
	profile, url, temp, err := a.prepareView(dir, id)
	a.addons.mu.Unlock()
	if err != nil {
		log.Print(err)
		return
	}
	if temp {
		defer removeAll(profile)
	}
	defer func() { a.viewing = "" }()
	saved := filepath.Join(dir, "window-view.json")
	if err := restoreWindow(saved, profile); err != nil {
		log.Print(err)
	}
	cmd, err := startFirefox(profile, url)
	if err != nil {
		log.Print(err)
		return
	}
	cmd.Wait()
	rememberWindow(profile, saved)
}

func (a *app) prepareView(dir, id string) (profile, url string, temp bool, err error) {
	kind := profileTV
	url = "https://www.youtube.com/tv"
	switch id {
	case "guest":
		url, kind, temp = "https://www.youtube.com/", profileDesktop, true
	case "once":
		temp = true
	default:
		if id == "add" {
			if id, err = a.store.addAccount(); err != nil {
				return
			}
		}
		a.viewing = id
		profile = a.store.profileDir(id)
	}
	if temp {
		root := filepath.Join(dir, "Temp")
		if err = os.MkdirAll(root, 0o700); err != nil {
			return
		}
		if profile, err = os.MkdirTemp(root, "s-"); err != nil {
			return
		}
	}
	err = prepareProfile(profile, kind, a.addons)
	return
}

func cleanTemp(dir string) { removeAll(filepath.Join(dir, "Temp")) }

func (a *app) routes() http.Handler {
	mux := http.NewServeMux()
	web, _ := fs.Sub(assets, "web")
	mux.Handle("/", http.FileServer(http.FS(web)))

	api := func(path string, h func(r *http.Request, body map[string]string) (any, error)) {
		mux.HandleFunc(path, func(w http.ResponseWriter, r *http.Request) {
			if r.Header.Get("X-Token") != a.token {
				http.Error(w, "forbidden", http.StatusForbidden)
				return
			}
			body := map[string]string{}
			if r.Method == http.MethodPost {
				json.NewDecoder(http.MaxBytesReader(w, r.Body, 1<<16)).Decode(&body)
			}
			res, err := h(r, body)
			if err != nil {
				http.Error(w, err.Error(), http.StatusBadRequest)
				return
			}
			w.Header().Set("Content-Type", "application/json")
			json.NewEncoder(w).Encode(res)
		})
	}
	api("/api/state", func(*http.Request, map[string]string) (any, error) {
		return map[string]any{
			"accounts": a.store.accounts(), "settings": a.store.settings(),
			"addons": a.addons.list(), "dataPath": filepath.Join(a.store.dir, "Profiles"), "version": version, "buildDate": buildDate,
		}, nil
	})
	api("/api/open", func(_ *http.Request, b map[string]string) (any, error) {
		id := b["id"]
		if id != "guest" && id != "once" && id != "add" && !a.store.has(id) {
			return nil, errUnknown
		}
		select {
		case a.pending <- id:
		default:
		}
		return true, nil
	})
	api("/api/rename", func(_ *http.Request, b map[string]string) (any, error) {
		return true, a.store.rename(b["id"], b["name"], true)
	})
	api("/api/delete", func(_ *http.Request, b map[string]string) (any, error) {
		return true, a.store.remove(b["id"])
	})
	api("/api/addon", func(_ *http.Request, b map[string]string) (any, error) {
		return true, a.store.setAddon(b["id"], b["enabled"] == "true")
	})
	api("/api/autoupdate", func(_ *http.Request, b map[string]string) (any, error) {
		return true, a.store.setAutoUpdate(b["enabled"] == "true")
	})
	api("/api/theme", func(_ *http.Request, b map[string]string) (any, error) {
		return true, a.store.setTheme(b["theme"])
	})
	api("/api/sponsor", func(_ *http.Request, b map[string]string) (any, error) {
		return true, a.store.setSkipSponsor(b["enabled"] == "true")
	})
	api("/api/openfolder", func(*http.Request, map[string]string) (any, error) {
		dir := filepath.Join(a.store.dir, "Profiles") // không nhận đường dẫn từ trang
		if err := os.MkdirAll(dir, 0o700); err != nil {
			return nil, err
		}
		opener := "xdg-open"
		if runtime.GOOS == "windows" {
			opener = "explorer"
		}
		cmd := exec.Command(opener, dir)
		if err := cmd.Start(); err != nil {
			return nil, err
		}
		go cmd.Wait()
		return true, nil
	})
	api("/api/update", func(*http.Request, map[string]string) (any, error) {
		return true, a.addons.updateAll()
	})

	// Cầu nối từ tiện ích trong Firefox. Trang web thường không giả được Origin này.
	mux.HandleFunc("/bridge/name", func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodPost || !strings.HasPrefix(r.Header.Get("Origin"), "moz-extension://") {
			http.Error(w, "forbidden", http.StatusForbidden)
			return
		}
		var body struct{ Name, Avatar string }
		json.NewDecoder(http.MaxBytesReader(w, r.Body, 1<<16)).Decode(&body)
		if a.viewing != "" {
			id := a.viewing
			a.store.rename(id, body.Name, false)
			if image := downloadAvatar(body.Avatar); image != "" {
				a.store.setAvatar(id, image)
			}
		}
	})

	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Host != listenAddr { // chống DNS rebinding
			http.Error(w, "forbidden", http.StatusForbidden)
			return
		}
		w.Header().Set("Cache-Control", "no-store")
		mux.ServeHTTP(w, r)
	})
}
