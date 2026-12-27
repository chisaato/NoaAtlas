package cli_test

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
)

func TestWorkflowAndLabelSetCommands(t *testing.T) {
	const (
		devWfID      = "01900000-0000-7000-8000-000000000801"
		simpleWfID   = "01900000-0000-7000-8000-000000000802"
		clonedWfID   = "01900000-0000-7000-8000-000000000803"
		stTodoID     = "01900000-0000-7000-8000-000000000811"
		stDevID      = "01900000-0000-7000-8000-000000000812"
		stReviewID   = "01900000-0000-7000-8000-000000000813"
		stDoneID     = "01900000-0000-7000-8000-000000000814"
		defaultSetID = "01900000-0000-7000-8000-000000000821"
		customSetID  = "01900000-0000-7000-8000-000000000822"
	)

	var (
		mu                    sync.Mutex
		lastCloneWorkflowBody map[string]any
		lastCreateLabelSet    map[string]any
	)

	devWorkflow := map[string]any{
		"id":                 devWfID,
		"key":                "dev",
		"name":               "研发五态",
		"description":        "Built-in strict R&D workflow",
		"isSystem":           true,
		"isWorkspaceDefault": false,
		"strictTransitions":  true,
		"usageCount":         2,
		"states": []map[string]any{
			{"id": stTodoID, "name": "待办", "category": "Open", "color": "#64748b", "sortOrder": 0, "isDefault": true},
			{"id": stDevID, "name": "开发中", "category": "Active", "color": "#3b82f6", "sortOrder": 1, "isDefault": false},
			{"id": stReviewID, "name": "评审中", "category": "Active", "color": "#8b5cf6", "sortOrder": 2, "isDefault": false},
			{"id": stDoneID, "name": "已完成", "category": "Closed", "color": "#10b981", "sortOrder": 3, "isDefault": false},
		},
		"transitions": []map[string]any{
			{"id": "01900000-0000-7000-8000-000000000831", "fromStateId": stTodoID, "toStateId": stDevID, "name": "开始开发"},
			{"id": "01900000-0000-7000-8000-000000000832", "fromStateId": stDevID, "toStateId": stReviewID, "name": "提交评审"},
			{"id": "01900000-0000-7000-8000-000000000833", "fromStateId": stReviewID, "toStateId": stDoneID, "name": nil},
		},
	}

	simpleWorkflow := map[string]any{
		"id":                 simpleWfID,
		"key":                "simple",
		"name":               "标准三态",
		"isSystem":           true,
		"isWorkspaceDefault": true,
		"strictTransitions":  false,
		"usageCount":         4,
		"states": []map[string]any{
			{"id": testStateTodoID, "name": "Todo", "category": "Open", "color": "#64748b", "sortOrder": 0, "isDefault": true},
		},
		"transitions": []map[string]any{},
	}

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch {
		case r.URL.Path == "/api/workflows" && r.Method == http.MethodGet:
			_ = json.NewEncoder(w).Encode([]map[string]any{devWorkflow, simpleWorkflow})
		case r.URL.Path == "/api/workflows/"+devWfID+"/clone" && r.Method == http.MethodPost:
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			mu.Lock()
			lastCloneWorkflowBody = body
			mu.Unlock()
			w.WriteHeader(http.StatusCreated)
			_ = json.NewEncoder(w).Encode(map[string]any{
				"id":                 clonedWfID,
				"key":                body["key"],
				"name":               body["name"],
				"isSystem":           false,
				"isWorkspaceDefault": false,
				"strictTransitions":  true,
				"usageCount":         0,
				"states":             devWorkflow["states"],
				"transitions":        devWorkflow["transitions"],
			})
		case r.URL.Path == "/api/label-sets" && r.Method == http.MethodGet:
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":          defaultSetID,
					"workspaceId": "01900000-0000-7000-8000-000000000099",
					"name":        "默认标签集",
					"description": "工作区默认标签模板",
					"isDefault":   true,
					"usageCount":  3,
					"labels": []map[string]any{
						{"id": "01900000-0000-7000-8000-000000000841", "workspaceId": "01900000-0000-7000-8000-000000000099", "name": "Bug", "color": "#ef4444", "scope": "workspace", "sortOrder": 1, "createdAt": "2026-12-27T00:00:00Z", "updatedAt": "2026-12-27T00:00:00Z"},
					},
					"createdAt": "2026-12-27T00:00:00Z",
					"updatedAt": "2026-12-27T00:00:00Z",
				},
			})
		case r.URL.Path == "/api/label-sets" && r.Method == http.MethodPost:
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			mu.Lock()
			lastCreateLabelSet = body
			mu.Unlock()
			w.WriteHeader(http.StatusCreated)
			_ = json.NewEncoder(w).Encode(map[string]any{
				"id":          customSetID,
				"workspaceId": "01900000-0000-7000-8000-000000000099",
				"name":        body["name"],
				"description": body["description"],
				"isDefault":   false,
				"usageCount":  0,
				"labels":      []any{},
				"createdAt":   "2026-12-27T00:00:00Z",
				"updatedAt":   "2026-12-27T00:00:00Z",
			})
		case r.URL.Path == "/api/projects" && r.Method == http.MethodGet:
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":         testProjectID,
					"name":       "NoaAtlas Core",
					"keyPrefix":  "NOA",
					"workflowId": devWfID,
					"effectiveWorkflow": map[string]any{
						"id":                devWfID,
						"key":               "dev",
						"name":              "研发五态",
						"strictTransitions": true,
						"states":            devWorkflow["states"],
					},
				},
			})
		case r.URL.Path == "/api/tasks/NOA-42" && r.Method == http.MethodGet:
			_ = json.NewEncoder(w).Encode(map[string]any{
				"id":                     testTaskID,
				"number":                 42,
				"displayKey":             "NOA-42",
				"projectId":              testProjectID,
				"projectName":            "NoaAtlas Core",
				"projectPrefix":          "NOA",
				"namespaceProjectId":     testProjectID,
				"seqNum":                 42,
				"shortKey":               "NOA-42",
				"stateId":                stTodoID,
				"stateName":              "待办",
				"stateCategory":          "Open",
				"stateColor":             "#64748b",
				"resolution":             "None",
				"title":                  "Strict flow test",
				"priority":               "High",
				"sortOrder":              1.0,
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
				"labels":                 []any{},
				"createdAt":              "2026-12-20T01:00:00Z",
				"updatedAt":              "2026-12-24T01:00:00Z",
			})
		case r.URL.Path == "/api/tasks/NOA-42" && r.Method == http.MethodPatch:
			w.WriteHeader(http.StatusBadRequest)
			_ = json.NewEncoder(w).Encode(map[string]any{
				"code":  "invalid_state_transition",
				"error": "严格流转模式禁止从「待办」直接流转到「已完成」；允许的目标状态: 开发中",
			})
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	// 1. atlas workflow list (table + json)
	wfListOut, _, err := runAtlasCmd(t, "workflow", "list")
	if err != nil {
		t.Fatalf("atlas workflow list failed: %v", err)
	}
	for _, want := range []string{"KEY", "SCOPE", "DEFAULT", "MODE", "STATES", "PROJECTS", "dev", "研发五态", "System", "strict", "simple", "flexible"} {
		if !strings.Contains(wfListOut, want) {
			t.Errorf("workflow list missing %q:\n%s", want, wfListOut)
		}
	}

	// 2. atlas workflow view dev (strict transitions)
	wfViewOut, _, err := runAtlasCmd(t, "workflow", "view", "dev")
	if err != nil {
		t.Fatalf("atlas workflow view dev failed: %v", err)
	}
	for _, want := range []string{"Key:         dev", "Mode:        strict", "States:", "待办", "开发中", "Transitions:", "开始开发", "提交评审"} {
		if !strings.Contains(wfViewOut, want) {
			t.Errorf("workflow view missing %q:\n%s", want, wfViewOut)
		}
	}

	// 3. atlas workflow clone dev --name ... --key ...
	wfCloneOut, _, err := runAtlasCmd(t, "workflow", "clone", "dev", "--name", "后端研发流", "--key", "backend-dev")
	if err != nil {
		t.Fatalf("atlas workflow clone failed: %v", err)
	}
	if !strings.Contains(wfCloneOut, "后端研发流") || !strings.Contains(wfCloneOut, "backend-dev") {
		t.Fatalf("unexpected workflow clone output:\n%s", wfCloneOut)
	}
	if lastCloneWorkflowBody["name"] != "后端研发流" || lastCloneWorkflowBody["key"] != "backend-dev" {
		t.Fatalf("unexpected clone body: %+v", lastCloneWorkflowBody)
	}

	// 缺少 --name 报错
	if _, _, err := runAtlasCmd(t, "workflow", "clone", "dev"); err == nil {
		t.Fatal("expected error when cloning workflow without --name")
	}

	// 4. atlas labelset list & create
	lsListOut, _, err := runAtlasCmd(t, "labelset", "list")
	if err != nil {
		t.Fatalf("atlas labelset list failed: %v", err)
	}
	for _, want := range []string{"NAME", "DEFAULT", "LABELS", "PROJECTS", "DESCRIPTION", "默认标签集", "yes", "工作区默认标签模板"} {
		if !strings.Contains(lsListOut, want) {
			t.Errorf("labelset list missing %q:\n%s", want, lsListOut)
		}
	}

	lsCreateOut, _, err := runAtlasCmd(t, "labelset", "create", "运维标签集", "--description", "Ops labels")
	if err != nil {
		t.Fatalf("atlas labelset create failed: %v", err)
	}
	if !strings.Contains(lsCreateOut, "运维标签集") || lastCreateLabelSet["name"] != "运维标签集" || lastCreateLabelSet["description"] != "Ops labels" {
		t.Fatalf("unexpected labelset create result: out=%q body=%+v", lsCreateOut, lastCreateLabelSet)
	}

	// 5. atlas mv 遇到 400 invalid_state_transition 清晰展示允许目标状态
	_, _, err = runAtlasCmd(t, "mv", "NOA-42", "已完成")
	if err == nil {
		t.Fatal("expected error on invalid_state_transition")
	}
	errMsg := err.Error()
	for _, want := range []string{"invalid_state_transition", "允许的目标状态: 开发中", "atlas workflow view"} {
		if !strings.Contains(errMsg, want) {
			t.Errorf("mv error missing %q: %s", want, errMsg)
		}
	}

	// 6. 中英文 i18n help 检查
	t.Setenv("ATLAS_LANG", "zh-CN")
	zhWfHelp, _, err := runAtlasCmd(t, "workflow", "--help")
	if err != nil || !strings.Contains(zhWfHelp, "管理工作流模板") {
		t.Fatalf("expected zh-CN workflow help, err=%v\n%s", err, zhWfHelp)
	}
	zhLsHelp, _, err := runAtlasCmd(t, "labelset", "--help")
	if err != nil || !strings.Contains(zhLsHelp, "管理标签集模板") {
		t.Fatalf("expected zh-CN labelset help, err=%v\n%s", err, zhLsHelp)
	}

	t.Setenv("ATLAS_LANG", "en")
	enWfHelp, _, err := runAtlasCmd(t, "workflow", "--help")
	if err != nil || !strings.Contains(enWfHelp, "Manage workflow templates") {
		t.Fatalf("expected en workflow help, err=%v\n%s", err, enWfHelp)
	}
	enLsHelp, _, err := runAtlasCmd(t, "labelset", "--help")
	if err != nil || !strings.Contains(enLsHelp, "Manage label set templates") {
		t.Fatalf("expected en labelset help, err=%v\n%s", err, enLsHelp)
	}
}

