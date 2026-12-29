package config

import (
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"strings"

	"gopkg.in/yaml.v3"

	"noa-atlas/cli/internal/fsutil"
)

const DefaultProfileName = "default"

var unsafeFilenameChars = regexp.MustCompile(`[^a-zA-Z0-9._-]+`)

// Profile 保存单个 NoaAtlas 实例的 CLI 配置。
type Profile struct {
	APIURL           string `yaml:"api_url"`
	FrontendURL      string `yaml:"frontend_url,omitempty"`
	AuthType         string `yaml:"auth_type,omitempty"`
	DefaultProject   string `yaml:"default_project,omitempty"`
	DefaultWorkspace string `yaml:"default_workspace,omitempty"`
	CoAuthor         string `yaml:"co_author,omitempty"`
}

// Config 表示 XDG 配置目录中的 atlas config.yaml。
type Config struct {
	CurrentProfile string             `yaml:"current_profile,omitempty"`
	Language       string             `yaml:"language,omitempty"`
	Profiles       map[string]Profile `yaml:"profiles,omitempty"`
}

// Effective 表示叠加 flag 与环境变量后的最终运行时配置。
type Effective struct {
	ProfileName    string
	APIURL         string
	FrontendURL    string
	EnvToken       string
	Workspace      string
	CoAuthor       string
	CoAuthorSource string
	Language       string
	Profile        Profile
	ConfigDir      string
}

// ResolveOptions 描述单次命令解析运行时配置的覆盖项。
type ResolveOptions struct {
	Profile       string
	Workspace     string
	CoAuthor      string
	DisableAuthor bool
}

// DetectAgentCoAuthor 自动识别常见 AI Agent 运行环境对应的默认 Co-Author 名称。
func DetectAgentCoAuthor(getenv func(string) string) string {
	if getenv == nil {
		getenv = os.Getenv
	}
	checks := []struct {
		envVars []string
		name    string
	}{
		{[]string{"ANTIGRAVITY_AGENT", "AGY_CONVERSATION_ID", "ANTIGRAVITY_CLI_ALIAS"}, "Antigravity"},
		{[]string{"CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT"}, "Claude Code"},
		{[]string{"OPENCODE", "OPENCODE_SESSION_ID"}, "OpenCode"},
		{[]string{"CODEX_SANDBOX", "CODEX_CI", "CODEX_THREAD_ID"}, "Codex"},
		{[]string{"CURSOR_AGENT", "CURSOR_TRACE_ID"}, "Cursor"},
	}
	for _, c := range checks {
		for _, k := range c.envVars {
			if strings.TrimSpace(getenv(k)) != "" {
				return c.name
			}
		}
	}
	return ""
}

// ResolveCoAuthor 按三层优先级解析本次 CLI 执行的 AI 协同归属：
// 1. --no-co-author（显式禁用）或 --co-author（显式指定）
// 2. ATLAS_CO_AUTHOR 环境变量（空串或 none/off/false/0 显式禁用）或常见 Agent 环境自动识别
// 3. Profile 默认绑定（由 atlas auth login --co-author 或授权页勾选写入）
func ResolveCoAuthor(overrideFlag string, disableFlag bool, profileDefault string, lookup func(string) (string, bool)) (string, string) {
	if lookup == nil {
		lookup = os.LookupEnv
	}
	if disableFlag {
		return "", "disabled"
	}
	if v := strings.TrimSpace(overrideFlag); v != "" {
		return v, "flag"
	}
	if rawEnv, hasEnv := lookup("ATLAS_CO_AUTHOR"); hasEnv {
		v := strings.TrimSpace(rawEnv)
		lower := strings.ToLower(v)
		if v == "" || lower == "none" || lower == "off" || lower == "false" || lower == "0" {
			return "", "env-disabled"
		}
		return v, "env"
	}
	getenv := func(k string) string {
		v, _ := lookup(k)
		return v
	}
	if detected := DetectAgentCoAuthor(getenv); detected != "" {
		return detected, "auto-env"
	}
	if v := strings.TrimSpace(profileDefault); v != "" {
		return v, "profile"
	}
	return "", ""
}

