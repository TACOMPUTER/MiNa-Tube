package main

import (
	"encoding/json"
	"errors"
	"fmt"
	"log"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"
)

var errUnknown = errors.New("không có hồ sơ này")

type Account struct {
	ID     string `json:"id"` // cũng là tên thư mục: "Tài khoản 1"
	Name   string `json:"name"`
	Manual bool   `json:"manual"` // người dùng tự đặt tên thì không tự ghi đè
	Avatar string `json:"avatar,omitempty"` // ảnh kênh, dạng data: URL
}

type Settings struct {
	AutoUpdate  bool            `json:"autoUpdate"`
	Addons      map[string]bool `json:"addons"`
	Theme       string          `json:"theme"` // "auto", "light", "dark"
	SkipSponsor bool            `json:"skipSponsor"`
}

type state struct {
	Accounts []Account `json:"accounts"`
	Settings Settings  `json:"settings"`
}

type store struct {
	mu  sync.Mutex
	dir string
	s   state
}

func openStore(dir string) *store {
	s := &store{dir: dir, s: state{Settings: Settings{AutoUpdate: true, Addons: map[string]bool{}, Theme: "auto", SkipSponsor: true}}}
	// Chỉ bật sẵn uBlock Origin: chạy nhiều trình chặn cùng lúc dễ xung đột.
	s.s.Settings.Addons[catalog[0].ID] = true
	if b, err := os.ReadFile(s.file()); err == nil {
		if err := json.Unmarshal(b, &s.s); err != nil {
			log.Print("state.json hỏng: ", err)
			os.Rename(s.file(), s.file()+".bak")
		}
	}
	return s
}

func (s *store) file() string                { return filepath.Join(s.dir, "state.json") }
func (s *store) profileDir(id string) string { return filepath.Join(s.dir, "Profiles", id) }

func (s *store) saveLocked() error {
	b, err := json.MarshalIndent(s.s, "", "  ")
	if err != nil {
		return err
	}
	tmp := s.file() + ".tmp"
	if err := os.WriteFile(tmp, b, 0o600); err != nil {
		return err
	}
	return os.Rename(tmp, s.file())
}

func (s *store) indexLocked(id string) int {
	for i, a := range s.s.Accounts {
		if a.ID == id {
			return i
		}
	}
	return -1
}

func (s *store) accounts() []Account {
	s.mu.Lock()
	defer s.mu.Unlock()
	return append([]Account{}, s.s.Accounts...)
}

func (s *store) has(id string) bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.indexLocked(id) >= 0
}

func (s *store) addAccount() (string, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	n := 1
	id := "Tài khoản 1"
	for s.indexLocked(id) >= 0 {
		n++
		id = fmt.Sprintf("Tài khoản %d", n)
	}
	removeAll(s.profileDir(id)) // không để tài khoản mới thừa hưởng dữ liệu cũ
	if err := os.MkdirAll(s.profileDir(id), 0o700); err != nil {
		return "", err
	}
	s.s.Accounts = append(s.s.Accounts, Account{ID: id, Name: id})
	return id, s.saveLocked()
}

func (s *store) rename(id, name string, manual bool) error {
	name = strings.TrimSpace(name)
	if r := []rune(name); len(r) > 60 {
		name = string(r[:60])
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	i := s.indexLocked(id)
	if i < 0 || name == "" {
		return errUnknown
	}
	if !manual && s.s.Accounts[i].Manual {
		return nil
	}
	s.s.Accounts[i].Name = name
	s.s.Accounts[i].Manual = manual
	return s.saveLocked()
}

func (s *store) setAvatar(id, dataURL string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	i := s.indexLocked(id)
	if i < 0 {
		return errUnknown
	}
	s.s.Accounts[i].Avatar = dataURL
	return s.saveLocked()
}

// remove chỉ xoá thư mục của ID đã có trong danh sách (không nhận đường dẫn lạ).
func (s *store) remove(id string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	i := s.indexLocked(id)
	if i < 0 {
		return errUnknown
	}
	if err := removeAll(s.profileDir(id)); err != nil {
		return err
	}
	s.s.Accounts = append(s.s.Accounts[:i], s.s.Accounts[i+1:]...)
	return s.saveLocked()
}

func (s *store) settings() Settings {
	s.mu.Lock()
	defer s.mu.Unlock()
	c := s.s.Settings
	c.Addons = map[string]bool{}
	for k, v := range s.s.Settings.Addons {
		c.Addons[k] = v
	}
	return c
}

func (s *store) setAddon(id string, on bool) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	for _, a := range catalog {
		if a.ID == id {
			if s.s.Settings.Addons == nil {
				s.s.Settings.Addons = map[string]bool{}
			}
			s.s.Settings.Addons[id] = on
			return s.saveLocked()
		}
	}
	return errUnknown
}

func (s *store) setAutoUpdate(on bool) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.s.Settings.AutoUpdate = on
	return s.saveLocked()
}

func (s *store) setTheme(theme string) error {
	if theme != "auto" && theme != "light" && theme != "dark" {
		return fmt.Errorf("giao diện lạ: %q", theme)
	}
	s.mu.Lock()
	defer s.mu.Unlock()
	s.s.Settings.Theme = theme
	return s.saveLocked()
}

func (s *store) setSkipSponsor(on bool) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	s.s.Settings.SkipSponsor = on
	return s.saveLocked()
}

// removeAll thử lại vài lần: Windows còn giữ file một lúc sau khi Firefox thoát.
func removeAll(path string) error {
	var err error
	for i := 0; i < 20; i++ {
		if err = os.RemoveAll(path); err == nil {
			return nil
		}
		time.Sleep(250 * time.Millisecond)
	}
	log.Print("không xoá được ", path, ": ", err)
	return err
}
