package main

import (
	"archive/zip"
	"encoding/json"
	"io/fs"
	"log"
	"os"
	"path/filepath"
	"strings"
)

type profileKind int

const (
	profileHome    profileKind = iota // trang chủ của app
	profileDesktop                    // YouTube giao diện máy tính (khách)
	profileTV                         // YouTube giao diện TV (đăng nhập QR)
)

const tvUserAgent = "Mozilla/5.0 (SMART-TV; Linux; Tizen 6.5) AppleWebKit/537.36 (KHTML, like Gecko) 85.0.4183.93/6.5 TV Safari/537.36"

const bridgeID = "bridge@minatube.tacomputer"

// Ẩn tab, thanh địa chỉ, menu: chỉ còn khung nội dung và thanh tiêu đề hệ thống.
const userChrome = `#navigator-toolbox, #sidebar-box, #sidebar-main, #statuspanel { visibility: collapse !important; }
`

func prepareProfile(dir string, kind profileKind, addons *addonManager) error {
	prefs := map[string]any{
		"toolkit.legacyUserProfileCustomizations.stylesheets":         true,
		"browser.tabs.inTitlebar":                                     0,
		"browser.shell.checkDefaultBrowser":                           false,
		"browser.warnOnQuit":                                          false,
		"browser.warnOnQuitShortcut":                                  false,
		"browser.aboutwelcome.enabled":                                false,
		"trailhead.firstrun.didSeeAboutWelcome":                       true,
		"browser.preonboarding.enabled":                               false,
		"termsofuse.bypassNotification":                               true,
		"browser.startup.homepage_override.mstone":                    "ignore",
		"datareporting.policy.dataSubmissionPolicyBypassNotification": true,
		"datareporting.healthreport.uploadEnabled":                    false,
		"browser.sessionstore.resume_from_crash":                      false,
		"app.update.disabledForTesting":                               true,
		"dom.allow_scripts_to_close_windows":                          true,
		"media.autoplay.default":                                      0,
		"media.ffmpeg.vaapi.enabled":                                  true,
		"signon.rememberSignons":                                      false,
		"extensions.autoDisableScopes":                                0,
		"extensions.startupScanScopes":                                1,
		"xpinstall.signatures.required":                               false, // Firefox ESR mới cho phép
	}
	if addons != nil {
		scheme := map[string]int{"dark": 0, "light": 1}
		if v, ok := scheme[addons.store.settings().Theme]; ok {
			prefs["layout.css.prefers-color-scheme.content-override"] = v
		} else {
			prefs["layout.css.prefers-color-scheme.content-override"] = 2
		}
	}
	if kind == profileTV {
		prefs["general.useragent.override"] = tvUserAgent
	}
	var js strings.Builder
	for k, v := range prefs {
		b, _ := json.Marshal(v)
		js.WriteString(`user_pref("` + k + `", ` + string(b) + ");\n")
	}
	for _, d := range []string{"chrome", "extensions"} {
		if err := os.MkdirAll(filepath.Join(dir, d), 0o700); err != nil {
			return err
		}
	}
	files := map[string]string{
		"user.js":               js.String(),
		"chrome/userChrome.css": userChrome,
	}
	for name, content := range files {
		if err := os.WriteFile(filepath.Join(dir, name), []byte(content), 0o600); err != nil {
			return err
		}
	}
	if addons == nil {
		return nil
	}
	on := addons.store.settings().Addons
	for _, a := range catalog {
		dst := filepath.Join(dir, "extensions", a.ID+".xpi")
		if !on[a.ID] {
			if err := os.Remove(dst); err != nil && !os.IsNotExist(err) {
				return err
			}
			continue
		}
		if xpiVersion(addons.path(a)) != "" {
			if err := copyFile(addons.path(a), dst); err != nil {
				return err
			}
		}
	}
	return writeBridge(filepath.Join(dir, "extensions", bridgeID+".xpi"), addons.store.settings().SkipSponsor)
}

func writeBridge(dst string, skipSponsor bool) error {
	f, err := os.Create(dst)
	if err != nil {
		return err
	}
	defer f.Close()
	z := zip.NewWriter(f)
	sub, _ := fs.Sub(assets, "bridge")
	err = fs.WalkDir(sub, ".", func(p string, d fs.DirEntry, err error) error {
		if err != nil || d.IsDir() {
			return err
		}
		b, err := fs.ReadFile(sub, p)
		if err != nil {
			return err
		}
		w, err := z.Create(p)
		if err != nil {
			return err
		}
		_, err = w.Write(b)
		return err
	})
	if err != nil {
		return err
	}
	var skip []byte // tắt thì để file rỗng
	if skipSponsor {
		if skip, err = assets.ReadFile("web/skip.js"); err != nil {
			return err
		}
	}
	w, err := z.Create("skip.js")
	if err != nil {
		return err
	}
	if _, err := w.Write(skip); err != nil {
		return err
	}
	return z.Close()
}

const windowFile = "xulstore.json"

const defaultWindow = `{"chrome://browser/content/browser.xhtml":{"main-window":{"sizemode":"normal","width":"1100","height":"660","screenX":"80","screenY":"50"}}}`

// restoreWindow đặt kích thước cửa sổ đã nhớ (hoặc mặc định) vào hồ sơ.
func restoreWindow(saved, profile string) error {
	b, err := os.ReadFile(saved)
	if err != nil {
		b = []byte(defaultWindow)
	}
	return os.WriteFile(filepath.Join(profile, windowFile), b, 0o600)
}

// rememberWindow giữ lại kích thước cửa sổ; file này chỉ chứa trạng thái giao diện Firefox.
func rememberWindow(profile, saved string) {
	if err := copyFile(filepath.Join(profile, windowFile), saved); err != nil {
		log.Print("không lưu được kích thước cửa sổ: ", err)
	}
}
