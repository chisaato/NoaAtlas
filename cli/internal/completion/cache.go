package completion

import (
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"time"
)

const (
	// DefaultTTL 是动态补全本地缓存的默认生存期。
	DefaultTTL = 30 * time.Second
	// DefaultTimeout 是单次动态补全远端请求的硬超时上限。
	DefaultTimeout = 800 * time.Millisecond
	// DefaultMaxResults 是单次补全返回的候选上限，避免大工作区卡顿。
	DefaultMaxResults = 50
	// defaultMaxDescriptionRunes 控制 fzf/shell 展示描述的简短长度。
	defaultMaxDescriptionRunes = 80
)

var unsafeSegmentChars = regexp.MustCompile(`[^a-zA-Z0-9._-]+`)

// Entry 表示一条动态补全候选及其可选描述。
type Entry struct {
	Value       string `json:"value"`
	Description string `json:"description,omitempty"`
}

type cacheRecord struct {
	ExpiresAt time.Time `json:"expiresAt"`
	Entries   []Entry   `json:"entries"`
}

// Cache 提供按 CLI Profile 隔离的本地短命补全缓存。
type Cache struct {
	dir string
	ttl time.Duration
	now func() time.Time
}

// Dir 返回遵循 XDG 规范的补全缓存根目录（$XDG_CACHE_HOME/atlas/completion 或 ~/.cache/atlas/completion）。
func Dir() (string, error) {
	if xdg := strings.TrimSpace(os.Getenv("XDG_CACHE_HOME")); xdg != "" {
		return filepath.Join(xdg, "atlas", "completion"), nil
	}
	home, err := os.UserHomeDir()
	if err != nil {
		return "", fmt.Errorf("无法确定用户主目录: %w", err)
	}
	return filepath.Join(home, ".cache", "atlas", "completion"), nil
}

// ProfileDir 返回指定 CLI Profile 对应的独立缓存子目录。
func ProfileDir(baseDir, profile string) string {
	safe := unsafeSegmentChars.ReplaceAllString(strings.TrimSpace(profile), "_")
	if safe == "" {
		safe = "default"
	}
	return filepath.Join(baseDir, safe)
}

// NewCache 创建一个基于本地目录的短命缓存实例；ttl <= 0 时使用 DefaultTTL。
func NewCache(baseDir string, ttl time.Duration) *Cache {
	if ttl <= 0 {
		ttl = DefaultTTL
	}
	return &Cache{
		dir: baseDir,
		ttl: ttl,
		now: time.Now,
	}
}

// WithClock 覆盖时钟函数（主要用于测试 TTL 过期）。
func (c *Cache) WithClock(fn func() time.Time) *Cache {
	if fn != nil {
		c.now = fn
	}
	return c
}

// Get 读取未过期的缓存条目；不存在、过期或损坏时返回 false。
func (c *Cache) Get(profile, key string) ([]Entry, bool) {
	if c == nil || c.dir == "" {
		return nil, false
	}
	path := c.entryPath(profile, key)
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, false
	}
	var rec cacheRecord
	if err := json.Unmarshal(data, &rec); err != nil {
		return nil, false
	}
	if !c.now().Before(rec.ExpiresAt) {
		return nil, false
	}
	out := make([]Entry, len(rec.Entries))
	copy(out, rec.Entries)
	return out, true
}

// Set 原子写入指定 Profile 与 key 的缓存条目。
func (c *Cache) Set(profile, key string, entries []Entry) error {
	if c == nil || c.dir == "" {
		return nil
	}
	pDir := ProfileDir(c.dir, profile)
	if err := os.MkdirAll(pDir, 0o700); err != nil {
		return err
	}
	rec := cacheRecord{
		ExpiresAt: c.now().Add(c.ttl),
		Entries:   entries,
	}
	data, err := json.Marshal(rec)
	if err != nil {
		return err
	}
	path := c.entryPath(profile, key)
	tmpPath := fmt.Sprintf("%s.%d.tmp", path, os.Getpid())
	if err := os.WriteFile(tmpPath, data, 0o600); err != nil {
		return err
	}
	if err := os.Rename(tmpPath, path); err != nil {
		_ = os.Remove(tmpPath)
		return err
	}
	return nil
}

// InvalidateProfile 删除指定 Profile 的所有补全缓存文件。
func (c *Cache) InvalidateProfile(profile string) error {
	if c == nil || c.dir == "" {
		return nil
	}
	pDir := ProfileDir(c.dir, profile)
	if err := os.RemoveAll(pDir); err != nil && !os.IsNotExist(err) {
		return err
	}
	return nil
}

// ClearAll 清空缓存根目录下的所有 Profile 缓存。
func (c *Cache) ClearAll() error {
	if c == nil || c.dir == "" {
		return nil
	}
	if err := os.RemoveAll(c.dir); err != nil && !os.IsNotExist(err) {
		return err
	}
	return nil
}

func (c *Cache) entryPath(profile, key string) string {
	sum := sha256.Sum256([]byte(key))
	filename := hex.EncodeToString(sum[:16]) + ".json"
	return filepath.Join(ProfileDir(c.dir, profile), filename)
}

// FilterPrefix 按大小写不敏感前缀过滤候选并限制返回数量上限。
func FilterPrefix(entries []Entry, prefix string, limit int) []Entry {
	if limit <= 0 {
		limit = DefaultMaxResults
	}
	needle := strings.ToLower(strings.TrimSpace(prefix))
	out := make([]Entry, 0, min(len(entries), limit))
	for _, e := range entries {
		if strings.TrimSpace(e.Value) == "" {
			continue
		}
		if needle != "" && !strings.HasPrefix(strings.ToLower(e.Value), needle) {
			continue
		}
		out = append(out, e)
		if len(out) >= limit {
			break
		}
	}
	return out
}

// FormatCandidates 将候选序列化为对 Cobra / fzf / fzf-tab 友好的 "value\tdescription" 格式。
func FormatCandidates(entries []Entry) []string {
	out := make([]string, 0, len(entries))
	for _, e := range entries {
		val := strings.TrimSpace(e.Value)
		if val == "" {
			continue
		}
		desc := sanitizeDescription(e.Description)
		if desc == "" {
			out = append(out, val)
			continue
		}
		out = append(out, val+"\t"+desc)
	}
	return out
}

func sanitizeDescription(raw string) string {
	replaced := strings.NewReplacer("\t", " ", "\r", " ", "\n", " ").Replace(raw)
	collapsed := strings.Join(strings.Fields(replaced), " ")
	runes := []rune(collapsed)
	if len(runes) > defaultMaxDescriptionRunes {
		return string(runes[:defaultMaxDescriptionRunes-1]) + "…"
	}
	return collapsed
}
