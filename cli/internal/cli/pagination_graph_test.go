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

func makePaginatedTaskItem(num int, key, title string) map[string]any {
	return map[string]any{
		"id":                     "01900000-0000-7000-8000-00000000010" + string(rune('0'+num)),
		"number":                 num,
		"displayKey":             key,
		"projectId":              testProjectID,
		"projectName":            "NoaAtlas Core",
		"projectPrefix":          "NOA",
		"isImplicitProject":      false,
		"namespaceProjectId":     testProjectID,
		"seqNum":                 num,
		"shortKey":               key,
		"parentTaskId":           nil,
		"stateId":                testStateTodoID,
		"stateName":              "Todo",
		"stateCategory":          "Open",
		"stateColor":             "#64748b",
		"resolution":             "None",
		"title":                  title,
		"descriptionMd":          nil,
		"priority":               "High",
		"sortOrder":              float64(num),
		"assigneePrincipalId":    testAliceID,
		"assigneeName":           "alice",
		"assigneeKind":           "Human",
		"creatorPrincipalId":     testCreatorID,
		"childTotal":             0,
		"childDone":              0,
		"unresolvedBlockerCount": 0,
		"isReady":                true,
		"cycleIds":               []string{},
		"mountedProjectIds":      []string{},
		"createdAt":              "2026-12-20T01:00:00Z",
		"updatedAt":              "2026-12-24T01:00:00Z",
		"closedAt":               nil,
	}
}

func TestGetTasksAndQuery_CursorPaginationAndAll(t *testing.T) {
	var (
		mu      sync.Mutex
		queries []url.Values
	)

	page1 := []map[string]any{
		makePaginatedTaskItem(1, "NOA-1", "Task One"),
		makePaginatedTaskItem(2, "NOA-2", "Task Two"),
	}
	page2 := []map[string]any{
		makePaginatedTaskItem(3, "NOA-3", "Task Three"),
	}

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path != "/api/tasks" || r.Method != http.MethodGet {
			http.NotFound(w, r)
			return
		}
		q := r.URL.Query()
		mu.Lock()
		queries = append(queries, q)
		mu.Unlock()

		w.Header().Set("Content-Type", "application/json")
		cursor := q.Get("cursor")
		if cursor == "" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"items":      page1,
				"hasMore":    true,
				"nextCursor": "cur-page-2",
				"totalCount": 3,
			})
			return
		}
		if cursor == "cur-page-2" {
			_ = json.NewEncoder(w).Encode(map[string]any{
				"items":      page2,
				"hasMore":    false,
				"nextCursor": nil,
			})
			return
		}
		w.WriteHeader(http.StatusBadRequest)
		_ = json.NewEncoder(w).Encode(map[string]any{"code": "INVALID_CURSOR", "error": "bad cursor"})
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	resetQueries := func() {
		mu.Lock()
		queries = nil
		mu.Unlock()
	}
	getQueries := func() []url.Values {
		mu.Lock()
		defer mu.Unlock()
		cp := make([]url.Values, len(queries))
		copy(cp, queries)
		return cp
	}

	// 1. 默认单页（table）：只发 1 次请求，并在 stderr 提示 --cursor 和 --all
	resetQueries()
	stdout, stderr, err := runAtlasCmd(t, "get", "tasks", "--limit", "2")
	if err != nil {
		t.Fatalf("get tasks --limit 2 failed: %v", err)
	}
	if qs := getQueries(); len(qs) != 1 || qs[0].Get("limit") != "2" || qs[0].Get("cursor") != "" {
		t.Fatalf("expected 1 single-page request with limit=2, got %+v", qs)
	}
	if !strings.Contains(stdout, "NOA-1") || !strings.Contains(stdout, "NOA-2") || strings.Contains(stdout, "NOA-3") {
		t.Fatalf("expected only page 1 items in stdout:\n%s", stdout)
	}
	if !strings.Contains(stderr, "--cursor cur-page-2") || !strings.Contains(stderr, "--all") {
		t.Fatalf("expected pagination hint in stderr, got:\n%s", stderr)
	}

	// 2. 单页续翻（--cursor，JSON 输出携带 nextCursor / hasMore / totalCount）
	resetQueries()
	jsonOut, stderr, err := runAtlasCmd(t, "query", "priority >= High", "--limit", "2", "-o", "json")
	if err != nil {
		t.Fatalf("query page 1 json failed: %v", err)
	}
	if stderr != "" {
		t.Fatalf("expected no stderr hint for json output, got: %q", stderr)
	}
	var env struct {
		Items      []map[string]any `json:"items"`
		HasMore    bool             `json:"hasMore"`
		NextCursor *string          `json:"nextCursor"`
		TotalCount *int32           `json:"totalCount"`
	}
	if err := json.Unmarshal([]byte(jsonOut), &env); err != nil {
		t.Fatalf("invalid json: %v\n%s", err, jsonOut)
	}
	if len(env.Items) != 2 || !env.HasMore || env.NextCursor == nil || *env.NextCursor != "cur-page-2" || env.TotalCount == nil || *env.TotalCount != 3 {
		t.Fatalf("unexpected page 1 json envelope: %+v", env)
	}

	// 续翻第二页
	resetQueries()
	jsonOut2, stderr2, err := runAtlasCmd(t, "query", "priority >= High", "--cursor", "cur-page-2", "-o", "json")
	if err != nil {
		t.Fatalf("query page 2 failed: %v", err)
	}
	if qs := getQueries(); len(qs) != 1 || qs[0].Get("cursor") != "cur-page-2" {
		t.Fatalf("expected cursor=cur-page-2, got %+v", qs)
	}
	if stderr2 != "" {
		t.Fatalf("expected empty stderr on final page, got: %q", stderr2)
	}
	var env2 struct {
		Items      []map[string]any `json:"items"`
		HasMore    bool             `json:"hasMore"`
		NextCursor *string          `json:"nextCursor"`
	}
	if err := json.Unmarshal([]byte(jsonOut2), &env2); err != nil {
		t.Fatalf("invalid json page 2: %v\n%s", err, jsonOut2)
	}
	if len(env2.Items) != 1 || env2.HasMore || env2.NextCursor != nil || env2.Items[0]["displayKey"] != "NOA-3" {
		t.Fatalf("unexpected page 2 json envelope: %+v", env2)
	}

	// 3. --all 自动循环翻页拉取全量（支持 get tasks 和 query）
	resetQueries()
	allOut, allErr, err := runAtlasCmd(t, "get", "tasks", "--all", "-o", "json")
	if err != nil {
		t.Fatalf("get tasks --all failed: %v", err)
	}
	if qs := getQueries(); len(qs) != 2 || qs[0].Get("cursor") != "" || qs[1].Get("cursor") != "cur-page-2" {
		t.Fatalf("expected 2 paginated requests for --all, got %+v", qs)
	}
	if allErr != "" {
		t.Fatalf("expected no stderr for --all, got: %q", allErr)
	}
	var allEnv struct {
		Items      []map[string]any `json:"items"`
		HasMore    bool             `json:"hasMore"`
		NextCursor *string          `json:"nextCursor"`
	}
	if err := json.Unmarshal([]byte(allOut), &allEnv); err != nil {
		t.Fatalf("invalid --all json: %v\n%s", err, allOut)
	}
	if len(allEnv.Items) != 3 || allEnv.HasMore || allEnv.NextCursor != nil {
		t.Fatalf("unexpected --all envelope: %+v", allEnv)
	}

	// 4. --all 与 --cursor 互斥校验
	if _, _, err := runAtlasCmd(t, "get", "tasks", "--all", "--cursor", "cur-page-2"); err == nil {
		t.Fatalf("expected error when --all and --cursor are used together on get tasks")
	}
	if _, _, err := runAtlasCmd(t, "query", "isReady()", "--all", "--cursor", "cur-page-2"); err == nil {
		t.Fatalf("expected error when --all and --cursor are used together on query")
	}
}

