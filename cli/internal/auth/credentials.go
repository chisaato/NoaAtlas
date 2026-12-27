package auth

import (
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"strings"
	"sync"
	"time"

	"github.com/zalando/go-keyring"

	"noa-atlas/cli/internal/fsutil"
)

const defaultKeyringServiceName = "noa-atlas-cli"

// Credentials 表示单个 CLI Profile 的持久化凭据。
type Credentials struct {
	AuthType         string    `json:"auth_type"` // "pkce" | "pat"
	AccessToken      string    `json:"access_token,omitempty"`
	AccessExpiresAt  time.Time `json:"access_expires_at,omitempty"`
	RefreshToken     string    `json:"refresh_token,omitempty"`
	RefreshExpiresAt time.Time `json:"refresh_expires_at,omitempty"`
	PAT              string    `json:"pat,omitempty"`
	Username         string    `json:"username,omitempty"`
	DisplayName      string    `json:"display_name,omitempty"`
}

// Store 抽象系统钥匙串与 0600 本地文件凭据存储。
type Store interface {
	Get(profile string) (*Credentials, error)
	Set(profile string, creds *Credentials) error
	Delete(profile string) error
	Backend() string
}

// KeyringBackend 抽象 go-keyring 以便测试注入。
type KeyringBackend interface {
	Get(service, user string) (string, error)
	Set(service, user, password string) error
	Delete(service, user string) error
}

type systemKeyring struct{}

func (systemKeyring) Get(service, user string) (string, error) {
	return keyring.Get(service, user)
}

func (systemKeyring) Set(service, user, password string) error {
	return keyring.Set(service, user, password)
}

func (systemKeyring) Delete(service, user string) error {
	return keyring.Delete(service, user)
}

// FileStore 以 0600 权限在本地 JSON 文件中按 profile 隔离存储凭据。
type FileStore struct {
	path string
	mu   sync.Mutex
}

func NewFileStore(path string) *FileStore {
	return &FileStore{path: path}
}

func (s *FileStore) Backend() string { return "file" }

func (s *FileStore) Path() string { return s.path }

func (s *FileStore) readAllLocked() (map[string]*Credentials, error) {
	data, err := os.ReadFile(s.path)
	if err != nil {
		if os.IsNotExist(err) {
			return map[string]*Credentials{}, nil
		}
		return nil, fmt.Errorf("读取凭据文件 %s 失败: %w", s.path, err)
	}
	var all map[string]*Credentials
	if err := json.Unmarshal(data, &all); err != nil {
		return nil, fmt.Errorf("解析凭据文件 %s 失败: %w", s.path, err)
	}
	if all == nil {
		all = map[string]*Credentials{}
	}
	return all, nil
}

func (s *FileStore) writeAllLocked(all map[string]*Credentials) error {
	data, err := json.MarshalIndent(all, "", "  ")
	if err != nil {
		return err
	}
	return fsutil.WriteFileAtomic(s.path, data, 0o600)
}

func (s *FileStore) Get(profile string) (*Credentials, error) {
	s.mu.Lock()
	defer s.mu.Unlock()
	all, err := s.readAllLocked()
	if err != nil {
		return nil, err
	}
	return all[profile], nil
}

func (s *FileStore) Set(profile string, creds *Credentials) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	all, err := s.readAllLocked()
	if err != nil {
		return err
	}
	all[profile] = creds
	return s.writeAllLocked(all)
}

func (s *FileStore) Delete(profile string) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	all, err := s.readAllLocked()
	if err != nil {
		return err
	}
	delete(all, profile)
	if len(all) == 0 {
		if err := os.Remove(s.path); err != nil && !os.IsNotExist(err) {
			return err
		}
		return nil
	}
	return s.writeAllLocked(all)
}

// FallbackStore 优先使用系统钥匙串，在无 keyring 服务或容器环境中自动降级为 0600 本地文件。
type FallbackStore struct {
	keyring     KeyringBackend
	file        *FileStore
	serviceName string
	lastBackend string
	mu          sync.Mutex
}

