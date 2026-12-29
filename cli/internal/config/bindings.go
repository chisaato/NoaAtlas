package config

import (
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"sort"
	"strings"

	"gopkg.in/yaml.v3"

	"noa-atlas/cli/internal/fsutil"
)

// BindingsSchemaVersion 是 bindings.json 的当前 Schema 版本号。
const BindingsSchemaVersion = 1

// BindingsFile 表示本机目录绑定配置文件 ~/.config/atlas/bindings.json。
type BindingsFile struct {
	Version  int                   `json:"version"`
	Bindings map[string]DirBinding `json:"bindings"`
}

// DirBinding 表示单条本机目录绑定规则。
type DirBinding struct {
	Project       string   `json:"project,omitempty"`
	Workspace     string   `json:"workspace,omitempty"`
	Profile       string   `json:"profile,omitempty"`
	RepoAlias     string   `json:"repo_alias,omitempty"`
	DefaultLabels []string `json:"default_labels,omitempty"`
	ScratchPrefix string   `json:"scratch_prefix,omitempty"`
	Note          string   `json:"note,omitempty"`
	Disabled      bool     `json:"disabled,omitempty"`
}

// RepoProjectConfig 表示仓库内可选的 .atlas.local.yaml / .atlas.yaml 白名单业务配置。
// 严格禁止包含 api_url / token / profile / workspace 等认证与端点字段。
type RepoProjectConfig struct {
	Project       string   `yaml:"project,omitempty" json:"project,omitempty"`
	RepoAlias     string   `yaml:"repo_alias,omitempty" json:"repo_alias,omitempty"`
	DefaultLabels []string `yaml:"default_labels,omitempty" json:"default_labels,omitempty"`
	ScratchPrefix string   `yaml:"scratch_prefix,omitempty" json:"scratch_prefix,omitempty"`
	Note          string   `yaml:"note,omitempty" json:"note,omitempty"`
}

// ResolvedBinding 表示按路径最长前缀与祖先继承合并后的目录绑定结果。
type ResolvedBinding struct {
	Bound         bool     `json:"bound"`
	MatchedPath   string   `json:"matched_path,omitempty"`
	MatchedPaths  []string `json:"matched_paths,omitempty"`
	Project       string   `json:"project,omitempty"`
	Workspace     string   `json:"workspace,omitempty"`
	Profile       string   `json:"profile,omitempty"`
	RepoName      string   `json:"repo_name,omitempty"`
	RepoAlias     string   `json:"repo_alias,omitempty"`
	DefaultLabels []string `json:"default_labels,omitempty"`
	ScratchPrefix string   `json:"scratch_prefix,omitempty"`
	Note          string   `json:"note,omitempty"`
}

// ProjectResolveOptions 描述统一配置解析链的输入参数。
type ProjectResolveOptions struct {
	ConfigDir      string
	Cwd            string
	CLIFlagProject string
	ProfileDefault string
	Getenv         func(string) string
}

// ResolvedProjectContext 表示经统一配置解析链计算出的最终项目上下文。
type ResolvedProjectContext struct {
	Bound          bool     `json:"bound"`
	MatchedPath    string   `json:"matched_path,omitempty"`
	RepoConfigPath string   `json:"repo_config_path,omitempty"`
	Project        string   `json:"project,omitempty"`
	ProjectSource  string   `json:"project_source,omitempty"`
	Workspace      string   `json:"workspace,omitempty"`
	Profile        string   `json:"profile,omitempty"`
	RepoName       string   `json:"repo_name,omitempty"`
	RepoAlias      string   `json:"repo_alias,omitempty"`
	DefaultLabels  []string `json:"default_labels,omitempty"`
	ScratchPrefix  string   `json:"scratch_prefix,omitempty"`
	Note           string   `json:"note,omitempty"`
}