func TestGraph_IncludeClosedMaxNodesAndGuardNotices(t *testing.T) {
	var (
		mu             sync.Mutex
		lastQuery      url.Values
		respTruncated  bool
		respTotalNodes int32
		respOmitted    int32
		respAppliedMax int32
	)

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch r.URL.Path {
		case "/api/meta":
			_ = json.NewEncoder(w).Encode(map[string]any{
				"apiVersion":   2,
				"capabilities": []string{"starmap.constellation"},
			})
		case "/api/projects":
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":        testProjectID,
					"name":      "NoaAtlas Core",
					"keyPrefix": "NOA",
				},
			})
		case "/api/starmap":
			mu.Lock()
			lastQuery = r.URL.Query()
			truncated := respTruncated
			totalNodes := respTotalNodes
			omitted := respOmitted
			appliedMax := respAppliedMax
			mu.Unlock()

			_ = json.NewEncoder(w).Encode(map[string]any{
				"nodes": []map[string]any{
					{
						"id":                     testTaskID,
						"number":                 42,
						"displayKey":             "NOA-42",
						"title":                  "Active root",
						"stateName":              "Todo",
						"stateCategory":          "Open",
						"stateColor":             "#64748b",
						"priority":               "High",
						"isReady":                true,
						"unresolvedBlockerCount": 0,
						"projectId":              testProjectID,
						"parentTaskId":           nil,
					},
				},
				"edges":              []map[string]any{},
				"totalNodeCount":     totalNodes,
				"truncated":          truncated,
				"omittedClosedCount": omitted,
				"appliedMaxNodes":    appliedMax,
			})
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	// 1. 截断 + 省略已关闭节点 -> stderr 输出双提示
	mu.Lock()
	respTruncated = true
	respTotalNodes = 240
	respOmitted = 85
	respAppliedMax = 150
	mu.Unlock()

	stdout, stderr, err := runAtlasCmd(t, "graph", "-p", "NOA")
	if err != nil {
		t.Fatalf("atlas graph failed: %v", err)
	}
	if !strings.Contains(stdout, "NOA-42") {
		t.Fatalf("expected NOA-42 in stdout:\n%s", stdout)
	}
	if !strings.Contains(stderr, "1/240") || !strings.Contains(stderr, "150") || !strings.Contains(stderr, "--max-nodes") {
		t.Fatalf("expected truncation notice in stderr, got:\n%s", stderr)
	}
	if !strings.Contains(stderr, "85") || !strings.Contains(stderr, "--include-closed") {
		t.Fatalf("expected omitted-closed notice in stderr, got:\n%s", stderr)
	}

	// 2. 传递 --include-closed 与 --max-nodes 50，且无截断/无省略 -> stderr 为空
	mu.Lock()
	respTruncated = false
	respTotalNodes = 1
	respOmitted = 0
	respAppliedMax = 50
	mu.Unlock()

	_, stderr2, err := runAtlasCmd(t, "graph", "-p", "NOA", "--include-closed", "--max-nodes", "50", "-o", "json")
	if err != nil {
		t.Fatalf("atlas graph --include-closed --max-nodes 50 failed: %v", err)
	}
	if stderr2 != "" {
		t.Fatalf("expected empty stderr when not truncated and omittedClosedCount=0, got: %q", stderr2)
	}
	mu.Lock()
	gotQ := lastQuery
	mu.Unlock()
	if gotQ.Get("includeClosed") != "true" || gotQ.Get("maxNodes") != "50" {
		t.Fatalf("expected includeClosed=true&maxNodes=50, got %v", gotQ)
	}

	// 2b. 双模式参数透传（window-days=0 也必须携带）
	if _, _, err := runAtlasCmd(t, "graph", "--root", "NOA-42", "--mode", "focus", "--max-depth", "3", "--max-fanout", "8", "--window-days", "0", "--force-refresh", "-o", "json"); err != nil {
		t.Fatalf("atlas graph dual-mode flags failed: %v", err)
	}
	mu.Lock()
	gotQ = lastQuery
	mu.Unlock()
	if gotQ.Get("mode") != "focus" || gotQ.Get("maxDepth") != "3" || gotQ.Get("maxFanoutPerNode") != "8" || gotQ.Get("windowDays") != "0" || gotQ.Get("forceRefresh") != "true" {
		t.Fatalf("expected dual-mode params forwarded, got %v", gotQ)
	}
	if _, _, err := runAtlasCmd(t, "graph", "-p", "NOA", "--mode", "bogus"); err == nil {
		t.Fatalf("expected error for invalid --mode")
	}

	// 3. 负数 --max-nodes 报错
	if _, _, err := runAtlasCmd(t, "graph", "-p", "NOA", "--max-nodes", "-1"); err == nil {
		t.Fatalf("expected error for negative --max-nodes")
	}
}