// ResolveKeyringService 解析系统钥匙串 service 名称；支持通过 ATLAS_KEYRING_SERVICE 覆写，空白时回退默认值。
func ResolveKeyringService(getenv func(string) string) string {
	if getenv != nil {
		if custom := strings.TrimSpace(getenv("ATLAS_KEYRING_SERVICE")); custom != "" {
			return custom
		}
	}
	return defaultKeyringServiceName
}

// IsKeyringDisabled 判断环境变量 ATLAS_NO_KEYRING 是否显式禁用系统钥匙串（如在自动化测试或容器沙盒中）。
func IsKeyringDisabled(getenv func(string) string) bool {
	if getenv == nil {
		return false
	}
	switch strings.ToLower(strings.TrimSpace(getenv("ATLAS_NO_KEYRING"))) {
	case "1", "true", "yes", "on":
		return true
	default:
		return false
	}
}

func NewDefaultStore(credentialsPath string) *FallbackStore {
	serviceName := ResolveKeyringService(os.Getenv)
	if IsKeyringDisabled(os.Getenv) {
		return NewFallbackStoreWithService(nil, credentialsPath, serviceName)
	}
	return NewFallbackStoreWithService(systemKeyring{}, credentialsPath, serviceName)
}

func NewFallbackStore(kr KeyringBackend, credentialsPath string) *FallbackStore {
	return NewFallbackStoreWithService(kr, credentialsPath, ResolveKeyringService(os.Getenv))
}

func NewFallbackStoreWithService(kr KeyringBackend, credentialsPath, serviceName string) *FallbackStore {
	initialBackend := "keyring"
	if kr == nil {
		initialBackend = "file"
	}
	resolvedService := strings.TrimSpace(serviceName)
	if resolvedService == "" {
		resolvedService = defaultKeyringServiceName
	}
	return &FallbackStore{
		keyring:     kr,
		file:        NewFileStore(credentialsPath),
		serviceName: resolvedService,
		lastBackend: initialBackend,
	}
}

func (s *FallbackStore) ServiceName() string {
	if strings.TrimSpace(s.serviceName) == "" {
		return defaultKeyringServiceName
	}
	return s.serviceName
}

func (s *FallbackStore) Backend() string {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.lastBackend
}

func (s *FallbackStore) setBackend(b string) {
	s.mu.Lock()
	s.lastBackend = b
	s.mu.Unlock()
}

func keyringUser(profile string) string {
	return "profile:" + profile
}

func (s *FallbackStore) Get(profile string) (*Credentials, error) {
	if s.keyring != nil {
		raw, err := s.keyring.Get(s.ServiceName(), keyringUser(profile))
		if err == nil {
			var creds Credentials
			if uErr := json.Unmarshal([]byte(raw), &creds); uErr != nil {
				return nil, fmt.Errorf("解析系统钥匙串凭据失败: %w", uErr)
			}
			s.setBackend("keyring")
			return &creds, nil
		}
		if !errors.Is(err, keyring.ErrNotFound) {
			s.setBackend("file")
		}
	}

	creds, err := s.file.Get(profile)
	if err != nil {
		return nil, err
	}
	if creds != nil {
		s.setBackend("file")
	}
	return creds, nil
}

func (s *FallbackStore) Set(profile string, creds *Credentials) error {
	if s.keyring != nil {
		raw, err := json.Marshal(creds)
		if err != nil {
			return err
		}
		if err := s.keyring.Set(s.ServiceName(), keyringUser(profile), string(raw)); err == nil {
			// 钥匙串写入成功后清理可能遗留的降级文件条目，避免陈旧副本
			_ = s.file.Delete(profile)
			s.setBackend("keyring")
			return nil
		}
	}

	s.setBackend("file")
	return s.file.Set(profile, creds)
}

func (s *FallbackStore) Delete(profile string) error {
	if s.keyring != nil {
		_ = s.keyring.Delete(s.ServiceName(), keyringUser(profile))
	}
	return s.file.Delete(profile)
}
