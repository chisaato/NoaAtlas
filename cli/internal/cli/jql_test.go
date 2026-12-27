package cli_test

import (
	"bytes"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"net/url"
	"strings"
	"sync"
	"testing"

	"gopkg.in/yaml.v3"

	"noa-atlas/cli/internal/cli"
)

func runAtlasCmd(t *testing.T, args ...string) (string, string, error) {
	t.Helper()
	cmd := cli.NewRootCmd()
	var stdout, stderr bytes.Buffer
	cmd.SetOut(&stdout)
	cmd.SetErr(&stderr)
	cmd.SetArgs(args)
	err := cmd.Execute()
	return stdout.String(), stderr.String(), err
}

func TestJqlSchemaOfflineJSONAndMarkdown(t *testing.T) {
	// 确保在无任何 API URL / Token / Profile 配置的纯离线环境下正常运行。
	t.Setenv("ATLAS_API_URL", "")
	t.Setenv("ATLAS_TOKEN", "")
	t.Setenv("XDG_CONFIG_HOME", t.TempDir())

	// 1. JSON 格式校验
	jsonOut, _, err := runAtlasCmd(t, "jql", "schema", "-o", "json")
	if err != nil {
		t.Fatalf("atlas jql schema -o json failed: %v", err)
	}

	var doc struct {
		Fields []struct {
			Name        string   `json:"name"`
			Type        string   `json:"type"`
			Operators   []string `json:"operators"`
			Description string   `json:"description"`
		} `json:"fields"`
		Operators []struct {
			Category  string `json:"category"`
			Operators []struct {
				Symbol string `json:"symbol"`
			} `json:"operators"`
		} `json:"operators"`
		Functions []struct {
			Name      string `json:"name"`
			Signature string `json:"signature"`
			Category  string `json:"category"`
		} `json:"functions"`
		Examples []struct {
			Title string `json:"title"`
			Jql   string `json:"jql"`
		} `json:"examples"`
	}
	if err := json.Unmarshal([]byte(jsonOut), &doc); err != nil {
		t.Fatalf("invalid json output: %v\n%s", err, jsonOut)
	}

	expectedFields := []string{
		"project", "key", "number", "title", "text", "status", "category",
		"resolution", "priority", "assignee", "creator", "cycle", "parent", "label",
		"isImplicit", "created", "updated", "closed",
	}
	fieldSet := make(map[string]bool, len(doc.Fields))
	for _, f := range doc.Fields {
		fieldSet[f.Name] = true
		if len(f.Operators) == 0 {
			t.Errorf("field %q should declare allowed operators", f.Name)
		}
	}
	for _, name := range expectedFields {
		if !fieldSet[name] {
			t.Errorf("missing expected JQL field %q in schema", name)
		}
	}
	if len(doc.Fields) != len(expectedFields) {
		t.Errorf("expected %d fields aligned with JqlCompiler.SupportedFields, got %d", len(expectedFields), len(doc.Fields))
	}

	fnSet := make(map[string]bool, len(doc.Functions))
	for _, fn := range doc.Functions {
		fnSet[fn.Name] = true
	}
	for _, name := range []string{"isReady", "inSubtree", "linkedIssues", "currentUser", "membersOf", "currentCycle", "now"} {
		if !fnSet[name] {
			t.Errorf("missing expected JQL function %q in schema", name)
		}
	}

	if len(doc.Operators) == 0 {
		t.Errorf("expected operator groups in schema")
	}
	if len(doc.Examples) == 0 {
		t.Errorf("expected AI agent examples in schema")
	}

	// 2. 默认 Markdown 格式校验
	mdOut, _, err := runAtlasCmd(t, "jql", "schema")
	if err != nil {
		t.Fatalf("atlas jql schema failed: %v", err)
	}
	for _, want := range []string{"# NoaAtlas JQL Schema", "## Fields", "## Operators", "## Functions", "## AI Agent Examples", "isReady()", "inSubtree(projectKey)", "linkedIssues(idOrKey, [linkType], [direction])"} {
		if !strings.Contains(mdOut, want) {
			t.Errorf("markdown schema missing %q", want)
		}
	}

	// 3. 显式 -o md 与非法格式
	mdOut2, _, err := runAtlasCmd(t, "jql", "schema", "-o", "md")
	if err != nil || mdOut2 != mdOut {
		t.Fatalf("expected -o md to match default output, err=%v", err)
	}
	if _, _, err := runAtlasCmd(t, "jql", "schema", "-o", "yaml"); err == nil {
		t.Fatalf("expected error for unsupported schema format")
	}
}

