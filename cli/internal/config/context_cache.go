package config

import (
	"encoding/json"
	"os"
	"strings"
	"time"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/fsutil"
)

const (
	// ContextCacheSchemaVersion 是本地上下文缓存文件的 Schema 版本。
	ContextCacheSchemaVersion = 1
	// DefaultContextCacheTTL 是 atlas context 本地缓存的默认有效期（5 分钟）。
	DefaultContextCacheTTL = 5 * time.Minute
)

// ContextCacheFile 存储单个 profile 下按 workspace 隔离的项目列表缓存。
type ContextCacheFile struct {
	Version    int                                   `json:"version"`
	Workspaces map[string]ContextCacheWorkspaceEntry `json:"workspaces"`
}

// ContextCacheWorkspaceEntry 表示某个 workspace 下的项目列表缓存快照。
type ContextCacheWorkspaceEntry struct {
	FetchedAt  time.Time             `json:"fetchedAt"`
	TTLSeconds int                   `json:"ttlSeconds"`
	Projects   []api.ProjectResponse `json:"projects"`
}

// ContextCache 提供按 profile + workspace 隔离的本地 TTL 缓存读写与失效。
type ContextCache struct {
	dir string
	ttl time.Duration
	now func() time.Time
}

// NewContextCache 创建本地上下文缓存实例；ttl <= 0 时使用 DefaultContextCacheTTL。
func NewContextCache(configDir string, ttl time.Duration) *ContextCache {
	if ttl <= 0 {
		ttl = DefaultContextCacheTTL
	}
	return &ContextCache{
		dir: configDir,
		ttl: ttl,
		now: time.Now,
	}
}

// WithClock 覆盖当前时间获取函数（用于单测验证 TTL 过期）。
func (c *ContextCache) WithClock(fn func() time.Time) *ContextCache {
	if fn != nil {
		c.now = fn
	}
	return c
}

func normalizeCacheWorkspaceKey(workspace string) string {
	trimmed := strings.TrimSpace(workspace)
	if trimmed == "" {
		return "_default"
	}
	return trimmed
}

// Get 读取指定 profile + workspace 的缓存条目。
// fresh 为 true 表示命中且未过期；exists 为 true 但 fresh 为 false 表示缓存已过期（可供离线优雅降级）。
func (c *ContextCache) Get(profile, workspace string) (entry ContextCacheWorkspaceEntry, exists bool, fresh bool) {
	if c == nil || strings.TrimSpace(c.dir) == "" {
		return ContextCacheWorkspaceEntry{}, false, false
	}
	path := ContextCachePath(c.dir, profile)
	data, err := os.ReadFile(path)
	if err != nil {
		return ContextCacheWorkspaceEntry{}, false, false
	}
	var file ContextCacheFile
	if err := json.Unmarshal(data, &file); err != nil {
		return ContextCacheWorkspaceEntry{}, false, false
	}
	if file.Version != ContextCacheSchemaVersion || file.Workspaces == nil {
		return ContextCacheWorkspaceEntry{}, false, false
	}
	wsKey := normalizeCacheWorkspaceKey(workspace)
	rec, ok := file.Workspaces[wsKey]
	if !ok {
		return ContextCacheWorkspaceEntry{}, false, false
	}
	ttl := c.ttl
	if rec.TTLSeconds > 0 {
		ttl = time.Duration(rec.TTLSeconds) * time.Second
	}
	isFresh := !rec.FetchedAt.IsZero() && c.now().Before(rec.FetchedAt.Add(ttl))
	return rec, true, isFresh
}

// Set 原子更新指定 profile + workspace 的项目列表缓存。
func (c *ContextCache) Set(profile, workspace string, projects []api.ProjectResponse) error {
	if c == nil || strings.TrimSpace(c.dir) == "" {
		return nil
	}
	path := ContextCachePath(c.dir, profile)
	lockPath := path + ".lock"
	return fsutil.WithFileLock(lockPath, func() error {
		file := ContextCacheFile{
			Version:    ContextCacheSchemaVersion,
			Workspaces: map[string]ContextCacheWorkspaceEntry{},
		}
		if raw, err := os.ReadFile(path); err == nil {
			var existing ContextCacheFile
			if json.Unmarshal(raw, &existing) == nil && existing.Version == ContextCacheSchemaVersion && existing.Workspaces != nil {
				file = existing
			}
		}

		wsKey := normalizeCacheWorkspaceKey(workspace)
		copied := make([]api.ProjectResponse, len(projects))
		copy(copied, projects)
		file.Workspaces[wsKey] = ContextCacheWorkspaceEntry{
			FetchedAt:  c.now().UTC(),
			TTLSeconds: int(c.ttl.Seconds()),
			Projects:   copied,
		}

		encoded, err := json.MarshalIndent(file, "", "  ")
		if err != nil {
			return err
		}
		encoded = append(encoded, '\n')
		return fsutil.WriteFileAtomic(path, encoded, 0o600)
	})
}

// Invalidate 删除指定 profile 的本地上下文缓存文件。
func (c *ContextCache) Invalidate(profile string) error {
	if c == nil || strings.TrimSpace(c.dir) == "" {
		return nil
	}
	path := ContextCachePath(c.dir, profile)
	if err := os.Remove(path); err != nil && !os.IsNotExist(err) {
		return err
	}
	return nil
}