// Dir 返回遵循 ATLAS_CONFIG_DIR / XDG 规范的配置目录路径。
func Dir() (string, error) {
	if custom := strings.TrimSpace(os.Getenv("ATLAS_CONFIG_DIR")); custom != "" {
		return custom, nil
	}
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

// BindingsPath 返回本机目录绑定文件 bindings.json 的完整路径。
func BindingsPath(dir string) string {
	return filepath.Join(dir, "bindings.json")
}

// BindingsBackupPath 返回 bindings.json 自动备份文件的完整路径。
func BindingsBackupPath(dir string) string {
	return filepath.Join(dir, "bindings.json.bak")
}

// BindingsLockPath 返回 bindings.json 跨进程写入互斥锁文件路径。
func BindingsLockPath(dir string) string {
	return filepath.Join(dir, "bindings.lock")
}

// LocalInstructionsPath 返回本机私有指令文件 local-instructions.md 的完整路径。
func LocalInstructionsPath(dir string) string {
	return filepath.Join(dir, "local-instructions.md")
}

// ContextCachePath 返回按 profile 隔离的本地上下文缓存文件路径。
func ContextCachePath(dir, profile string) string {
	safe := unsafeFilenameChars.ReplaceAllString(strings.TrimSpace(profile), "_")
	if safe == "" {
		safe = DefaultProfileName
	}
	return filepath.Join(dir, fmt.Sprintf("context-cache-%s.json", safe))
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
	data, err := yaml.Marshal(cfg)
	if err != nil {
		return fmt.Errorf("序列化配置失败: %w", err)
	}
	return fsutil.WriteFileAtomic(FilePath(dir), data, 0o600)
}

// ResolveEffective 结合 flag、环境变量与 config.yaml 计算生效配置。
// 优先级：flag > 环境变量（ATLAS_PROFILE / ATLAS_API_URL / ATLAS_TOKEN / ATLAS_WORKSPACE）> config.yaml。
func ResolveEffective(overrideProfile string) (Effective, error) {
	return ResolveEffectiveWithWorkspace(overrideProfile, "")
}

// ResolveEffectiveWithWorkspace 结合 profile/workspace flag、环境变量与 config.yaml 计算生效配置。
// Workspace 优先级：--workspace > ATLAS_WORKSPACE > profile.DefaultWorkspace。
func ResolveEffectiveWithWorkspace(overrideProfile, overrideWorkspace string) (Effective, error) {
	return ResolveEffectiveWithOptions(ResolveOptions{
		Profile:   overrideProfile,
		Workspace: overrideWorkspace,
	})
}

// ResolveEffectiveWithOptions 一次性结合全部持久 flag、环境变量与 config.yaml 计算生效配置。
func ResolveEffectiveWithOptions(opts ResolveOptions) (Effective, error) {
	dir, err := Dir()
	if err != nil {
		return Effective{}, err
	}
	cfg, err := Load(dir)
	if err != nil {
		return Effective{}, err
	}

	profileName := strings.TrimSpace(opts.Profile)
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

	frontendURL := strings.TrimSpace(os.Getenv("ATLAS_FRONTEND_URL"))
	if frontendURL == "" {
		frontendURL = strings.TrimSpace(profile.FrontendURL)
	}
	frontendURL = strings.TrimRight(frontendURL, "/")
	envToken := strings.TrimSpace(os.Getenv("ATLAS_TOKEN"))

	workspace := strings.TrimSpace(opts.Workspace)
	if workspace == "" {
		workspace = strings.TrimSpace(os.Getenv("ATLAS_WORKSPACE"))
	}
	if workspace == "" {
		workspace = strings.TrimSpace(profile.DefaultWorkspace)
	}

	coAuthor, coAuthorSource := ResolveCoAuthor(opts.CoAuthor, opts.DisableAuthor, profile.CoAuthor, os.LookupEnv)

	return Effective{
		ProfileName:    profileName,
		APIURL:         apiURL,
		FrontendURL:    frontendURL,
		EnvToken:       envToken,
		Workspace:      workspace,
		CoAuthor:       coAuthor,
		CoAuthorSource: coAuthorSource,
		Language:       strings.TrimSpace(cfg.Language),
		Profile:        profile,
		ConfigDir:      dir,
	}, nil
}
