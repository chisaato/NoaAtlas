package cli_test

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
)

func TestLabelCommandsAndTaskLabeling(t *testing.T) {
	const (
		wsLabelSetID    = "01900000-0000-7000-8000-000000000701"
		wsLabelBugID    = "01900000-0000-7000-8000-000000000601"
		wsLabelNeedsID  = "01900000-0000-7000-8000-000000000602"
		projLabelAreaID = "01900000-0000-7000-8000-000000000603"
	)

	var (
		mu                  sync.Mutex
		lastListLabelsQuery string
		lastCreateLabelBody map[string]any
		lastCreateTaskBody  map[string]any
		lastPatchTaskBody   map[string]any
	)

	allLabels := []map[string]any{
		{
			"id":           wsLabelBugID,
			"workspaceId":  "01900000-0000-7000-8000-000000000099",
			"labelSetId":   wsLabelSetID,
			"labelSetName": "默认标签集",
			"name":         "Bug",
			"color":        "#ef4444",
			"description":  "Defect report",
			"groupKey":     "type",
			"groupName":    "类型",
			"scope":        "workspace",
			"sortOrder":    1,
			"createdAt":    "2026-12-27T00:00:00Z",
			"updatedAt":    "2026-12-27T00:00:00Z",
		},
		{
			"id":           wsLabelNeedsID,
			"workspaceId":  "01900000-0000-7000-8000-000000000099",
			"labelSetId":   wsLabelSetID,
			"labelSetName": "默认标签集",
			"name":         "needs-info",
			"color":        "#f59e0b",
			"description":  nil,
			"groupKey":     nil,
			"groupName":    nil,
			"scope":        "workspace",
			"sortOrder":    2,
			"createdAt":    "2026-12-27T00:00:00Z",
			"updatedAt":    "2026-12-27T00:00:00Z",
		},
		{
			"id":           projLabelAreaID,
			"workspaceId":  "01900000-0000-7000-8000-000000000099",
			"labelSetId":   wsLabelSetID,
			"labelSetName": "研发标签集",
			"name":         "area:cli",
			"color":        "#3b82f6",
			"description":  "CLI subsystem",
			"groupKey":     nil,
			"groupName":    nil,
			"scope":        "template",
			"sortOrder":    3,
			"createdAt":    "2026-12-27T00:00:00Z",
			"updatedAt":    "2026-12-27T00:00:00Z",
		},
	}

	taskBadges := []map[string]any{
		{
			"id":        wsLabelBugID,
			"name":      "Bug",
			"color":     "#ef4444",
			"groupKey":  "type",
			"groupName": "类型",
			"scope":     "workspace",
		},
		{
			"id":        projLabelAreaID,
			"name":      "area:cli",
			"color":     "#3b82f6",
			"groupKey":  nil,
			"groupName": nil,
			"scope":     "project",
		},
	}

	makeDetail := func() map[string]any {
		return map[string]any{
			"id":                     testTaskID,
			"number":                 42,
			"displayKey":             "NOA-42",
			"projectId":              testProjectID,
			"projectName":            "NoaAtlas Core",
			"projectPrefix":          "NOA",
			"isImplicitProject":      false,
			"namespaceProjectId":     testProjectID,
			"seqNum":                 42,
			"shortKey":               "NOA-42",
			"parentTaskId":           nil,
			"stateId":                testStateTodoID,
			"stateName":              "Todo",
			"stateCategory":          "Open",
			"stateColor":             "#64748b",
			"resolution":             "None",
			"title":                  "Fix CLI labels",
			"descriptionMd":          "Body",
			"priority":               "High",
			"sortOrder":              1.0,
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
			"aliases":                []string{},
			"links":                  []any{},
			"activities":             []any{},
			"labels":                 taskBadges,
			"createdAt":              "2026-12-20T01:00:00Z",
			"updatedAt":              "2026-12-24T01:00:00Z",
			"closedAt":               nil,
		}
	}

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch {
		case r.URL.Path == "/api/projects" && r.Method == http.MethodGet:
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":        testProjectID,
					"name":      "NoaAtlas Core",
					"keyPrefix": "NOA",
				},
			})
		case r.URL.Path == "/api/label-sets" && r.Method == http.MethodGet:
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":          wsLabelSetID,
					"workspaceId": "01900000-0000-7000-8000-000000000099",
					"name":        "研发标签集",
					"description": "R&D template",
					"isDefault":   false,
					"usageCount":  2,
					"labels":      allLabels,
					"createdAt":   "2026-12-27T00:00:00Z",
					"updatedAt":   "2026-12-27T00:00:00Z",
				},
			})
		case r.URL.Path == "/api/labels" && r.Method == http.MethodGet:
			mu.Lock()
			lastListLabelsQuery = r.URL.RawQuery
			mu.Unlock()
			if r.URL.Query().Get("projectId") == testProjectID || r.URL.Query().Get("labelSetId") == wsLabelSetID {
				_ = json.NewEncoder(w).Encode(allLabels)
				return
			}
			_ = json.NewEncoder(w).Encode(allLabels[:2])
		case r.URL.Path == "/api/labels" && r.Method == http.MethodPost:
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			mu.Lock()
			lastCreateLabelBody = body
			mu.Unlock()
			color, _ := body["color"].(string)
			if color == "" {
				color = "#64748b"
			}
			w.WriteHeader(http.StatusCreated)
			_ = json.NewEncoder(w).Encode(map[string]any{
				"id":           projLabelAreaID,
				"workspaceId":  "01900000-0000-7000-8000-000000000099",
				"labelSetId":   body["labelSetId"],
				"labelSetName": "研发标签集",
				"name":         body["name"],
				"color":        color,
				"description":  body["description"],
				"groupKey":     body["groupKey"],
				"groupName":    body["groupName"],
				"scope":        "template",
				"sortOrder":    10,
				"createdAt":    "2026-12-27T00:00:00Z",
				"updatedAt":    "2026-12-27T00:00:00Z",
			})
		case r.URL.Path == "/api/tasks" && r.Method == http.MethodGet:
			item := makePaginatedTaskItem(1, "NOA-42", "Fix CLI labels")
			item["id"] = testTaskID
			item["labels"] = taskBadges
			_ = json.NewEncoder(w).Encode(map[string]any{
				"items":      []map[string]any{item},
				"hasMore":    false,
				"nextCursor": nil,
				"totalCount": 1,
			})
		case r.URL.Path == "/api/tasks" && r.Method == http.MethodPost:
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			mu.Lock()
			lastCreateTaskBody = body
			mu.Unlock()
			detail := makeDetail()
			detail["title"] = body["title"]
			_ = json.NewEncoder(w).Encode(detail)
		case r.URL.Path == "/api/tasks/NOA-42" && r.Method == http.MethodGet:
			_ = json.NewEncoder(w).Encode(makeDetail())
		case r.URL.Path == "/api/tasks/NOA-42" && r.Method == http.MethodPatch:
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			mu.Lock()
			lastPatchTaskBody = body
			mu.Unlock()
			_ = json.NewEncoder(w).Encode(makeDetail())
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	// 1. atlas label list --project NOA (table + json)
	out, _, err := runAtlasCmd(t, "label", "list", "--project", "NOA")
	if err != nil {
		t.Fatalf("atlas label list failed: %v", err)
	}
	if !strings.Contains(lastListLabelsQuery, "projectId="+testProjectID) {
		t.Fatalf("expected projectId query, got %q", lastListLabelsQuery)
	}
	for _, want := range []string{"NAME", "COLOR", "LABEL SET", "SCOPE", "GROUP", "Bug", "#ef4444", "Workspace", "类型 (type)", "area:cli", "Template"} {
		if !strings.Contains(out, want) {
			t.Errorf("label list output missing %q:\n%s", want, out)
		}
	}

	// 1b. atlas label list --label-set 研发标签集
	if _, _, err := runAtlasCmd(t, "label", "list", "--label-set", "研发标签集"); err != nil {
		t.Fatalf("atlas label list --label-set failed: %v", err)
	}
	if !strings.Contains(lastListLabelsQuery, "labelSetId="+wsLabelSetID) {
		t.Fatalf("expected labelSetId query, got %q", lastListLabelsQuery)
	}

	jsonOut, _, err := runAtlasCmd(t, "label", "list", "-p", "NOA", "-o", "json")
	if err != nil {
		t.Fatalf("atlas label list -o json failed: %v", err)
	}
	var parsedLabels []map[string]any
	if err := json.Unmarshal([]byte(jsonOut), &parsedLabels); err != nil || len(parsedLabels) != 3 {
		t.Fatalf("unexpected label list json: err=%v len=%d\n%s", err, len(parsedLabels), jsonOut)
	}

	// 2. atlas label create --label-set（移除 --project 私建标签）
	createOut, _, err := runAtlasCmd(
		t,
		"label", "create", "security",
		"--label-set", "研发标签集",
		"--color", "#9333ea",
		"--group", "triage",
		"--group-name", "分诊",
		"--description", "Security issue",
	)
	if err != nil {
		t.Fatalf("atlas label create failed: %v", err)
	}
	if !strings.Contains(createOut, `"security"`) || !strings.Contains(createOut, "#9333ea") || !strings.Contains(createOut, "研发标签集") {
		t.Fatalf("unexpected label create output:\n%s", createOut)
	}
	if lastCreateLabelBody["name"] != "security" || lastCreateLabelBody["labelSetId"] != wsLabelSetID || lastCreateLabelBody["groupKey"] != "triage" || lastCreateLabelBody["groupName"] != "分诊" {
		t.Fatalf("unexpected create label body: %+v", lastCreateLabelBody)
	}
	if _, hasProjectID := lastCreateLabelBody["projectId"]; hasProjectID {
		t.Fatalf("expected create label body NOT to include projectId, got: %+v", lastCreateLabelBody)
	}

	// 3. atlas create --label (case-insensitive + repeatable)
	_, _, err = runAtlasCmd(t, "create", "Fix crash", "-p", "NOA", "--label", "bug", "--label", "area:cli")
	if err != nil {
		t.Fatalf("atlas create --label failed: %v", err)
	}
	rawIDs, ok := lastCreateTaskBody["labelIds"].([]any)
	if !ok || len(rawIDs) != 2 || rawIDs[0] != wsLabelBugID || rawIDs[1] != projLabelAreaID {
		t.Fatalf("expected labelIds=[%s, %s], got %+v", wsLabelBugID, projLabelAreaID, lastCreateTaskBody["labelIds"])
	}

	// 未知标签报错
	if _, _, err := runAtlasCmd(t, "create", "Fix crash", "-p", "NOA", "--label", "does-not-exist"); err == nil {
		t.Fatalf("expected error for unknown --label")
	}

	// 4. atlas patch +label= / -label=
	_, _, err = runAtlasCmd(t, "patch", "NOA-42", "+label=bug", "-label=needs-info", "priority=High")
	if err != nil {
		t.Fatalf("atlas patch +label/-label failed: %v", err)
	}
	addIDs, _ := lastPatchTaskBody["addLabelIds"].([]any)
	remIDs, _ := lastPatchTaskBody["removeLabelIds"].([]any)
	if len(addIDs) != 1 || addIDs[0] != wsLabelBugID {
		t.Fatalf("expected addLabelIds=[%s], got %+v", wsLabelBugID, lastPatchTaskBody["addLabelIds"])
	}
	if len(remIDs) != 1 || remIDs[0] != wsLabelNeedsID {
		t.Fatalf("expected removeLabelIds=[%s], got %+v", wsLabelNeedsID, lastPatchTaskBody["removeLabelIds"])
	}
	if lastPatchTaskBody["priority"] != "High" {
		t.Fatalf("expected priority=High alongside label patch, got %+v", lastPatchTaskBody)
	}

	// 5. atlas view 与 atlas get tasks 展示标签
	viewOut, _, err := runAtlasCmd(t, "view", "NOA-42")
	if err != nil {
		t.Fatalf("atlas view failed: %v", err)
	}
	if !strings.Contains(viewOut, "Labels:   Bug, area:cli") {
		t.Fatalf("expected Labels line in view output, got:\n%s", viewOut)
	}

	wideOut, _, err := runAtlasCmd(t, "get", "tasks", "-o", "wide")
	if err != nil {
		t.Fatalf("atlas get tasks -o wide failed: %v", err)
	}
	if !strings.Contains(wideOut, "LABELS") || !strings.Contains(wideOut, "Bug,area:cli") {
		t.Fatalf("expected LABELS column in wide output, got:\n%s", wideOut)
	}

	projOut, _, err := runAtlasCmd(t, "get", "tasks", "--fields", "key,labels", "-o", "table")
	if err != nil {
		t.Fatalf("atlas get tasks --fields key,labels failed: %v", err)
	}
	if !strings.Contains(projOut, "LABELS") || !strings.Contains(projOut, "Bug,area:cli") {
		t.Fatalf("expected labels field projection, got:\n%s", projOut)
	}

	// 6. 中英文 i18n help 检查
	t.Setenv("ATLAS_LANG", "zh-CN")
	zhHelp, _, err := runAtlasCmd(t, "label", "--help")
	if err != nil || !strings.Contains(zhHelp, "管理工作区标签集内的标签") {
		t.Fatalf("expected zh-CN help for atlas label, err=%v\n%s", err, zhHelp)
	}
	t.Setenv("ATLAS_LANG", "en")
	enHelp, _, err := runAtlasCmd(t, "label", "--help")
	if err != nil || !strings.Contains(enHelp, "Manage workspace label set labels") {
		t.Fatalf("expected en help for atlas label, err=%v\n%s", err, enHelp)
	}
}