func TestJqlValidateValidAndInvalid(t *testing.T) {
	var (
		mu      sync.Mutex
		lastJql string
	)
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.Method != http.MethodPost || r.URL.Path != "/api/jql/validate" {
			http.NotFound(w, r)
			return
		}
		var body struct {
			Jql string `json:"jql"`
		}
		if err := json.NewDecoder(r.Body).Decode(&body); err != nil {
			http.Error(w, err.Error(), http.StatusBadRequest)
			return
		}
		mu.Lock()
		lastJql = body.Jql
		mu.Unlock()

		w.Header().Set("Content-Type", "application/json")
		switch {
		case strings.Contains(body.Jql, "TRIGGER_500"):
			w.WriteHeader(http.StatusInternalServerError)
			_ = json.NewEncoder(w).Encode(map[string]any{
				"code":  "INTERNAL_ERROR",
				"error": "server exploded",
			})
		case strings.Contains(body.Jql, "BAD_SYNTAX"):
			w.WriteHeader(http.StatusBadRequest)
			_ = json.NewEncoder(w).Encode(map[string]any{
				"valid":  false,
				"code":   "INVALID_JQL",
				"error":  "未知字段 'BAD_SYNTAX'",
				"line":   1,
				"column": 12,
				"fields": []string{"project", "priority"},
			})
		default:
			w.WriteHeader(http.StatusOK)
			_ = json.NewEncoder(w).Encode(map[string]any{
				"valid":  true,
				"fields": []string{"project", "priority"},
			})
		}
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	// 1. 合法 JQL（table）
	out, _, err := runAtlasCmd(t, "jql", "validate", "isReady() AND priority >= High")
	if err != nil {
		t.Fatalf("expected valid jql to succeed, got: %v", err)
	}
	if !strings.Contains(out, "true") {
		t.Errorf("expected table output to contain true, got:\n%s", out)
	}
	mu.Lock()
	gotJql := lastJql
	mu.Unlock()
	if gotJql != "isReady() AND priority >= High" {
		t.Errorf("unexpected jql sent to server: %q", gotJql)
	}

	// 2. 合法 JQL（json）
	jsonOut, _, err := runAtlasCmd(t, "jql", "validate", "priority = High", "-o", "json")
	if err != nil {
		t.Fatalf("expected valid jql json to succeed, got: %v", err)
	}
	var okPayload map[string]any
	if err := json.Unmarshal([]byte(jsonOut), &okPayload); err != nil {
		t.Fatalf("invalid json output: %v", err)
	}
	if okPayload["valid"] != true {
		t.Errorf("expected valid=true, got %v", okPayload)
	}

	// 3. 语法错误（table）— 必须返回非 nil error 且输出 line/column
	badOut, _, err := runAtlasCmd(t, "jql", "validate", "priority = BAD_SYNTAX")
	if err == nil {
		t.Fatalf("expected non-zero error for invalid jql")
	}
	if !strings.Contains(err.Error(), "line 1, column 12") {
		t.Errorf("expected error to include line/column, got: %v", err)
	}
	if !strings.Contains(badOut, "12") || !strings.Contains(badOut, "BAD_SYNTAX") {
		t.Errorf("expected table output to include line/column and error message, got:\n%s", badOut)
	}

	// 4. 语法错误（json）— stdout 输出结构化 JSON 且依然返回非 nil error
	badJSON, _, err := runAtlasCmd(t, "jql", "validate", "priority = BAD_SYNTAX", "-o", "json")
	if err == nil {
		t.Fatalf("expected non-zero error for invalid jql with -o json")
	}
	var errPayload struct {
		Valid  bool   `json:"valid"`
		Error  string `json:"error"`
		Line   int    `json:"line"`
		Column int    `json:"column"`
	}
	if uerr := json.Unmarshal([]byte(badJSON), &errPayload); uerr != nil {
		t.Fatalf("expected valid structured JSON on stdout even on syntax error, got %v\n%s", uerr, badJSON)
	}
	if errPayload.Valid || errPayload.Line != 1 || errPayload.Column != 12 || !strings.Contains(errPayload.Error, "BAD_SYNTAX") {
		t.Errorf("unexpected error payload: %+v", errPayload)
	}

	// 5. 5xx 服务端错误
	if _, _, err := runAtlasCmd(t, "jql", "validate", "TRIGGER_500"); err == nil {
		t.Fatalf("expected error on 500 response")
	}
}