func TestWorkflowAndLabelBackwardCompatWithLegacyServer(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch r.URL.Path {
		case "/api/workflows":
			// 旧版服务端不含 transitions / usageCount / isWorkspaceDefault 字段
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":                testWorkflowID,
					"key":               "simple",
					"name":              "Simple",
					"isSystem":          true,
					"strictTransitions": false,
					"states": []map[string]any{
						{"id": testStateTodoID, "name": "Todo", "category": "Open", "color": "#64748b", "sortOrder": 0, "isDefault": true},
					},
				},
			})
		case "/api/labels":
			// 旧版服务端不含 labelSetId / labelSetName 字段
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":          "01900000-0000-7000-8000-000000000601",
					"workspaceId": "01900000-0000-7000-8000-000000000099",
					"name":        "Bug",
					"color":       "#ef4444",
					"scope":       "workspace",
					"sortOrder":   1,
					"createdAt":   "2026-12-27T00:00:00Z",
					"updatedAt":   "2026-12-27T00:00:00Z",
				},
			})
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	wfOut, _, err := runAtlasCmd(t, "workflow", "list")
	if err != nil {
		t.Fatalf("legacy workflow list failed: %v", err)
	}
	if !strings.Contains(wfOut, "simple") || !strings.Contains(wfOut, "flexible") {
		t.Fatalf("unexpected legacy workflow list:\n%s", wfOut)
	}

	lblOut, _, err := runAtlasCmd(t, "label", "list")
	if err != nil {
		t.Fatalf("legacy label list failed: %v", err)
	}
	if !strings.Contains(lblOut, "Bug") || !strings.Contains(lblOut, "Workspace") {
		t.Fatalf("unexpected legacy label list:\n%s", lblOut)
	}
}