// NewEmptyBindingsFile 返回一个合法的空 BindingsFile。
func NewEmptyBindingsFile() *BindingsFile {
	return &BindingsFile{
		Version:  BindingsSchemaVersion,
		Bindings: map[string]DirBinding{},
	}
}

// ValidateBindingsFile 校验 BindingsFile 的 Schema 合法性。
func ValidateBindingsFile(bf *BindingsFile) error {
	if bf == nil {
		return fmt.Errorf("bindings 配置为空")
	}
	if bf.Version != BindingsSchemaVersion {
		return fmt.Errorf("不支持的 bindings.json schema version=%d（期望 %d）", bf.Version, BindingsSchemaVersion)
	}
	if bf.Bindings == nil {
		return fmt.Errorf("bindings.json 缺少 bindings 映射对象")
	}
	for rawPath := range bf.Bindings {
		trimmed := strings.TrimSpace(rawPath)
		if trimmed == "" {
			return fmt.Errorf("bindings.json 包含空目录路径键")
		}
		if !filepath.IsAbs(trimmed) {
			return fmt.Errorf("bindings.json 路径键 %q 必须为绝对路径", rawPath)
		}
	}
	return nil
}

// LoadBindings 读取并严格校验 bindings.json；文件不存在时返回空结构，损坏或非法时 Fail-Loud 返回明确错误。
func LoadBindings(dir string) (*BindingsFile, error) {
	path := BindingsPath(dir)
	bakPath := BindingsBackupPath(dir)

	data, err := os.ReadFile(path)
	if err != nil {
		if os.IsNotExist(err) {
			return NewEmptyBindingsFile(), nil
		}
		return nil, fmt.Errorf("读取目录绑定文件 %s 失败: %w", path, err)
	}

	var bf BindingsFile
	if err := json.Unmarshal(data, &bf); err != nil {
		return nil, fmt.Errorf("目录绑定文件 %s JSON 损坏: %w（绝不会静默覆盖；请手动修复或从备份 %s 恢复）", path, err, bakPath)
	}
	if err := ValidateBindingsFile(&bf); err != nil {
		return nil, fmt.Errorf("目录绑定文件 %s Schema 非法: %w（绝不会静默覆盖；请手动修复或从备份 %s 恢复）", path, err, bakPath)
	}
	return &bf, nil
}

// UpdateBindings 在跨进程排他文件锁保护下执行 加载校验 -> 内存修改 -> Schema 校验 -> Sync 临时文件 -> 备份 .bak -> 原子 Rename。
func UpdateBindings(dir string, mutate func(*BindingsFile) error) error {
	lockPath := BindingsLockPath(dir)
	return fsutil.WithFileLock(lockPath, func() error {
		path := BindingsPath(dir)
		bakPath := BindingsBackupPath(dir)

		// 1. 锁内重新加载并 Fail-Loud 校验原文件
		var originalBytes []byte
		hadOriginal := false
		if raw, err := os.ReadFile(path); err == nil {
			originalBytes = raw
			hadOriginal = true
		} else if !os.IsNotExist(err) {
			return fmt.Errorf("读取目录绑定文件 %s 失败: %w", path, err)
		}

		bf, err := LoadBindings(dir)
		if err != nil {
			return err
		}

		// 2. 内存修改
		if err := mutate(bf); err != nil {
			return err
		}

		// 3. Schema 校验
		if err := ValidateBindingsFile(bf); err != nil {
			return fmt.Errorf("修改后的目录绑定 Schema 非法: %w", err)
		}

		// 4. 序列化并写同目录临时文件 + Sync
		encoded, err := json.MarshalIndent(bf, "", "  ")
		if err != nil {
			return fmt.Errorf("序列化目录绑定配置失败: %w", err)
		}
		encoded = append(encoded, '\n')

		if err := os.MkdirAll(dir, 0o700); err != nil {
			return fmt.Errorf("创建配置目录 %s 失败: %w", dir, err)
		}

		tmp, err := os.CreateTemp(dir, ".bindings-*.tmp")
		if err != nil {
			return fmt.Errorf("创建临时绑定文件失败: %w", err)
		}
		tmpPath := tmp.Name()
		cleanup := func() {
			_ = os.Remove(tmpPath)
		}

		if _, err := tmp.Write(encoded); err != nil {
			_ = tmp.Close()
			cleanup()
			return fmt.Errorf("写入临时绑定文件失败: %w", err)
		}
		if err := tmp.Sync(); err != nil {
			_ = tmp.Close()
			cleanup()
			return fmt.Errorf("同步临时绑定文件到磁盘失败: %w", err)
		}
		if err := tmp.Chmod(0o600); err != nil {
			_ = tmp.Close()
			cleanup()
			return fmt.Errorf("设置临时绑定文件权限失败: %w", err)
		}
		if err := tmp.Close(); err != nil {
			cleanup()
			return fmt.Errorf("关闭临时绑定文件失败: %w", err)
		}

		// 5. 若原文件存在且已通过 LoadBindings 校验，先备份至 bindings.json.bak
		if hadOriginal && len(originalBytes) > 0 {
			if err := fsutil.WriteFileAtomic(bakPath, originalBytes, 0o600); err != nil {
				cleanup()
				return fmt.Errorf("写入备份文件 %s 失败: %w", bakPath, err)
			}
		}

		// 6. 原子替换目标文件
		if err := os.Rename(tmpPath, path); err != nil {
			cleanup()
			return fmt.Errorf("原子替换目录绑定文件 %s 失败: %w", path, err)
		}
		return nil
	})
}