func newJqlQueryTestServer(t *testing.T) (*httptest.Server, *string) {
	t.Helper()
	var (
		mu            sync.Mutex
		lastListQuery string
	)
	tasks := []map[string]any{
		{
			"id":                     "01900000-0000-7000-8000-000000000101",
			"number":                 1,
			"displayKey":             "NOA-1",
			"projectId":              testProjectID,
			"projectName":            "NoaAtlas Core",
			"projectPrefix":          "NOA",
			"isImplicitProject":      false,
			"namespaceProjectId":     testProjectID,
			"seqNum":                 1,
			"shortKey":               "NOA-1",
			"parentTaskId":           nil,
			"stateId":                testStateTodoID,
			"stateName":              "Todo",
			"stateCategory":          "Open",
			"stateColor":             "#64748b",
			"resolution":             "None",
			"title":                  "First ready task",
			"descriptionMd":          "Body one",
			"priority":               "Urgent",
			"sortOrder":              1.0,
			"assigneePrincipalId":    testAliceID,
			"assigneeName":           "alice",
			"assigneeKind":           "Human",
			"creatorPrincipalId":     testCreatorID,
			"childTotal":             0,
			"childDone":              0,
			"unresolvedBlockerCount": 0,
			"isReady":                true,
			"cycleIds":               []string{testCycleID},
			"mountedProjectIds":      []string{},
			"createdAt":              "2026-12-20T01:00:00Z",
			"updatedAt":              "2026-12-24T01:00:00Z",
			"closedAt":               nil,
		},
		{
			"id":                     "01900000-0000-7000-8000-000000000102",
			"number":                 2,
			"displayKey":             "NOA-2",
			"projectId":              testProjectID,
			"projectName":            "NoaAtlas Core",
			"projectPrefix":          "NOA",
			"isImplicitProject":      false,
			"namespaceProjectId":     testProjectID,
			"seqNum":                 2,
			"shortKey":               "NOA-2",
			"parentTaskId":           nil,
			"stateId":                testStateProgID,
			"stateName":              "In Progress",
			"stateCategory":          "Active",
			"stateColor":             "#3b82f6",
			"resolution":             "None",
			"title":                  "Second task",
			"descriptionMd":          "Body two",
			"priority":               "High",
			"sortOrder":              2.0,
			"assigneePrincipalId":    nil,
			"assigneeName":           nil,
			"assigneeKind":           nil,
			"creatorPrincipalId":     testCreatorID,
			"childTotal":             0,
			"childDone":              0,
			"unresolvedBlockerCount": 1,
			"isReady":                false,
			"cycleIds":               []string{},
			"mountedProjectIds":      []string{},
			"createdAt":              "2026-12-21T02:00:00Z",
			"updatedAt":              "2026-12-24T02:00:00Z",
			"closedAt":               nil,
		},
		{
			"id":                     "01900000-0000-7000-8000-000000000103",
			"number":                 3,
			"displayKey":             "NOA-3",
			"projectId":              testProjectID,
			"projectName":            "NoaAtlas Core",
			"projectPrefix":          "NOA",
			"isImplicitProject":      false,
			"namespaceProjectId":     testProjectID,
			"seqNum":                 3,
			"shortKey":               "NOA-3",
			"parentTaskId":           nil,
			"stateId":                testStateDoneID,
			"stateName":              "Done",
			"stateCategory":          "Closed",
			"stateColor":             "#10b981",
			"resolution":             "Completed",
			"title":                  "Third task",
			"descriptionMd":          "Body three",
			"priority":               "Low",
			"sortOrder":              3.0,
			"assigneePrincipalId":    testBobID,
			"assigneeName":           "bob",
			"assigneeKind":           "Human",
			"creatorPrincipalId":     testCreatorID,
			"childTotal":             0,
			"childDone":              0,
			"unresolvedBlockerCount": 0,
			"isReady":                false,
			"cycleIds":               []string{},
			"mountedProjectIds":      []string{},
			"createdAt":              "2026-12-22T03:00:00Z",
			"updatedAt":              "2026-12-24T03:00:00Z",
			"closedAt":               "2026-12-24T03:00:00Z",
		},
	}

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		if r.URL.Path == "/api/tasks" && r.Method == http.MethodGet {
			mu.Lock()
			lastListQuery = r.URL.RawQuery
			mu.Unlock()
			_ = json.NewEncoder(w).Encode(map[string]any{
				"items":      tasks,
				"hasMore":    false,
				"nextCursor": nil,
				"totalCount": len(tasks),
			})
			return
		}
		http.NotFound(w, r)
	}))
	return srv, &lastListQuery
}

