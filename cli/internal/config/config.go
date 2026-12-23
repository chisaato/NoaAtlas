package config

import (
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"strings"

	"gopkg.in/yaml.v3"
)

const DefaultProfileName = "default"

var unsafeFilenameChars = regexp.MustCompile(`[^a-zA-Z0-9._-]+`)

// Profile 保存单个 NoaAtlas 实例的 CLI 配置。
type Profile struct {
	APIURL         string `yaml:"api_url"`
	FrontendURL    string `yaml:"frontend_url,omitempty"`
	AuthType       string `yaml:"auth_type,omitempty"`
	DefaultProject string `yaml:"default_project,omitempty"`
}

// Config 表示 XDG 配置目录中的 atlas config.yaml。
type Config struct {
	CurrentProfile string             `yaml:"current_profile,omitempty"`
	Profiles       map[string]Profile `yaml:"profiles,omitempty"`
}

// Effective 表示叠加 flag 与环境变量后的最终运行时配置。
type Effective struct {
	ProfileName string
	APIURL      string
	FrontendURL string
	EnvToken    string
	Profile     Profile
	ConfigDir   string
}

// Dir 返回遵循 XDG 规范的配置目录路径。
func Dir() (string, error) {
	if xdg := strings.TrimSpace(os.Getenv("XDG_CONFIG_HOME")); xdg != "" {
		return filepath.Join(xdg, "atlas"), nil
	}
	home, err := os.UserHomeDir()
	if err != nil {
		return "", fmt.Errorf("无法确定用户主目录: %w", err)
	}
	return filepath.Join(home, ".config", "atlas"), nil
}

// FilePath 返回 config.yaml 的完整路径。
func FilePath(dir string) string {
	return filepath.Join(dir, "config.yaml")
}

// CredentialsPath 返回降级本地凭据文件 credentials.json 的完整路径。
func CredentialsPath(dir string) string {
	return filepath.Join(dir, "credentials.json")
}

// LockFilePath 返回指定 profile 的 Refresh Token 轮转互斥锁文件路径。
func LockFilePath(dir, profile string) string {
	safe := unsafeFilenameChars.ReplaceAllString(strings.TrimSpace(profile), "_")
	if safe == "" {
		safe = DefaultProfileName
	}
	return filepath.Join(dir, fmt.Sprintf("refresh-%s.lock", safe))
}

// Load 读取配置文件；文件不存在时返回空配置。
func Load(dir string) (*Config, error) {
	path := FilePath(dir)
	data, err := os.ReadFile(path)
	if err != nil {
		if os.IsNotExist(err) {
			return &Config{Profiles: map[string]Profile{}}, nil
		}
		return nil, fmt.Errorf("读取配置文件 %s 失败: %w", path, err)
	}

	var cfg Config
	if err := yaml.Unmarshal(data, &cfg); err != nil {
		return nil, fmt.Errorf("解析配置文件 %s 失败: %w", path, err)
	}
	if cfg.Profiles == nil {
		cfg.Profiles = map[string]Profile{}
	}
	return &cfg, nil
}

// Save 原子写入配置文件（目录 0700，文件 0600）。
func Save(dir string, cfg *Config) error {
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return fmt.Errorf("创建配置目录 %s 失败: %w", dir, err)
	}

	data, err := yaml.Marshal(cfg)
	if err != nil {
		return fmt.Errorf("序列化配置失败: %w", err)
	}

	path := FilePath(dir)
	tmpPath := path + ".tmp"
	if err := os.WriteFile(tmpPath, data, 0o600); err != nil {
		return fmt.Errorf("写入临时配置文件失败: %w", err)
	}
	if err := os.Chmod(tmpPath, 0o600); err != nil {
		_ = os.Remove(tmpPath)
		return err
	}
	if err := os.Rename(tmpPath, path); err != nil {
		_ = os.Remove(tmpPath)
		return fmt.Errorf("替换配置文件失败: %w", err)
	}
	return nil
}

// ResolveEffective 结合 flag、环境变量与 config.yaml 计算生效配置。
// 优先级：flag > 环境变量（ATLAS_PROFILE / ATLAS_API_URL / ATLAS_TOKEN）> config.yaml。
func ResolveEffective(overrideProfile string) (Effective, error) {
	dir, err := Dir()
	if err != nil {
		return Effective{}, err
	}
	cfg, err := Load(dir)
	if err != nil {
		return Effective{}, err
	}

	profileName := strings.TrimSpace(overrideProfile)
	if profileName == "" {
		profileName = strings.TrimSpace(os.Getenv("ATLAS_PROFILE"))
	}
	if profileName == "" {
		profileName = strings.TrimSpace(cfg.CurrentProfile)
	}
	if profileName == "" {
		profileName = DefaultProfileName
	}

	profile := cfg.Profiles[profileName]
	apiURL := strings.TrimSpace(os.Getenv("ATLAS_API_URL"))
	if apiURL == "" {
		apiURL = strings.TrimSpace(profile.APIURL)
	}
	apiURL = strings.TrimRight(apiURL, "/")

	frontendURL := strings.TrimRight(strings.TrimSpace(profile.FrontendURL), "/")
	envToken := strings.TrimSpace(os.Getenv("ATLAS_TOKEN"))

	return Effective{
		ProfileName: profileName,
		APIURL:      apiURL,
		FrontendURL: frontendURL,
		EnvToken:    envToken,
		Profile:     profile,
		ConfigDir:   dir,
	}, nil
}
