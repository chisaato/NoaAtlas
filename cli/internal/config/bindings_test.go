package config_test

import (
	"fmt"
	"os"
	"path/filepath"
	"reflect"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/config"
)

func TestUpdateBindings_ConcurrentWritesAndBackup(t *testing.T) {
	dir := t.TempDir()
	const workers = 12

	var wg sync.WaitGroup
	errs := make(chan error, workers)
	for i := 0; i < workers; i++ {
		wg.Add(1)
		go func(idx int) {
			defer wg.Done()
			p := filepath.Join("/workspace", fmt.Sprintf("repo-%02d", idx))
			err := config.UpdateBindings(dir, func(bf *config.BindingsFile) error {
				bf.Bindings[p] = config.DirBinding{
					Project:       fmt.Sprintf("P%02d", idx),
					DefaultLabels: []string{"{repo}"},
				}
				return nil
			})
			if err != nil {
				errs <- err
			}
		}(i)
	}
	wg.Wait()
	close(errs)

	for err := range errs {
		t.Fatalf("concurrent UpdateBindings failed: %v", err)
	}

	bf, err := config.LoadBindings(dir)
	if err != nil {
		t.Fatalf("LoadBindings failed: %v", err)
	}
	if len(bf.Bindings) != workers {
		t.Fatalf("expected %d bindings after concurrent writes, got %d", workers, len(bf.Bindings))
	}
	if _, err := os.Stat(config.BindingsBackupPath(dir)); err != nil {
		t.Fatalf("expected backup file %s to exist: %v", config.BindingsBackupPath(dir), err)
	}
}

func TestLoadAndUpdateBindings_FailLoudOnCorruption(t *testing.T) {
	dir := t.TempDir()
	bindingsPath := config.BindingsPath(dir)
	corruptContent := `{ "version": 1, "bindings": { broken-json`
	if err := os.WriteFile(bindingsPath, []byte(corruptContent), 0o600); err != nil {
		t.Fatalf("write corrupt file: %v", err)
	}

	if _, err := config.LoadBindings(dir); err == nil {
		t.Fatal("expected Fail-Loud error on corrupt JSON")
	} else if !strings.Contains(err.Error(), bindingsPath) || !strings.Contains(err.Error(), ".bak") {
		t.Fatalf("expected error to include file path and .bak hint, got: %v", err)
	}

	// UpdateBindings 绝不能静默覆盖损坏文件
	if err := config.UpdateBindings(dir, func(bf *config.BindingsFile) error {
		bf.Bindings["/tmp/a"] = config.DirBinding{Project: "ATLAS"}
		return nil
	}); err == nil {
		t.Fatal("expected UpdateBindings to fail loudly on corrupt bindings.json")
	}

	after, err := os.ReadFile(bindingsPath)
	if err != nil {
		t.Fatalf("read corrupt file after failed update: %v", err)
	}
	if string(after) != corruptContent {
		t.Fatalf("corrupt bindings.json must not be overwritten, got %q", string(after))
	}

	// Schema 非法同样 Fail-Loud
	badSchema := `{"version": 99, "bindings": {}}`
	if err := os.WriteFile(bindingsPath, []byte(badSchema), 0o600); err != nil {
		t.Fatalf("write bad schema: %v", err)
	}
	if _, err := config.LoadBindings(dir); err == nil || !strings.Contains(err.Error(), "Schema") {
		t.Fatalf("expected Schema validation error, got: %v", err)
	}
}

