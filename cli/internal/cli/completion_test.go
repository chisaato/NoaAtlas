package cli_test

import (
	"net/http"
	"net/http/httptest"
	"net/http/httputil"
	"net/url"
	"strings"
	"sync/atomic"
	"testing"
)

func TestCompletionScripts(t *testing.T) {
	cases := []struct {
		shell string
		want  string
	}{
		{shell: "bash", want: "__start_atlas"},
		{shell: "zsh", want: "#compdef atlas"},
		{shell: "fish", want: "complete -c atlas"},
		{shell: "powershell", want: "Register-ArgumentCompleter"},
	}

	for _, tc := range cases {
		t.Run(tc.shell, func(t *testing.T) {
			out, err := runCLI(t, []string{"completion", tc.shell}, nil)
			if err != nil {
				t.Fatalf("atlas completion %s failed: %v", tc.shell, err)
			}
			if !strings.Contains(out, tc.want) {
				t.Fatalf("expected %s completion script to contain %q, got:\n%s", tc.shell, tc.want, out[:min(len(out), 300)])
			}
		})
	}

	if _, err := runCLI(t, []string{"completion", "tcsh"}, nil); err == nil {
		t.Fatalf("expected unsupported shell to fail")
	}
}

func TestDynamicCompletionsAllEntities(t *testing.T) {
	mock := newMockContractServer(t)
	setupTestEnv(t, mock.server.URL)
	t.Setenv("XDG_CACHE_HOME", t.TempDir())

	// Task Key 补全覆盖所有任务动词
	taskCmds := [][]string{
		{"__complete", "get", "t", "NOA"},
		{"__complete", "describe", "task", "NOA"},
		{"__complete", "view", "NOA"},
		{"__complete", "edit", "NOA"},
		{"__complete", "mv", "NOA"},
		{"__complete", "assign", "NOA"},
		{"__complete", "comment", "NOA"},
		{"__complete", "patch", "NOA"},
		{"__complete", "export", "NOA"},
	}
	for _, args := range taskCmds {
		out, err := runCLI(t, args, nil)
		if err != nil {
			t.Fatalf("%v failed: %v", args, err)
		}
		if !strings.Contains(out, "NOA-42\tImplement Ticket 04") {
			t.Fatalf("%v expected NOA-42 with title hint, got:\n%s", args, out)
		}
		if !strings.Contains(out, ":4") {
			t.Fatalf("%v expected ShellCompDirectiveNoFileComp (:4), got:\n%s", args, out)
		}
	}

	// Project Key (--project / -p)
	for _, args := range [][]string{
		{"__complete", "get", "t", "--project", "N"},
		{"__complete", "create", "-p", "N"},
		{"__complete", "export", "--project", "N"},
	} {
		out, err := runCLI(t, args, nil)
		if err != nil {
			t.Fatalf("%v failed: %v", args, err)
		}
		if !strings.Contains(out, "NOA\tNoaAtlas Core") {
			t.Fatalf("%v expected NOA project completion, got:\n%s", args, out)
		}
	}

	// Saved View 名称
	for _, args := range [][]string{
		{"__complete", "get", "views", ""},
		{"__complete", "export", "--view", ""},
	} {
		out, err := runCLI(t, args, nil)
		if err != nil {
			t.Fatalf("%v failed: %v", args, err)
		}
		if !strings.Contains(out, "Ready Work\tisReady = true") {
			t.Fatalf("%v expected Saved View completion, got:\n%s", args, out)
		}
	}

	// Cycle 名称 (--cycle 与 get cycles)
	for _, args := range [][]string{
		{"__complete", "get", "t", "--cycle", "Sprint"},
		{"__complete", "create", "--cycle", "Sprint"},
		{"__complete", "get", "cycles", "Sprint"},
	} {
		out, err := runCLI(t, args, nil)
		if err != nil {
			t.Fatalf("%v failed: %v", args, err)
		}
		if !strings.Contains(out, "Sprint 1") {
			t.Fatalf("%v expected Sprint 1 cycle completion, got:\n%s", args, out)
		}
	}

	// Workflow State (mv 第二参数)
	out, err := runCLI(t, []string{"__complete", "mv", "NOA-42", "In"}, nil)
	if err != nil {
		t.Fatalf("mv state completion failed: %v", err)
	}
	if !strings.Contains(out, "In Progress\tActive") {
		t.Fatalf("expected In Progress state completion, got:\n%s", out)
	}

	// Assignee 用户名 (assign 第二参数)
	out, err = runCLI(t, []string{"__complete", "assign", "NOA-42", "al"}, nil)
	if err != nil {
		t.Fatalf("assign user completion failed: %v", err)
	}
	if !strings.Contains(out, "alice\tAlice Chen") {
		t.Fatalf("expected alice assignee completion, got:\n%s", out)
	}
}

