package completion_test

import (
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/completion"
)

func TestCacheHitAndTTLExpiry(t *testing.T) {
	baseDir := t.TempDir()
	now := time.Date(2026, 12, 24, 10, 0, 0, 0, time.UTC)

	cache := completion.NewCache(baseDir, 30*time.Second).WithClock(func() time.Time {
		return now
	})

	want := []completion.Entry{
		{Value: "NOA-1", Description: "First task"},
		{Value: "NOA-2", Description: "Second task"},
	}

	if err := cache.Set("work", "tasks:noa", want); err != nil {
		t.Fatalf("Set failed: %v", err)
	}

	// 29s 后仍应命中缓存
	now = now.Add(29 * time.Second)
	got, ok := cache.Get("work", "tasks:noa")
	if !ok {
		t.Fatalf("expected cache hit before TTL expiry")
	}
	if len(got) != len(want) || got[0].Value != want[0].Value || got[0].Description != want[0].Description {
		t.Fatalf("unexpected cached entries: %+v", got)
	}

	// 超过 30s 后应过期
	now = now.Add(2 * time.Second)
	if _, ok := cache.Get("work", "tasks:noa"); ok {
		t.Fatalf("expected cache miss after TTL expiry")
	}
}

func TestCacheProfileIsolationAndInvalidation(t *testing.T) {
	baseDir := t.TempDir()
	cache := completion.NewCache(baseDir, 30*time.Second)

	workEntries := []completion.Entry{{Value: "WRK-1", Description: "Work task"}}
	personalEntries := []completion.Entry{{Value: "PER-1", Description: "Personal task"}}

	if err := cache.Set("work", "tasks:", workEntries); err != nil {
		t.Fatalf("Set work failed: %v", err)
	}
	if err := cache.Set("personal", "tasks:", personalEntries); err != nil {
		t.Fatalf("Set personal failed: %v", err)
	}

	gotWork, ok := cache.Get("work", "tasks:")
	if !ok || len(gotWork) != 1 || gotWork[0].Value != "WRK-1" {
		t.Fatalf("expected work entries, got %+v (ok=%v)", gotWork, ok)
	}
	gotPersonal, ok := cache.Get("personal", "tasks:")
	if !ok || len(gotPersonal) != 1 || gotPersonal[0].Value != "PER-1" {
		t.Fatalf("expected personal entries, got %+v (ok=%v)", gotPersonal, ok)
	}

	// 使 work profile 失效后不应影响 personal profile
	if err := cache.InvalidateProfile("work"); err != nil {
		t.Fatalf("InvalidateProfile failed: %v", err)
	}
	if _, ok := cache.Get("work", "tasks:"); ok {
		t.Fatalf("expected work cache to be invalidated")
	}
	if got, ok := cache.Get("personal", "tasks:"); !ok || len(got) != 1 || got[0].Value != "PER-1" {
		t.Fatalf("expected personal cache to remain intact, got %+v (ok=%v)", got, ok)
	}

	// ClearAll 应清空全部 profile
	if err := cache.ClearAll(); err != nil {
		t.Fatalf("ClearAll failed: %v", err)
	}
	if _, ok := cache.Get("personal", "tasks:"); ok {
		t.Fatalf("expected personal cache to be cleared")
	}
}

func TestCacheDirRespectsXDGCacheHome(t *testing.T) {
	tmp := t.TempDir()
	t.Setenv("XDG_CACHE_HOME", tmp)

	dir, err := completion.Dir()
	if err != nil {
		t.Fatalf("Dir failed: %v", err)
	}
	want := filepath.Join(tmp, "atlas", "completion")
	if dir != want {
		t.Fatalf("expected cache dir %q, got %q", want, dir)
	}

	cache := completion.NewCache(dir, 30*time.Second)
	if err := cache.Set("staging/eu", "projects", []completion.Entry{{Value: "NOA", Description: "Core"}}); err != nil {
		t.Fatalf("Set failed: %v", err)
	}
	if _, err := os.Stat(completion.ProfileDir(dir, "staging/eu")); err != nil {
		t.Fatalf("expected profile cache dir to exist: %v", err)
	}
}

func TestFilterPrefixAndFormatCandidates(t *testing.T) {
	entries := make([]completion.Entry, 0, 70)
	for i := 0; i < 65; i++ {
		entries = append(entries, completion.Entry{
			Value:       fmt.Sprintf("NOA-%d", i+1),
			Description: fmt.Sprintf("Task\t#%d\nline2", i+1),
		})
	}
	entries = append(entries, completion.Entry{Value: "OPS-1", Description: "Ops task"})

	filtered := completion.FilterPrefix(entries, "noa-", 50)
	if len(filtered) != 50 {
		t.Fatalf("expected 50 filtered results, got %d", len(filtered))
	}
	for _, e := range filtered {
		if !strings.HasPrefix(e.Value, "NOA-") {
			t.Fatalf("unexpected non-matching entry: %+v", e)
		}
	}

	formatted := completion.FormatCandidates(filtered[:2])
	if len(formatted) != 2 {
		t.Fatalf("expected 2 formatted candidates, got %d", len(formatted))
	}
	if formatted[0] != "NOA-1\tTask #1 line2" {
		t.Fatalf("unexpected fzf-friendly candidate format: %q", formatted[0])
	}
	noDesc := completion.FormatCandidates([]completion.Entry{{Value: "OPS-1"}})
	if noDesc[0] != "OPS-1" {
		t.Fatalf("expected bare value when description empty, got %q", noDesc[0])
	}
}