func TestQueryAndGetTasksLimitAndFieldsProjection(t *testing.T) {
	srv, lastQuery := newJqlQueryTestServer(t)
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	// 1. atlas query 位置参数 + --limit + --fields (JSON)
	jsonOut, _, err := runAtlasCmd(
		t,
		"query",
		"isReady()", "AND", "priority >= High",
		"--project", "noa",
		"--ready",
		"--limit", "2",
		"--fields", "KEY,title,Priority,body",
		"-o", "json",
	)
	if err != nil {
		t.Fatalf("atlas query failed: %v", err)
	}

	q, err := url.ParseQuery(*lastQuery)
	if err != nil {
		t.Fatalf("parse query: %v", err)
	}
	if q.Get("jql") != "isReady() AND priority >= High" {
		t.Errorf("unexpected jql param: %q", q.Get("jql"))
	}
	if q.Get("projectKey") != "NOA" || q.Get("readyOnly") != "true" {
		t.Errorf("unexpected filter params: %v", q)
	}

	var page struct {
		Items      []map[string]any `json:"items"`
		HasMore    bool             `json:"hasMore"`
		NextCursor *string          `json:"nextCursor"`
		TotalCount *int32           `json:"totalCount"`
	}
	if err := json.Unmarshal([]byte(jsonOut), &page); err != nil {
		t.Fatalf("invalid json: %v\n%s", err, jsonOut)
	}
	items := page.Items
	if len(items) != 2 {
		t.Fatalf("expected --limit 2 to return 2 items, got %d", len(items))
	}
	if len(items[0]) != 4 {
		t.Fatalf("expected exactly 4 projected fields, got %d: %v", len(items[0]), items[0])
	}
	if items[0]["key"] != "NOA-1" || items[0]["title"] != "First ready task" || items[0]["priority"] != "Urgent" || items[0]["body"] != "Body one" {
		t.Errorf("unexpected projected item[0]: %v", items[0])
	}
	if _, hasState := items[0]["state"]; hasState {
		t.Errorf("did not expect unrequested field 'state' in projected json")
	}

	// 2. atlas get tasks --jql ... --limit 1 --fields key,state,assignee -o table
	tableOut, _, err := runAtlasCmd(
		t,
		"get", "tasks",
		"--jql", "category != Closed",
		"--limit", "1",
		"--fields", "key,state,assignee",
		"-o", "table",
	)
	if err != nil {
		t.Fatalf("atlas get tasks failed: %v", err)
	}
	lines := strings.Split(strings.TrimSpace(tableOut), "\n")
	if len(lines) != 2 {
		t.Fatalf("expected header + 1 row for --limit 1, got %d lines:\n%s", len(lines), tableOut)
	}
	if !strings.Contains(lines[0], "KEY") || !strings.Contains(lines[0], "STATE") || !strings.Contains(lines[0], "ASSIGNEE") {
		t.Errorf("unexpected table header: %q", lines[0])
	}
	if strings.Contains(lines[0], "TITLE") || strings.Contains(lines[0], "PRIORITY") {
		t.Errorf("unselected columns should not be rendered in table header: %q", lines[0])
	}
	if !strings.Contains(lines[1], "NOA-1") || !strings.Contains(lines[1], "Todo") || !strings.Contains(lines[1], "alice") {
		t.Errorf("unexpected table row: %q", lines[1])
	}

	// 3. YAML 投影
	yamlOut, _, err := runAtlasCmd(t, "query", "priority = High", "--limit", "1", "--fields", "key,resolution", "-o", "yaml")
	if err != nil {
		t.Fatalf("yaml projection failed: %v", err)
	}
	var yamlPage struct {
		Items []map[string]any `yaml:"items"`
	}
	if err := yaml.Unmarshal([]byte(yamlOut), &yamlPage); err != nil {
		t.Fatalf("invalid yaml output: %v\n%s", err, yamlOut)
	}
	yamlItems := yamlPage.Items
	if len(yamlItems) != 1 || len(yamlItems[0]) != 2 || yamlItems[0]["key"] != "NOA-1" || yamlItems[0]["resolution"] != "None" {
		t.Errorf("unexpected yaml projection: %v", yamlItems)
	}

	// 4. 非法 --fields 报错并列出所有合法字段名
	_, _, err = runAtlasCmd(t, "get", "tasks", "--fields", "key,bogus_field")
	if err == nil {
		t.Fatalf("expected error for unknown --fields")
	}
	for _, want := range []string{"bogus_field", "key", "title", "state", "priority", "assignee", "body"} {
		if !strings.Contains(err.Error(), want) {
			t.Errorf("expected invalid --fields error to mention %q, got: %v", want, err)
		}
	}

	// 5. 负数 --limit 报错
	if _, _, err := runAtlasCmd(t, "get", "tasks", "--limit", "-5"); err == nil {
		t.Fatalf("expected error for negative --limit")
	}
	if _, _, err := runAtlasCmd(t, "query", "isReady()", "--limit", "-1"); err == nil {
		t.Fatalf("expected error for negative --limit on query")
	}

	// 6. query 同时指定位置参数和 --jql 报错
	if _, _, err := runAtlasCmd(t, "query", "isReady()", "--jql", "priority = High"); err == nil {
		t.Fatalf("expected error when both positional JQL and --jql are provided")
	}
}

func TestFieldsStaticCompletion(t *testing.T) {
	out, _, err := runAtlasCmd(t, "__complete", "query", "--fields", "key,pr")
	if err != nil {
		t.Fatalf("__complete query --fields failed: %v", err)
	}
	if !strings.Contains(out, "key,priority") || !strings.Contains(out, "key,project") {
		t.Errorf("expected comma-aware completion for priority/project, got:\n%s", out)
	}

	out2, _, err := runAtlasCmd(t, "__complete", "get", "tasks", "--fields", "ti")
	if err != nil {
		t.Fatalf("__complete get tasks --fields failed: %v", err)
	}
	if !strings.Contains(out2, "title") {
		t.Errorf("expected completion for title, got:\n%s", out2)
	}
}