// NormalizePath 规范化路径：优先 EvalSymlinks，失败时回退至 Abs + Clean。
func NormalizePath(raw string) (string, error) {
	trimmed := strings.TrimSpace(raw)
	if trimmed == "" {
		cwd, err := os.Getwd()
		if err != nil {
			return "", fmt.Errorf("获取当前工作目录失败: %w", err)
		}
		trimmed = cwd
	}
	absPath, err := filepath.Abs(trimmed)
	if err != nil {
		return "", fmt.Errorf("解析绝对路径 %q 失败: %w", raw, err)
	}
	absPath = filepath.Clean(absPath)
	if resolved, err := filepath.EvalSymlinks(absPath); err == nil {
		return filepath.Clean(resolved), nil
	}
	return absPath, nil
}

// DetectGitRoot 从指定目录向上查找最近的 git 仓库根目录（兼容 .git 目录与 worktree .git 文件）。
func DetectGitRoot(startDir string) string {
	norm, err := NormalizePath(startDir)
	if err != nil {
		return ""
	}
	cur := norm
	for {
		gitPath := filepath.Join(cur, ".git")
		if _, err := os.Stat(gitPath); err == nil {
			return cur
		}
		parent := filepath.Dir(cur)
		if parent == cur {
			return ""
		}
		cur = parent
	}
}

// DefaultBindTargetPath 返回默认绑定路径：优先当前 git 根目录，否则回退当前工作目录。
func DefaultBindTargetPath(cwd string) (string, error) {
	norm, err := NormalizePath(cwd)
	if err != nil {
		return "", err
	}
	if root := DetectGitRoot(norm); root != "" {
		return root, nil
	}
	return norm, nil
}

// ResolveRepoName 返回 {repo} 模板变量的值：优先 git 根目录名，否则回退 cwd 目录名。
func ResolveRepoName(cwd string) string {
	norm, err := NormalizePath(cwd)
	if err != nil {
		return ""
	}
	if root := DetectGitRoot(norm); root != "" {
		return filepath.Base(root)
	}
	return filepath.Base(norm)
}

func isPathPrefixMatch(ancestor, target string) bool {
	a := filepath.Clean(ancestor)
	t := filepath.Clean(target)
	if a == t {
		return true
	}
	sep := string(os.PathSeparator)
	if strings.HasSuffix(a, sep) {
		return strings.HasPrefix(t, a)
	}
	return strings.HasPrefix(t, a+sep)
}

