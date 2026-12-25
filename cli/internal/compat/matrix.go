package compat

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"slices"
	"strings"
	"time"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/fsutil"
)

const (
	// ExitUnsupported 表示目标服务端不支持当前 CLI 命令所需的能力。
	ExitUnsupported = 3

	// CurrentCLISupportedAPIVersion 表示当前 CLI 完整支持的最高服务端 API 版本。
	CurrentCLISupportedAPIVersion = 2

	defaultCacheTTL = 5 * time.Minute
)

// 已知服务端能力标识符（与后端 ServerMeta.CurrentCapabilities 保持一致）。
const (
	CapLinksExtensible            = "links.extensible"
	CapLinksDagCrossType          = "links.dag_cross_type"
	CapJqlLinkedIssuesDirectional = "jql.linked_issues_directional"
	CapStarMapConstellation       = "starmap.constellation"
	CapTasksParentKey             = "tasks.parent_key"
	CapWorkspaces                 = "workspaces"
)

// Policy 控制服务端缺少能力时的处理策略。
type Policy int

const (
	PolicyHardError Policy = iota
	PolicyDegradeWithWarning
)

// Requirement 描述某条 CLI 命令对服务端能力的要求。
type Requirement struct {
	Capability     string
	MinAPIVersion  int
	Policy         Policy
	Command        string
	DegradeMessage string
}

// MatrixEntry 描述一条能力矩阵记录，供 `atlas compat` 展示。
type MatrixEntry struct {
	Capability    string   `json:"capability" yaml:"capability"`
	MinAPIVersion int      `json:"minApiVersion" yaml:"minApiVersion"`
	Commands      []string `json:"commands" yaml:"commands"`
	Supported     bool     `json:"supported" yaml:"supported"`
}

// ServerProfile 记录探测到的服务端版本与能力快照。
type ServerProfile struct {
	APIURL        string    `json:"apiUrl" yaml:"apiUrl"`
	Service       string    `json:"service" yaml:"service"`
	Version       string    `json:"version" yaml:"version"`
	Commit        string    `json:"commit" yaml:"commit"`
	APIVersion    int       `json:"apiVersion" yaml:"apiVersion"`
	MinCLIVersion string    `json:"minCliVersion" yaml:"minCliVersion"`
	Capabilities  []string  `json:"capabilities" yaml:"capabilities"`
	Legacy        bool      `json:"legacy" yaml:"legacy"`
	FetchedAt     time.Time `json:"fetchedAt" yaml:"fetchedAt"`
}

// HasCapability 判断服务端是否声明了指定能力。
func (p *ServerProfile) HasCapability(capability string) bool {
	if p == nil || capability == "" {
		return false
	}
	return slices.Contains(p.Capabilities, capability)
}

// UnsupportedError 表示服务端缺少必需能力，退出码固定为 ExitUnsupported (3)。
type UnsupportedError struct {
	Feature            string `json:"feature"`
	Command            string `json:"command"`
	ServerURL          string `json:"serverUrl"`
	ServerVersion      string `json:"serverVersion"`
	ServerAPIVersion   int    `json:"serverApiVersion"`
	RequiredAPIVersion int    `json:"requiredApiVersion"`
	LegacyDetected     bool   `json:"legacyDetected"`
	Hint               string `json:"hint"`
}

func (e *UnsupportedError) ExitCode() int {
	return ExitUnsupported
}

func (e *UnsupportedError) Error() string {
	ver := e.ServerVersion
	if ver == "" {
		ver = "unknown"
	}
	if e.LegacyDetected {
		return fmt.Sprintf(
			"当前服务端 (%s) 为旧版本（apiVersion=%d，未提供 /api/meta），不支持 %s 所需能力 %q（需要 apiVersion >= %d）。%s",
			e.ServerURL,
			e.ServerAPIVersion,
			e.Command,
			e.Feature,
			e.RequiredAPIVersion,
			e.Hint,
		)
	}
	return fmt.Sprintf(
		"当前服务端 (%s, version=%s, apiVersion=%d) 不支持 %s 所需能力 %q（需要 apiVersion >= %d）。%s",
		e.ServerURL,
		ver,
		e.ServerAPIVersion,
		e.Command,
		e.Feature,
		e.RequiredAPIVersion,
		e.Hint,
	)
}