func TestProviderTaskPrefixFilterCachingAndTimeoutDegradation(t *testing.T) {
	var hits atomic.Int32
	var lastQuery atomic.Value
	var delayMs atomic.Int64

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		hits.Add(1)
		if d := delayMs.Load(); d > 0 {
			select {
			case <-time.After(time.Duration(d) * time.Millisecond):
			case <-r.Context().Done():
				return
			}
		}
		if r.URL.Path == "/api/tasks" {
			lastQuery.Store(r.URL.Query().Get("q"))
			w.Header().Set("Content-Type", "application/json")
			_ = json.NewEncoder(w).Encode(map[string]any{
				"items": []map[string]any{
					taskListItem("NOA-10", "Alpha task"),
					taskListItem("NOA-11", "Beta task"),
					taskListItem("OPS-1", "Unrelated prefix"),
				},
				"hasMore":    false,
				"nextCursor": nil,
				"totalCount": 3,
			})
			return
		}
		http.NotFound(w, r)
	}))
	defer srv.Close()

	client, err := api.NewAtlasClient(srv.URL, "test-token", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClient failed: %v", err)
	}

	cache := completion.NewCache(t.TempDir(), 30*time.Second)
	svc := &completion.Service{
		Cache:      cache,
		Timeout:    800 * time.Millisecond,
		MaxResults: 50,
		ResolveClient: func(profile string) (string, *api.AtlasClient, error) {
			return profile, client, nil
		},
	}

	// 首次请求应携带 q=NOA- 并过滤掉 OPS-1
	got := svc.CompleteTasks(context.Background(), "work", "NOA-")
	if len(got) != 2 || got[0].Value != "NOA-10" || got[1].Value != "NOA-11" {
		t.Fatalf("unexpected task completions: %+v", got)
	}
	if q, _ := lastQuery.Load().(string); q != "NOA-" {
		t.Fatalf("expected server query q=NOA-, got %q", q)
	}
	if hits.Load() != 1 {
		t.Fatalf("expected 1 HTTP call, got %d", hits.Load())
	}

	// 再次相同前缀应命中缓存
	got2 := svc.CompleteTasks(context.Background(), "work", "NOA-")
	if len(got2) != 2 || hits.Load() != 1 {
		t.Fatalf("expected cache hit without extra HTTP call, hits=%d got=%+v", hits.Load(), got2)
	}

	// 慢响应（1200ms > 800ms 硬超时）应静默降级返回空切片且快速结束
	delayMs.Store(1200)
	start := time.Now()
	timedOut := svc.CompleteTasks(context.Background(), "work", "SLOW-")
	elapsed := time.Since(start)
	if len(timedOut) != 0 {
		t.Fatalf("expected empty fallback on timeout, got %+v", timedOut)
	}
	if elapsed >= 1100*time.Millisecond {
		t.Fatalf("expected 800ms hard timeout to cancel promptly, elapsed=%v", elapsed)
	}
}

func TestProviderSilentFallbackWhenUnauthenticatedOrServerError(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.WriteHeader(http.StatusInternalServerError)
		_, _ = w.Write([]byte(`{"code":"internal","error":"boom"}`))
	}))
	defer srv.Close()

	client, err := api.NewAtlasClient(srv.URL, "", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClient failed: %v", err)
	}

	svcErr := &completion.Service{
		Cache: completion.NewCache(t.TempDir(), 30*time.Second),
		ResolveClient: func(string) (string, *api.AtlasClient, error) {
			return "default", client, nil
		},
	}
	if got := svcErr.CompleteProjects(context.Background(), "default", "N"); len(got) != 0 {
		t.Fatalf("expected silent empty fallback on 500, got %+v", got)
	}

	svcUnauth := &completion.Service{
		Cache: completion.NewCache(t.TempDir(), 30*time.Second),
		ResolveClient: func(string) (string, *api.AtlasClient, error) {
			return "default", nil, fmt.Errorf("not logged in")
		},
	}
	if got := svcUnauth.CompleteAssignees(context.Background(), "default", "a"); len(got) != 0 {
		t.Fatalf("expected silent empty fallback when unauthenticated, got %+v", got)
	}
}

func taskListItem(key, title string) map[string]any {
	return map[string]any{
		"id":                     "01900000-0000-7000-8000-000000000100",
		"number":                 1,
		"displayKey":             key,
		"projectId":              "01900000-0000-7000-8000-000000000010",
		"projectName":            "NoaAtlas Core",
		"projectPrefix":          "NOA",
		"isImplicitProject":      false,
		"namespaceProjectId":     "01900000-0000-7000-8000-000000000010",
		"seqNum":                 1,
		"stateId":                "01900000-0000-7000-8000-000000000021",
		"stateName":              "Todo",
		"stateCategory":          "Open",
		"stateColor":             "#64748b",
		"resolution":             "None",
		"title":                  title,
		"priority":               "Medium",
		"sortOrder":              1.0,
		"assigneeKind":           "Human",
		"childTotal":             0,
		"childDone":              0,
		"unresolvedBlockerCount": 0,
		"isReady":                true,
		"createdAt":              "2026-12-24T01:00:00Z",
		"updatedAt":              "2026-12-24T01:00:00Z",
	}
}
