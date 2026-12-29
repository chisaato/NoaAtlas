package cli_test

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"net/url"
	"strings"
	"sync"
	"testing"
)

func TestSearchAndQueryWithQ(t *testing.T) {
	var (
		mu      sync.Mutex
		queries []url.Values
	)

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		if r.URL.Path == "/api/projects" && r.Method == http.MethodGet {
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{"id": testProjectID, "name": "NoaAtlas Core", "keyPrefix": "NOA"},
			})
			return
		}
		if r.URL.Path != "/api/tasks" || r.Method != http.MethodGet {
			http.NotFound(w, r)
			return
		}
		mu.Lock()
		queries = append(queries, r.URL.Query())
		mu.Unlock()

		_ = json.NewEncoder(w).Encode(map[string]any{
			"items": []map[string]any{
				makePaginatedTaskItem(1, "NOA-1", "修复 OIDC 登录回调"),
			},
			"hasMore":    false,
			"nextCursor": nil,
			"totalCount": 1,
		})
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	lastQuery := func() url.Values {
		mu.Lock()
		defer mu.Unlock()
		return queries[len(queries)-1]
	}

	// 1. atlas search 位置参数拼接为多词 q，并支持 --ready/--category/--label/--limit/--fields/-p
	out, _, err := runAtlasCmd(
		t,
		"search", "oidc", "回调",
		"-p", "NOA",
		"--ready",
		"--category", "Active",
		"--label", "bug,auth",
		"--limit", "10",
		"--fields", "key,title",
		"-o", "json",
	)
	if err != nil {
		t.Fatalf("atlas search failed: %v", err)
	}
	if !strings.Contains(out, `"NOA-1"`) {
		t.Fatalf("expected NOA-1 in output, got:\n%s", out)
	}
	q := lastQuery()
	if got := q.Get("q"); got != "oidc 回调" {
		t.Errorf("expected q=%q, got %q", "oidc 回调", got)
	}
	if got := q.Get("projectKey"); got != "NOA" {
		t.Errorf("expected projectKey=NOA, got %q", got)
	}
	if got := q.Get("readyOnly"); got != "true" {
		t.Errorf("expected readyOnly=true, got %q", got)
	}
	if got := q.Get("category"); got != "Active" {
		t.Errorf("expected category=Active, got %q", got)
	}
	if got := q.Get("jql"); got != `label IN ("bug", "auth")` {
		t.Errorf("expected OR label JQL, got %q", got)
	}
	if got := q.Get("limit"); got != "10" {
		t.Errorf("expected limit=10, got %q", got)
	}

	// 1b. --label 支持 + AND 与 , OR 混合语义，并与 --jql 叠加
	if _, _, err := runAtlasCmd(
		t,
		"get", "tasks",
		"--jql", "priority = High",
		"--label", "bug+auth,p0",
		"--label", "hotfix",
		"-o", "json",
	); err != nil {
		t.Fatalf("atlas get tasks --label failed: %v", err)
	}
	wantMixed := `(priority = High) AND (((label = "bug" AND label = "auth") OR label = "p0" OR label = "hotfix"))`
	if got := lastQuery().Get("jql"); got != wantMixed {
		t.Errorf("expected combined JQL %q, got %q", wantMixed, got)
	}

	// 2. alias find 与 -q 标志
	if _, _, err := runAtlasCmd(t, "find", "-q", "token refresh", "--all-projects"); err != nil {
		t.Fatalf("atlas find -q failed: %v", err)
	}
	if got := lastQuery().Get("q"); got != "token refresh" {
		t.Errorf("expected q=%q, got %q", "token refresh", got)
	}

	// 3. 参数校验：缺少关键词或同时传位置参数与 -q 均报错
	if _, _, err := runAtlasCmd(t, "search"); err == nil {
		t.Fatalf("expected error when no search keywords are given")
	}
	if _, _, err := runAtlasCmd(t, "search", "oidc", "-q", "回调"); err == nil {
		t.Fatalf("expected error when both positional keywords and -q are provided")
	}

	// 4. atlas query 同时支持 JQL 与 -q 叠加
	if _, _, err := runAtlasCmd(t, "query", "priority >= High", "-q", "oidc 回调", "-o", "json"); err != nil {
		t.Fatalf("atlas query -q failed: %v", err)
	}
	q = lastQuery()
	if got := q.Get("jql"); got != "priority >= High" {
		t.Errorf("expected jql=%q, got %q", "priority >= High", got)
	}
	if got := q.Get("q"); got != "oidc 回调" {
		t.Errorf("expected q=%q, got %q", "oidc 回调", got)
	}
}