// ExpandRepoTemplate 将字符串中的 {repo} 占位符替换为 repoName。
func ExpandRepoTemplate(raw, repoName string) string {
	if raw == "" || repoName == "" {
		return raw
	}
	return strings.ReplaceAll(raw, "{repo}", repoName)
}

func expandLabels(rawLabels []string, repoName string) []string {
	if len(rawLabels) == 0 {
		return nil
	}
	out := make([]string, 0, len(rawLabels))
	seen := make(map[string]struct{}, len(rawLabels))
	for _, raw := range rawLabels {
		expanded := strings.TrimSpace(ExpandRepoTemplate(raw, repoName))
		if expanded == "" {
			continue
		}
		key := strings.ToLower(expanded)
		if _, dup := seen[key]; dup {
			continue
		}
		seen[key] = struct{}{}
		out = append(out, expanded)
	}
	return out
}

// MatchBinding 按最长路径前缀与祖先到子目录字段级继承合并计算当前目录的绑定结果。
// 若某祖先或当前节点 disabled=true，则截断继承；若最终处于 disabled 状态则返回 Bound=false。
func MatchBinding(bf *BindingsFile, cwd string) (ResolvedBinding, bool) {
	if bf == nil || len(bf.Bindings) == 0 {
		return ResolvedBinding{}, false
	}
	normCwd, err := NormalizePath(cwd)
	if err != nil {
		return ResolvedBinding{}, false
	}

	type matchedEntry struct {
		path    string
		binding DirBinding
	}
	var matches []matchedEntry
	for rawPath, b := range bf.Bindings {
		normKey, err := NormalizePath(rawPath)
		if err != nil {
			normKey = filepath.Clean(rawPath)
		}
		if isPathPrefixMatch(normKey, normCwd) {
			matches = append(matches, matchedEntry{path: normKey, binding: b})
		}
	}
	if len(matches) == 0 {
		return ResolvedBinding{}, false
	}

	// 按路径长度从浅（祖先）到深（子目录）排序
	sort.Slice(matches, func(i, j int) bool {
		if len(matches[i].path) != len(matches[j].path) {
			return len(matches[i].path) < len(matches[j].path)
		}
		return matches[i].path < matches[j].path
	})

	repoName := ResolveRepoName(normCwd)
	var merged DirBinding
	var activePaths []string
	bound := false

	for _, m := range matches {
		if m.binding.Disabled {
			// 截断所有祖先继承，重置为未绑定状态
			merged = DirBinding{}
			activePaths = nil
			bound = false
			continue
		}
		bound = true
		activePaths = append(activePaths, m.path)
		if v := strings.TrimSpace(m.binding.Project); v != "" {
			merged.Project = v
		}
		if v := strings.TrimSpace(m.binding.Workspace); v != "" {
			merged.Workspace = v
		}
		if v := strings.TrimSpace(m.binding.Profile); v != "" {
			merged.Profile = v
		}
		if v := strings.TrimSpace(m.binding.RepoAlias); v != "" {
			merged.RepoAlias = v
		}
		if len(m.binding.DefaultLabels) > 0 {
			merged.DefaultLabels = append([]string(nil), m.binding.DefaultLabels...)
		}
		if v := strings.TrimSpace(m.binding.ScratchPrefix); v != "" {
			merged.ScratchPrefix = v
		}
		if v := strings.TrimSpace(m.binding.Note); v != "" {
			merged.Note = v
		}
	}

	if !bound {
		return ResolvedBinding{RepoName: repoName}, false
	}

	repoAlias := merged.RepoAlias
	if repoAlias == "" {
		repoAlias = "{repo}"
	}
	repoAlias = ExpandRepoTemplate(repoAlias, repoName)

	return ResolvedBinding{
		Bound:         true,
		MatchedPath:   activePaths[len(activePaths)-1],
		MatchedPaths:  activePaths,
		Project:       merged.Project,
		Workspace:     merged.Workspace,
		Profile:       merged.Profile,
		RepoName:      repoName,
		RepoAlias:     repoAlias,
		DefaultLabels: expandLabels(merged.DefaultLabels, repoName),
		ScratchPrefix: ExpandRepoTemplate(merged.ScratchPrefix, repoName),
		Note:          merged.Note,
	}, true
}