func TestGraph_SnapshotStatusNotices(t *testing.T) {
	var (
		mu      sync.Mutex
		status  string
		snapErr string
	)

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch r.URL.Path {
		case "/api/meta":
			_ = json.NewEncoder(w).Encode(map[string]any{
				"apiVersion":   2,
				"capabilities": []string{"starmap.constellation"},
			})
		case "/api/projects":
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":        testProjectID,
					"name":      "NoaAtlas Core",
					"keyPrefix": "NOA",
				},
			})
		case "/api/starmap":
			mu.Lock()
			st, se := status, snapErr
			mu.Unlock()
			resp := map[string]any{
				"nodes": []map[string]any{},
				"edges": []map[string]any{},
			}
			if st != "" {
				resp["snapshotStatus"] = st
			}
			if se != "" {
				resp["snapshotError"] = se
			}
			_ = json.NewEncoder(w).Encode(resp)
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	cases := []struct {
		name     string
		status   string
		snapErr  string
		wantSub  string
		wantNone bool
	}{
		{name: "ready stays silent", status: "Ready", wantNone: true},
		{name: "queued notice", status: "Queued", wantSub: "排队等待后台生成"},
		{name: "running notice", status: "Running", wantSub: "正在后台生成中"},
		{name: "failed notice with error", status: "Failed", snapErr: "db timeout", wantSub: "db timeout"},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			mu.Lock()
			status = tc.status
			snapErr = tc.snapErr
			mu.Unlock()
			_, stderr, err := runAtlasCmd(t, "graph", "-p", "NOA")
			if err != nil {
				t.Fatalf("atlas graph failed: %v", err)
			}
			if tc.wantNone {
				if stderr != "" {
					t.Fatalf("expected empty stderr, got %q", stderr)
				}
				return
			}
			if !strings.Contains(stderr, tc.wantSub) {
				t.Fatalf("expected stderr to contain %q, got %q", tc.wantSub, stderr)
			}
		})
	}
}