// KnownCapabilities 返回内置能力矩阵定义。
func KnownCapabilities(profile *ServerProfile) []MatrixEntry {
	entries := []MatrixEntry{
		{
			Capability:    CapWorkspaces,
			MinAPIVersion: 1,
			Commands:      []string{"atlas workspace", "--workspace"},
		},
		{
			Capability:    CapTasksParentKey,
			MinAPIVersion: 2,
			Commands:      []string{"atlas view", "atlas create --parent", "atlas get tasks --fields parent"},
		},
		{
			Capability:    CapLinksExtensible,
			MinAPIVersion: 2,
			Commands:      []string{"atlas get link-types", "atlas link", "atlas unlink"},
		},
		{
			Capability:    CapLinksDagCrossType,
			MinAPIVersion: 2,
			Commands:      []string{"atlas link (DAG cycle guard)"},
		},
		{
			Capability:    CapJqlLinkedIssuesDirectional,
			MinAPIVersion: 2,
			Commands:      []string{"atlas query --jql linkedIssues(...)"},
		},
		{
			Capability:    CapStarMapConstellation,
			MinAPIVersion: 2,
			Commands:      []string{"atlas graph", "atlas starmap"},
		},
	}
	for i := range entries {
		if profile != nil {
			entries[i].Supported = profile.HasCapability(entries[i].Capability)
		}
	}
	return entries
}

var safeProfileRe = regexp.MustCompile(`[^a-zA-Z0-9._-]+`)

func cacheFilePath(configDir, profileName string) string {
	if strings.TrimSpace(configDir) == "" {
		return ""
	}
	safe := safeProfileRe.ReplaceAllString(strings.TrimSpace(profileName), "_")
	if safe == "" {
		safe = "default"
	}
	return filepath.Join(configDir, fmt.Sprintf("meta-cache-%s.json", safe))
}

func loadCache(path, expectedURL string, now time.Time) *ServerProfile {
	if path == "" {
		return nil
	}
	raw, err := os.ReadFile(path)
	if err != nil {
		return nil
	}
	var cached ServerProfile
	if err := json.Unmarshal(raw, &cached); err != nil {
		return nil
	}
	if !strings.EqualFold(strings.TrimRight(cached.APIURL, "/"), strings.TrimRight(expectedURL, "/")) {
		return nil
	}
	if cached.FetchedAt.IsZero() || now.Sub(cached.FetchedAt) > defaultCacheTTL {
		return nil
	}
	return &cached
}

func saveCache(path string, profile *ServerProfile) {
	if path == "" || profile == nil {
		return
	}
	raw, err := json.Marshal(profile)
	if err != nil {
		return
	}
	_ = fsutil.WriteFileAtomic(path, raw, 0o600)
}

// Probe 探测服务端 /api/meta，带 per-profile 本地缓存与旧版 404 降级识别。
func Probe(ctx context.Context, client *api.AtlasClient, configDir, profileName string, forceRefresh bool) (*ServerProfile, error) {
	now := time.Now().UTC()
	cachePath := cacheFilePath(configDir, profileName)
	if !forceRefresh {
		if cached := loadCache(cachePath, client.BaseURL(), now); cached != nil {
			return cached, nil
		}
	}

	meta, err := client.GetMeta(ctx)
	if err != nil {
		var apiErr *api.APIError
		if errors.As(err, &apiErr) && apiErr.StatusCode == 404 {
			legacy := &ServerProfile{
				APIURL:        client.BaseURL(),
				Service:       "Noa.Atlas",
				Version:       "legacy",
				Commit:        "unknown",
				APIVersion:    1,
				MinCLIVersion: "0.1.0",
				Capabilities:  []string{},
				Legacy:        true,
				FetchedAt:     now,
			}
			saveCache(cachePath, legacy)
			return legacy, nil
		}
		return nil, err
	}

	caps := make([]string, len(meta.Capabilities))
	copy(caps, meta.Capabilities)
	slices.Sort(caps)

	profile := &ServerProfile{
		APIURL:        client.BaseURL(),
		Service:       meta.Service,
		Version:       meta.Version,
		Commit:        meta.Commit,
		APIVersion:    int(meta.ApiVersion),
		MinCLIVersion: meta.MinCliVersion,
		Capabilities:  caps,
		Legacy:        false,
		FetchedAt:     now,
	}
	saveCache(cachePath, profile)
	return profile, nil
}

// Check 校验服务端能力快照是否满足命令要求。
func Check(profile *ServerProfile, req Requirement) (degraded bool, warning string, err error) {
	if profile == nil {
		return false, "", nil
	}
	ok := true
	if req.Capability != "" {
		ok = profile.HasCapability(req.Capability)
	}
	if ok && req.MinAPIVersion > 0 && profile.APIVersion < req.MinAPIVersion {
		ok = false
	}
	if ok {
		return false, "", nil
	}

	if req.Policy == PolicyDegradeWithWarning {
		msg := req.DegradeMessage
		if msg == "" {
			msg = fmt.Sprintf("警告：服务端（apiVersion=%d）不支持能力 %q，已降级执行。", profile.APIVersion, req.Capability)
		}
		return true, msg, nil
	}

	return false, "", &UnsupportedError{
		Feature:            req.Capability,
		Command:            req.Command,
		ServerURL:          profile.APIURL,
		ServerVersion:      profile.Version,
		ServerAPIVersion:   profile.APIVersion,
		RequiredAPIVersion: req.MinAPIVersion,
		LegacyDetected:     profile.Legacy,
		Hint:               "请升级服务端，或运行 `atlas compat` 查看当前实例的能力矩阵。",
	}
}