// LoadRepoConfig 从 cwd（向上至 git 根）读取可选的 .atlas.yaml / .atlas.local.yaml。
// 严格仅提取白名单业务字段（project, repo_alias, default_labels, scratch_prefix, note），
// 严禁读取或覆盖 api_url / token / profile / workspace 等认证与端点配置。
func LoadRepoConfig(cwd string) (*RepoProjectConfig, string, error) {
	normCwd, err := NormalizePath(cwd)
	if err != nil {
		return nil, "", nil
	}
	searchDir := DetectGitRoot(normCwd)
	if searchDir == "" {
		searchDir = normCwd
	}

	basePath := filepath.Join(searchDir, ".atlas.yaml")
	localPath := filepath.Join(searchDir, ".atlas.local.yaml")

	var result RepoProjectConfig
	var foundPaths []string

	for _, candidate := range []string{basePath, localPath} {
		data, err := os.ReadFile(candidate)
		if err != nil {
			if os.IsNotExist(err) {
				continue
			}
			return nil, "", fmt.Errorf("读取仓库配置文件 %s 失败: %w", candidate, err)
		}
		parsed, err := parseRepoConfigWhitelist(data)
		if err != nil {
			return nil, "", fmt.Errorf("解析仓库配置文件 %s 失败: %w", candidate, err)
		}
		foundPaths = append(foundPaths, candidate)
		if parsed.Project != "" {
			result.Project = parsed.Project
		}
		if parsed.RepoAlias != "" {
			result.RepoAlias = parsed.RepoAlias
		}
		if len(parsed.DefaultLabels) > 0 {
			result.DefaultLabels = parsed.DefaultLabels
		}
		if parsed.ScratchPrefix != "" {
			result.ScratchPrefix = parsed.ScratchPrefix
		}
		if parsed.Note != "" {
			result.Note = parsed.Note
		}
	}

	if len(foundPaths) == 0 {
		return nil, "", nil
	}
	return &result, foundPaths[len(foundPaths)-1], nil
}

// parseRepoConfigWhitelist 通过显式字段白名单解析 YAML，彻底屏蔽任何非白名单字段（如 api_url/token/profile）。
func parseRepoConfigWhitelist(data []byte) (RepoProjectConfig, error) {
	var raw map[string]any
	if err := yaml.Unmarshal(data, &raw); err != nil {
		return RepoProjectConfig{}, err
	}
	var cfg RepoProjectConfig
	if raw == nil {
		return cfg, nil
	}
	if v, ok := raw["project"].(string); ok {
		cfg.Project = strings.TrimSpace(v)
	}
	if v, ok := raw["repo_alias"].(string); ok {
		cfg.RepoAlias = strings.TrimSpace(v)
	}
	if v, ok := raw["scratch_prefix"].(string); ok {
		cfg.ScratchPrefix = strings.TrimSpace(v)
	}
	if v, ok := raw["note"].(string); ok {
		cfg.Note = strings.TrimSpace(v)
	}
	if list, ok := raw["default_labels"].([]any); ok {
		for _, item := range list {
			if s, ok := item.(string); ok {
				if trimmed := strings.TrimSpace(s); trimmed != "" {
					cfg.DefaultLabels = append(cfg.DefaultLabels, trimmed)
				}
			}
		}
	}
	return cfg, nil
}