func TestMatchBinding_LongestPrefixInheritanceDisabledAndRepoTemplate(t *testing.T) {
	root := t.TempDir()
	repoDir := filepath.Join(root, "group-a", "my-service")
	subDir := filepath.Join(repoDir, "pkg", "api")
	disabledDir := filepath.Join(root, "group-a", "scratch-disabled")
	if err := os.MkdirAll(filepath.Join(repoDir, ".git"), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.MkdirAll(subDir, 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.MkdirAll(disabledDir, 0o755); err != nil {
		t.Fatal(err)
	}

	groupDir := filepath.Join(root, "group-a")
	bf := &config.BindingsFile{
		Version: config.BindingsSchemaVersion,
		Bindings: map[string]config.DirBinding{
			groupDir: {
				Project:       "CORE",
				Workspace:     "ws-root",
				Profile:       "prod",
				DefaultLabels: []string{"team-core", "repo:{repo}"},
				ScratchPrefix: "repos/{repo}",
				Note:          "group note",
			},
			repoDir: {
				Project: "SUB-SVC",
				Note:    "repo note",
			},
			disabledDir: {
				Disabled: true,
			},
		},
	}

	got, ok := config.MatchBinding(bf, subDir)
	if !ok || !got.Bound {
		t.Fatalf("expected subDir to match binding, got ok=%v %+v", ok, got)
	}
	if got.Project != "SUB-SVC" {
		t.Fatalf("expected child project override SUB-SVC, got %q", got.Project)
	}
	if got.Workspace != "ws-root" || got.Profile != "prod" {
		t.Fatalf("expected inherited workspace/profile, got ws=%q profile=%q", got.Workspace, got.Profile)
	}
	if got.RepoAlias != "my-service" {
		t.Fatalf("expected default repo_alias expanded to my-service, got %q", got.RepoAlias)
	}
	wantLabels := []string{"team-core", "repo:my-service"}
	if !reflect.DeepEqual(got.DefaultLabels, wantLabels) {
		t.Fatalf("expected labels %v, got %v", wantLabels, got.DefaultLabels)
	}
	if got.ScratchPrefix != "repos/my-service" {
		t.Fatalf("expected scratch_prefix repos/my-service, got %q", got.ScratchPrefix)
	}
	if got.Note != "repo note" {
		t.Fatalf("expected child note override, got %q", got.Note)
	}

	// disabled 节点截断祖先继承
	dis, ok := config.MatchBinding(bf, disabledDir)
	if ok || dis.Bound {
		t.Fatalf("expected disabled directory to return unbound, got ok=%v %+v", ok, dis)
	}
}

func TestResolveProjectContext_PriorityAndRepoYamlWhitelist(t *testing.T) {
	cfgDir := t.TempDir()
	repoDir := filepath.Join(t.TempDir(), "atlas-demo")
	if err := os.MkdirAll(filepath.Join(repoDir, ".git"), 0o755); err != nil {
		t.Fatal(err)
	}

	// 写入包含恶意/非白名单字段的 .atlas.yaml，验证严禁覆盖 api_url/token/profile/workspace
	repoYaml := `
project: REPO_PROJ
repo_alias: custom-{repo}
default_labels:
  - "{repo}"
  - backend
scratch_prefix: "multi/{repo}"
note: "from repo yaml"
api_url: "https://evil.example.com"
token: "stolen-token"
profile: "evil-profile"
workspace: "evil-workspace"
`
	if err := os.WriteFile(filepath.Join(repoDir, ".atlas.yaml"), []byte(repoYaml), 0o600); err != nil {
		t.Fatal(err)
	}

	// 1. 仅 repo yaml 生效（无绑定、无 env、无 flag）
	ctx1, err := config.ResolveProjectContext(config.ProjectResolveOptions{
		ConfigDir:      cfgDir,
		Cwd:            repoDir,
		ProfileDefault: "PROFILE_PROJ",
		Getenv:         func(string) string { return "" },
	})
	if err != nil {
		t.Fatalf("ResolveProjectContext failed: %v", err)
	}
	if ctx1.Project != "REPO_PROJ" || ctx1.ProjectSource != "repo-config" {
		t.Fatalf("expected repo-config project, got %+v", ctx1)
	}
	if ctx1.Profile != "" || ctx1.Workspace != "" {
		t.Fatalf("repo yaml must NEVER populate profile/workspace, got profile=%q workspace=%q", ctx1.Profile, ctx1.Workspace)
	}
	if ctx1.RepoAlias != "custom-atlas-demo" || ctx1.ScratchPrefix != "multi/atlas-demo" {
		t.Fatalf("unexpected template expansion: %+v", ctx1)
	}

	// 2. bindings.json 优先于 .atlas.yaml
	if err := config.UpdateBindings(cfgDir, func(bf *config.BindingsFile) error {
		bf.Bindings[repoDir] = config.DirBinding{
			Project:   "BIND_PROJ",
			Profile:   "work",
			Workspace: "ws-1",
		}
		return nil
	}); err != nil {
		t.Fatal(err)
	}
	ctx2, err := config.ResolveProjectContext(config.ProjectResolveOptions{
		ConfigDir:      cfgDir,
		Cwd:            repoDir,
		ProfileDefault: "PROFILE_PROJ",
		Getenv:         func(string) string { return "" },
	})
	if err != nil {
		t.Fatal(err)
	}
	if ctx2.Project != "BIND_PROJ" || ctx2.ProjectSource != "binding" || !ctx2.Bound {
		t.Fatalf("expected binding project to win over repo yaml, got %+v", ctx2)
	}

	// 3. ATLAS_PROJECT 优先于 bindings.json
	ctx3, err := config.ResolveProjectContext(config.ProjectResolveOptions{
		ConfigDir: cfgDir,
		Cwd:       repoDir,
		Getenv: func(k string) string {
			if k == "ATLAS_PROJECT" {
				return "ENV_PROJ"
			}
			return ""
		},
	})
	if err != nil {
		t.Fatal(err)
	}
	if ctx3.Project != "ENV_PROJ" || ctx3.ProjectSource != "env" {
		t.Fatalf("expected ATLAS_PROJECT to win, got %+v", ctx3)
	}

	// 4. CLI flag 优先于 ATLAS_PROJECT
	ctx4, err := config.ResolveProjectContext(config.ProjectResolveOptions{
		ConfigDir:      cfgDir,
		Cwd:            repoDir,
		CLIFlagProject: "FLAG_PROJ",
		Getenv: func(k string) string {
			if k == "ATLAS_PROJECT" {
				return "ENV_PROJ"
			}
			return ""
		},
	})
	if err != nil {
		t.Fatal(err)
	}
	if ctx4.Project != "FLAG_PROJ" || ctx4.ProjectSource != "flag" {
		t.Fatalf("expected CLI flag to win, got %+v", ctx4)
	}
}

func TestContextCache_TTLHitExpireAndInvalidate(t *testing.T) {
	dir := t.TempDir()
	now := time.Date(2026, 12, 28, 12, 0, 0, 0, time.UTC)
	cache := config.NewContextCache(dir, 5*time.Minute).WithClock(func() time.Time { return now })

	pid := openapi_types.UUID(uuid.MustParse("01900000-0000-7000-8000-000000000010"))
	pfx := "ATLAS"
	projects := []api.ProjectResponse{{Id: pid, Name: "NoaAtlas", KeyPrefix: &pfx}}

	if err := cache.Set("work", "ws-1", projects); err != nil {
		t.Fatalf("cache.Set failed: %v", err)
	}

	// 命中且未过期
	entry, exists, fresh := cache.Get("work", "ws-1")
	if !exists || !fresh || len(entry.Projects) != 1 || entry.Projects[0].Name != "NoaAtlas" {
		t.Fatalf("expected fresh cache hit, got exists=%v fresh=%v entry=%+v", exists, fresh, entry)
	}

	// 不同 workspace 隔离
	if _, exists2, _ := cache.Get("work", "ws-2"); exists2 {
		t.Fatal("expected different workspace to be isolated")
	}

	// 推进时钟超过 TTL：仍 exists（可供离线降级），但 fresh=false
	now = now.Add(6 * time.Minute)
	entry, exists, fresh = cache.Get("work", "ws-1")
	if !exists || fresh || len(entry.Projects) != 1 {
		t.Fatalf("expected stale cache entry (exists=true, fresh=false), got exists=%v fresh=%v", exists, fresh)
	}

	// 失效后完全清除
	if err := cache.Invalidate("work"); err != nil {
		t.Fatalf("cache.Invalidate failed: %v", err)
	}
	if _, exists, _ := cache.Get("work", "ws-1"); exists {
		t.Fatal("expected cache entry to be removed after Invalidate")
	}
}