func TestCompletionCacheInvalidatedOnWrite(t *testing.T) {
	mock := newMockContractServer(t)
	target, err := url.Parse(mock.server.URL)
	if err != nil {
		t.Fatalf("parse url: %v", err)
	}

	var taskListHits atomic.Int32
	proxy := httputil.NewSingleHostReverseProxy(target)
	countingSrv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Method == http.MethodGet && r.URL.Path == "/api/tasks" {
			taskListHits.Add(1)
		}
		proxy.ServeHTTP(w, r)
	}))
	defer countingSrv.Close()

	setupTestEnv(t, countingSrv.URL)
	t.Setenv("XDG_CACHE_HOME", t.TempDir())

	// 第 1 次补全 -> 访问服务端
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("first completion failed: %v", err)
	}
	if taskListHits.Load() != 1 {
		t.Fatalf("expected 1 GET /api/tasks call, got %d", taskListHits.Load())
	}

	// 第 2 次补全 -> 命中缓存
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("second completion failed: %v", err)
	}
	if taskListHits.Load() != 1 {
		t.Fatalf("expected cache hit (still 1 call), got %d", taskListHits.Load())
	}

	// 执行写操作 -> 触发 WriteHook 清空当前 profile 缓存
	if _, err := runCLI(t, []string{"mv", "NOA-42", "In Progress"}, nil); err != nil {
		t.Fatalf("mv failed: %v", err)
	}

	// 第 3 次补全 -> 缓存已失效，应重新请求服务端
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("third completion failed: %v", err)
	}
	if taskListHits.Load() != 2 {
		t.Fatalf("expected cache invalidation after write (2 calls), got %d", taskListHits.Load())
	}
}

func TestCompletionCacheTTLAndClearCache(t *testing.T) {
	mock := newMockContractServer(t)
	target, err := url.Parse(mock.server.URL)
	if err != nil {
		t.Fatalf("parse url: %v", err)
	}

	var taskListHits atomic.Int32
	proxy := httputil.NewSingleHostReverseProxy(target)
	countingSrv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Method == http.MethodGet && r.URL.Path == "/api/tasks" {
			taskListHits.Add(1)
		}
		proxy.ServeHTTP(w, r)
	}))
	defer countingSrv.Close()

	setupTestEnv(t, countingSrv.URL)
	t.Setenv("XDG_CACHE_HOME", t.TempDir())

	// ATLAS_COMPLETION_CACHE_TTL=0s disables cache.
	t.Setenv("ATLAS_COMPLETION_CACHE_TTL", "0s")
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("first completion (ttl=0s) failed: %v", err)
	}
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("second completion (ttl=0s) failed: %v", err)
	}
	if taskListHits.Load() != 2 {
		t.Fatalf("expected TTL=0s to bypass cache (2 calls), got %d", taskListHits.Load())
	}

	// Re-enable cache with 60s TTL and test clear-cache.
	taskListHits.Store(0)
	t.Setenv("ATLAS_COMPLETION_CACHE_TTL", "60s")
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("warm cache failed: %v", err)
	}
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("cached completion failed: %v", err)
	}
	if taskListHits.Load() != 1 {
		t.Fatalf("expected cache hit with TTL=60s (1 call), got %d", taskListHits.Load())
	}

	if _, err := runCLI(t, []string{"completion", "clear-cache"}, nil); err != nil {
		t.Fatalf("completion clear-cache failed: %v", err)
	}
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("post-clear completion failed: %v", err)
	}
	if taskListHits.Load() != 2 {
		t.Fatalf("expected cache miss after clear-cache (2 calls), got %d", taskListHits.Load())
	}

	if _, err := runCLI(t, []string{"completion", "clear-cache", "--all"}, nil); err != nil {
		t.Fatalf("completion clear-cache --all failed: %v", err)
	}
	if _, err := runCLI(t, []string{"__complete", "edit", "NOA"}, nil); err != nil {
		t.Fatalf("post-clear-all completion failed: %v", err)
	}
	if taskListHits.Load() != 3 {
		t.Fatalf("expected cache miss after clear-cache --all (3 calls), got %d", taskListHits.Load())
	}
}