// ResolveProjectContext 按统一优先级链解析当前工作目录的项目上下文：
// CLI -p/--project > 环境变量 ATLAS_PROJECT > bindings.json > .atlas.local.yaml/.atlas.yaml > profile.default_project。
// 未绑定目录不报错（无 optInOnly 门控），仅返回 Bound=false。
func ResolveProjectContext(opts ProjectResolveOptions) (ResolvedProjectContext, error) {
	getenv := opts.Getenv
	if getenv == nil {
		getenv = os.Getenv
	}
	cfgDir := strings.TrimSpace(opts.ConfigDir)
	if cfgDir == "" {
		var err error
		cfgDir, err = Dir()
		if err != nil {
			return ResolvedProjectContext{}, err
		}
	}
	cwd := strings.TrimSpace(opts.Cwd)
	if cwd == "" {
		var err error
		cwd, err = os.Getwd()
		if err != nil {
			return ResolvedProjectContext{}, fmt.Errorf("获取当前工作目录失败: %w", err)
		}
	}
	repoName := ResolveRepoName(cwd)

	bf, err := LoadBindings(cfgDir)
	if err != nil {
		return ResolvedProjectContext{}, err
	}
	binding, isBound := MatchBinding(bf, cwd)

	repoCfg, repoCfgPath, err := LoadRepoConfig(cwd)
	if err != nil {
		return ResolvedProjectContext{}, err
	}

	res := ResolvedProjectContext{
		Bound:          isBound,
		MatchedPath:    binding.MatchedPath,
		RepoConfigPath: repoCfgPath,
		Workspace:      binding.Workspace,
		Profile:        binding.Profile,
		RepoName:       repoName,
		RepoAlias:      repoName,
	}

	// 先填充仓库白名单业务字段，再由本机 bindings.json 覆盖（bindings.json 优先级高于 .atlas.yaml）
	if repoCfg != nil {
		if repoCfg.RepoAlias != "" {
			res.RepoAlias = ExpandRepoTemplate(repoCfg.RepoAlias, repoName)
		}
		if len(repoCfg.DefaultLabels) > 0 {
			res.DefaultLabels = expandLabels(repoCfg.DefaultLabels, repoName)
		}
		if repoCfg.ScratchPrefix != "" {
			res.ScratchPrefix = ExpandRepoTemplate(repoCfg.ScratchPrefix, repoName)
		}
		if repoCfg.Note != "" {
			res.Note = repoCfg.Note
		}
	}
	if isBound {
		if binding.RepoAlias != "" {
			res.RepoAlias = binding.RepoAlias
		}
		if len(binding.DefaultLabels) > 0 {
			res.DefaultLabels = binding.DefaultLabels
		}
		if binding.ScratchPrefix != "" {
			res.ScratchPrefix = binding.ScratchPrefix
		}
		if binding.Note != "" {
			res.Note = binding.Note
		}
	}

	// 项目解析严格遵循 5 级优先级链
	switch {
	case strings.TrimSpace(opts.CLIFlagProject) != "":
		res.Project = strings.TrimSpace(opts.CLIFlagProject)
		res.ProjectSource = "flag"
	case strings.TrimSpace(getenv("ATLAS_PROJECT")) != "":
		res.Project = strings.TrimSpace(getenv("ATLAS_PROJECT"))
		res.ProjectSource = "env"
	case isBound && strings.TrimSpace(binding.Project) != "":
		res.Project = strings.TrimSpace(binding.Project)
		res.ProjectSource = "binding"
	case repoCfg != nil && strings.TrimSpace(repoCfg.Project) != "":
		res.Project = strings.TrimSpace(repoCfg.Project)
		res.ProjectSource = "repo-config"
	case strings.TrimSpace(opts.ProfileDefault) != "":
		res.Project = strings.TrimSpace(opts.ProfileDefault)
		res.ProjectSource = "profile"
	}

	return res, nil
}
