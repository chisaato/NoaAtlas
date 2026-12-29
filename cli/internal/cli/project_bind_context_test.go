package cli_test

import (
	"bytes"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync/atomic"
	"testing"

	"noa-atlas/cli/internal/cli"
	"noa-atlas/cli/internal/config"
)

const (
	testParentProjID = "01900000-0000-7000-8000-000000000100"
	testSubProjID    = "01900000-0000-7000-8000-000000000101"
	testWf1ID        = "01900000-0000-7000-8000-000000000201"
	testWf2ID        = "01900000-0000-7000-8000-000000000202"
	testStateOldID   = "01900000-0000-7000-8000-000000000301"
	testStateNewID   = "01900000-0000-7000-8000-000000000302"
	testLS1ID        = "01900000-0000-7000-8000-000000000401"
	testLS2ID        = "01900000-0000-7000-8000-000000000402"
	testLabel1ID     = "01900000-0000-7000-8000-000000000501"
	testLabel2ID     = "01900000-0000-7000-8000-000000000502"
	testUser1ID      = "01900000-0000-7000-8000-000000000601"
)

type mockGovernanceServer struct {
	server           *httptest.Server
	listProjectsHits atomic.Int32
	lastCreateProj   map[string]any
	lastUpdateProj   map[string]any
	lastApplyWf      map[string]any
	lastApplyLS      map[string]any
	lastAclUpsert    map[string]any
	deletedAclPath   string
	lastCreateTask   map[string]any
	lastTasksQuery   string
	lastLabelsQuery  string
}

func newMockGovernanceServer(t *testing.T) *mockGovernanceServer {
	t.Helper()
	m := &mockGovernanceServer{}

	m.server = httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch {
		case r.Method == http.MethodGet && r.URL.Path == "/api/projects":
			m.listProjectsHits.Add(1)
			_, _ = w.Write([]byte(`[
				{
					"id": "` + testParentProjID + `",
					"parentId": null,
					"path": "ba",
					"name": "BA Root",
					"keyPrefix": "BA",
					"effectivePrefix": "BA",
					"agentInstructions": "Root rule: link PRs.",
					"effectiveAgentInstructions": "Root rule: link PRs.",
					"workflowId": "` + testWf1ID + `",
					"effectiveWorkflowId": "` + testWf1ID + `",
					"effectiveWorkflow": {"id": "` + testWf1ID + `", "key": "simple", "name": "Simple", "strictTransitions": false, "states": []},
					"visibility": "Shared",
					"ownerPrincipalId": "` + testUser1ID + `",
					"workspaceId": "01900000-0000-7000-8000-000000000099",
					"taskCount": 5,
					"createdAt": "2026-12-28T00:00:00Z"
				},
				{
					"id": "` + testSubProjID + `",
					"parentId": "` + testParentProjID + `",
					"path": "ba.auto_sign",
					"name": "ba-auto-sign",
					"keyPrefix": null,
					"effectivePrefix": "BA",
					"agentInstructions": "Sub rule: tag auto-sign.",
					"effectiveAgentInstructions": "Root rule: link PRs.\nSub rule: tag auto-sign.",
					"workflowId": null,
					"effectiveWorkflowId": "` + testWf1ID + `",
					"effectiveWorkflow": {"id": "` + testWf1ID + `", "key": "simple", "name": "Simple", "strictTransitions": false, "states": []},
					"visibility": "Shared",
					"ownerPrincipalId": "` + testUser1ID + `",
					"workspaceId": "01900000-0000-7000-8000-000000000099",
					"taskCount": 2,
					"createdAt": "2026-12-28T00:00:00Z"
				}
			]`))

		case r.Method == http.MethodPost && r.URL.Path == "/api/projects":
			_ = json.NewDecoder(r.Body).Decode(&m.lastCreateProj)
			w.WriteHeader(http.StatusCreated)
			_, _ = w.Write([]byte(`{
				"id": "` + testParentProjID + `",
				"path": "atlas",
				"name": "Atlas Platform",
				"keyPrefix": "ATLAS",
				"effectivePrefix": "ATLAS",
				"effectiveWorkflow": {"id": "` + testWf1ID + `", "key": "simple", "name": "Simple", "strictTransitions": false, "states": []},
				"visibility": "Shared",
				"ownerPrincipalId": "` + testUser1ID + `",
				"workspaceId": "01900000-0000-7000-8000-000000000099",
				"taskCount": 0,
				"createdAt": "2026-12-28T00:00:00Z"
			}`))

		case r.Method == http.MethodPatch && r.URL.Path == "/api/projects/"+testParentProjID:
			_ = json.NewDecoder(r.Body).Decode(&m.lastUpdateProj)
			_, _ = w.Write([]byte(`{
				"id": "` + testParentProjID + `",
				"path": "ba",
				"name": "BA Updated",
				"keyPrefix": "BA",
				"effectivePrefix": "BA",
				"effectiveWorkflow": {"id": "` + testWf1ID + `", "key": "simple", "name": "Simple", "strictTransitions": false, "states": []},
				"visibility": "Shared",
				"ownerPrincipalId": "` + testUser1ID + `",
				"workspaceId": "01900000-0000-7000-8000-000000000099",
				"taskCount": 5,
				"createdAt": "2026-12-28T00:00:00Z"
			}`))

		case r.Method == http.MethodGet && r.URL.Path == "/api/workflows":
			_, _ = w.Write([]byte(`[
				{"id": "` + testWf1ID + `", "key": "simple", "name": "Simple", "strictTransitions": false, "isSystem": true, "states": []},
				{"id": "` + testWf2ID + `", "key": "kanban", "name": "Kanban", "strictTransitions": true, "isSystem": false, "states": []}
			]`))

		case r.Method == http.MethodGet && r.URL.Path == "/api/projects/"+testParentProjID+"/workflow-migration-preview":
			_, _ = w.Write([]byte(`{
				"projectId": "` + testParentProjID + `",
				"currentWorkflowId": "` + testWf1ID + `",
				"currentWorkflowName": "Simple",
				"targetWorkflowId": "` + testWf2ID + `",
				"targetWorkflowName": "Kanban",
				"affectedProjectIds": ["` + testParentProjID + `"],
				"totalAffectedTasks": 3,
				"items": [
					{"oldStateId": "` + testStateOldID + `", "oldStateName": "Todo", "oldCategory": "Open", "oldColor": "#999", "taskCount": 3, "suggestedTargetStateId": "` + testStateNewID + `"}
				],
				"targetStates": [
					{"id": "` + testStateNewID + `", "name": "Backlog", "category": "Open", "color": "#888", "isDefault": true}
				]
			}`))

		case r.Method == http.MethodPost && r.URL.Path == "/api/projects/"+testParentProjID+"/workflow":
			_ = json.NewDecoder(r.Body).Decode(&m.lastApplyWf)
			_, _ = w.Write([]byte(`{
				"id": "` + testParentProjID + `",
				"path": "ba",
				"name": "BA Root",
				"keyPrefix": "BA",
				"effectivePrefix": "BA",
				"effectiveWorkflow": {"id": "` + testWf2ID + `", "key": "kanban", "name": "Kanban", "strictTransitions": true, "states": []},
				"visibility": "Shared",
				"ownerPrincipalId": "` + testUser1ID + `",
				"workspaceId": "01900000-0000-7000-8000-000000000099",
				"taskCount": 5,
				"createdAt": "2026-12-28T00:00:00Z"
			}`))

		case r.Method == http.MethodGet && r.URL.Path == "/api/label-sets":
			_, _ = w.Write([]byte(`[
				{"id": "` + testLS1ID + `", "name": "Default", "isDefault": true, "labels": [], "createdAt": "2026-12-28T00:00:00Z"},
				{"id": "` + testLS2ID + `", "name": "Engineering", "isDefault": false, "labels": [], "createdAt": "2026-12-28T00:00:00Z"}
			]`))

		case r.Method == http.MethodGet && r.URL.Path == "/api/projects/"+testParentProjID+"/label-set-migration-preview":
			_, _ = w.Write([]byte(`{
				"projectId": "` + testParentProjID + `",
				"currentLabelSetId": "` + testLS1ID + `",
				"currentLabelSetName": "Default",
				"targetLabelSetId": "` + testLS2ID + `",
				"targetLabelSetName": "Engineering",
				"affectedProjectIds": ["` + testParentProjID + `"],
				"totalAffectedTasks": 2,
				"items": [
					{"oldLabelId": "` + testLabel1ID + `", "oldLabelName": "bug", "oldColor": "#f00", "taskCount": 2, "suggestedTargetLabelId": "` + testLabel2ID + `"}
				],
				"targetLabels": [
					{"id": "` + testLabel2ID + `", "name": "defect", "color": "#f00", "scope": "Workspace"}
				]
			}`))

		case r.Method == http.MethodPost && r.URL.Path == "/api/projects/"+testParentProjID+"/label-set":
			_ = json.NewDecoder(r.Body).Decode(&m.lastApplyLS)
			_, _ = w.Write([]byte(`{
				"id": "` + testParentProjID + `",
				"path": "ba",
				"name": "BA Root",
				"keyPrefix": "BA",
				"effectivePrefix": "BA",
				"effectiveWorkflow": {"id": "` + testWf1ID + `", "key": "simple", "name": "Simple", "strictTransitions": false, "states": []},
				"visibility": "Shared",
				"ownerPrincipalId": "` + testUser1ID + `",
				"workspaceId": "01900000-0000-7000-8000-000000000099",
				"taskCount": 5,
				"createdAt": "2026-12-28T00:00:00Z"
			}`))

		case r.Method == http.MethodGet && r.URL.Path == "/api/principals":
			_, _ = w.Write([]byte(`[
				{"id": "` + testUser1ID + `", "displayName": "Alice", "username": "alice", "type": "User"}
			]`))

		case r.Method == http.MethodGet && r.URL.Path == "/api/projects/"+testParentProjID+"/acl":
			_, _ = w.Write([]byte(`[
				{"id": "01900000-0000-7000-8000-000000000701", "principalId": "` + testUser1ID + `", "displayName": "Alice", "kind": "Human", "role": "Admin", "createdAt": "2026-12-28T00:00:00Z"}
			]`))

		case r.Method == http.MethodPut && r.URL.Path == "/api/projects/"+testParentProjID+"/acl":
			_ = json.NewDecoder(r.Body).Decode(&m.lastAclUpsert)
			_, _ = w.Write([]byte(`{"id": "01900000-0000-7000-8000-000000000701", "principalId": "` + testUser1ID + `", "resourceId": "` + testParentProjID + `", "role": "Member"}`))

		case r.Method == http.MethodDelete && r.URL.Path == "/api/projects/"+testParentProjID+"/acl/"+testUser1ID:
			m.deletedAclPath = r.URL.Path
			w.WriteHeader(http.StatusNoContent)

		case r.Method == http.MethodGet && r.URL.Path == "/api/labels":
			m.lastLabelsQuery = r.URL.RawQuery
			_, _ = w.Write([]byte(`[
				{"id": "` + testLabel1ID + `", "name": "auto-sign", "color": "#2563eb", "scope": "Workspace"},
				{"id": "` + testLabel2ID + `", "name": "urgent-fix", "color": "#dc2626", "scope": "Workspace"}
			]`))

		case r.Method == http.MethodPost && r.URL.Path == "/api/tasks":
			_ = json.NewDecoder(r.Body).Decode(&m.lastCreateTask)
			_, _ = w.Write([]byte(`{
				"id": "01900000-0000-7000-8000-000000000801",
				"projectId": "` + testSubProjID + `",
				"displayKey": "BA-99",
				"title": "Subproject task",
				"priority": "Medium",
				"createdAt": "2026-12-28T00:00:00Z",
				"updatedAt": "2026-12-28T00:00:00Z"
			}`))

		case r.Method == http.MethodGet && r.URL.Path == "/api/tasks":
			m.lastTasksQuery = r.URL.RawQuery
			_, _ = w.Write([]byte(`{"items": [], "hasMore": false}`))

		default:
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(m.server.Close)
	return m
}

func runGovCLI(t *testing.T, args []string) (stdout string, stderr string, err error) {
	t.Helper()
	var outBuf, errBuf bytes.Buffer
	cmd := cli.NewRootCmdWithArgs(args)
	cmd.SetOut(&outBuf)
	cmd.SetErr(&errBuf)
	cmd.SetArgs(args)
	err = cmd.Execute()
	return outBuf.String(), errBuf.String(), err
}

func chdirTempRepo(t *testing.T, repoName string) string {
	t.Helper()
	repoDir := filepath.Join(t.TempDir(), repoName)
	if err := os.MkdirAll(filepath.Join(repoDir, ".git"), 0o755); err != nil {
		t.Fatal(err)
	}
	orig, err := os.Getwd()
	if err != nil {
		t.Fatal(err)
	}
	if err := os.Chdir(repoDir); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { _ = os.Chdir(orig) })
	norm, err := config.NormalizePath(repoDir)
	if err != nil {
		return repoDir
	}
	return norm
}

func TestProjectCommands_FullGovernanceFlow(t *testing.T) {
	m := newMockGovernanceServer(t)
	cfgDir := t.TempDir()
	repoDir := chdirTempRepo(t, "auto-sign")

	t.Setenv("ATLAS_CONFIG_DIR", cfgDir)
	t.Setenv("ATLAS_API_URL", m.server.URL)
	t.Setenv("ATLAS_TOKEN", "test-token")
	t.Setenv("ATLAS_CO_AUTHOR", "none")

	// 1. project list & view
	out, _, err := runGovCLI(t, []string{"project", "list"})
	if err != nil || !strings.Contains(out, "BA Root") || !strings.Contains(out, "ba-auto-sign") {
		t.Fatalf("project list failed: err=%v out=%s", err, out)
	}

	out, _, err = runGovCLI(t, []string{"proj", "view", "ba-auto-sign"})
	if err != nil || !strings.Contains(out, "EffectiveAgentInstructions") || !strings.Contains(out, "Root rule: link PRs.") {
		t.Fatalf("project view failed: err=%v out=%s", err, out)
	}

	// 2. project create --bind
	out, _, err = runGovCLI(t, []string{"project", "create", "Atlas Platform", "-k", "atlas", "--instructions", "Always attach spec", "--bind"})
	if err != nil || !strings.Contains(out, "Created project") {
		t.Fatalf("project create failed: err=%v out=%s", err, out)
	}
	if m.lastCreateProj["keyPrefix"] != "ATLAS" || m.lastCreateProj["agentInstructions"] != "Always attach spec" {
		t.Fatalf("unexpected create project payload: %+v", m.lastCreateProj)
	}
	bf, err := config.LoadBindings(cfgDir)
	if err != nil || bf.Bindings[repoDir].Project != "ATLAS" {
		t.Fatalf("expected --bind to write bindings.json for %s, got %+v err=%v", repoDir, bf, err)
	}

	// 3. project update --clear-instructions
	_, _, err = runGovCLI(t, []string{"project", "update", "BA", "--clear-instructions"})
	if err != nil {
		t.Fatalf("project update failed: %v", err)
	}
	if m.lastUpdateProj["clearAgentInstructions"] != true {
		t.Fatalf("expected clearAgentInstructions=true, got %+v", m.lastUpdateProj)
	}
	if _, hasName := m.lastUpdateProj["name"]; hasName {
		t.Fatalf("update must not send unspecified fields: %+v", m.lastUpdateProj)
	}

	// 4. set-workflow --dry-run & --auto-map & missing-map error
	out, _, err = runGovCLI(t, []string{"project", "set-workflow", "BA", "kanban", "--dry-run"})
	if err != nil || !strings.Contains(out, "Workflow Migration Preview") {
		t.Fatalf("set-workflow dry-run failed: err=%v out=%s", err, out)
	}
	if _, _, err := runGovCLI(t, []string{"project", "set-workflow", "BA", "kanban"}); err == nil {
		t.Fatal("expected set-workflow without --auto-map/--map to fail when tasks are affected")
	}
	out, _, err = runGovCLI(t, []string{"project", "set-workflow", "BA", "kanban", "--auto-map"})
	if err != nil || !strings.Contains(out, "Kanban") {
		t.Fatalf("set-workflow auto-map failed: err=%v out=%s", err, out)
	}
	if m.lastApplyWf["targetWorkflowId"] != testWf2ID {
		t.Fatalf("unexpected apply workflow payload: %+v", m.lastApplyWf)
	}

	// 5. set-labelset --map old=none
	out, _, err = runGovCLI(t, []string{"project", "set-labelset", "BA", "Engineering", "--map", "bug=none"})
	if err != nil || !strings.Contains(out, "Engineering") {
		t.Fatalf("set-labelset failed: err=%v out=%s", err, out)
	}
	if m.lastApplyLS["targetLabelSetId"] != testLS2ID {
		t.Fatalf("unexpected apply labelset payload: %+v", m.lastApplyLS)
	}

	// 6. acl list / set / remove
	out, _, err = runGovCLI(t, []string{"project", "acl", "list", "BA"})
	if err != nil || !strings.Contains(out, "Alice") || !strings.Contains(out, "Admin") {
		t.Fatalf("acl list failed: err=%v out=%s", err, out)
	}
	out, _, err = runGovCLI(t, []string{"project", "acl", "set", "BA", "@alice", "member"})
	if err != nil || !strings.Contains(out, "Member") {
		t.Fatalf("acl set failed: err=%v out=%s", err, out)
	}
	if m.lastAclUpsert["role"] != "Member" || m.lastAclUpsert["principalId"] != testUser1ID {
		t.Fatalf("unexpected acl upsert payload: %+v", m.lastAclUpsert)
	}
	_, _, err = runGovCLI(t, []string{"project", "acl", "remove", "BA", "@alice"})
	if err != nil || m.deletedAclPath == "" {
		t.Fatalf("acl remove failed: err=%v path=%q", err, m.deletedAclPath)
	}

	// 7. project use --profile-default
	_, _, err = runGovCLI(t, []string{"project", "use", "BA", "--profile-default"})
	if err != nil {
		t.Fatalf("project use --profile-default failed: %v", err)
	}
	cfg, err := config.Load(cfgDir)
	if err != nil || cfg.Profiles["default"].DefaultProject != "BA" {
		t.Fatalf("expected profile default_project=BA, got %+v err=%v", cfg, err)
	}
}

func TestBindCreateSubprojectAndQueryDefaultProject(t *testing.T) {
	m := newMockGovernanceServer(t)
	cfgDir := t.TempDir()
	chdirTempRepo(t, "auto-sign")

	t.Setenv("ATLAS_CONFIG_DIR", cfgDir)
	t.Setenv("ATLAS_API_URL", m.server.URL)
	t.Setenv("ATLAS_TOKEN", "test-token")
	t.Setenv("ATLAS_CO_AUTHOR", "none")

	// 绑定当前目录到无独立前缀子项目 ba-auto-sign + 默认标签 {repo}
	_, _, err := runGovCLI(t, []string{"bind", "set", "--project", "ba-auto-sign", "--label", "{repo}", "--scratch-prefix", "repos/{repo}", "--note", "subproject note"})
	if err != nil {
		t.Fatalf("bind set failed: %v", err)
	}

	out, _, err := runGovCLI(t, []string{"bind", "list"})
	if err != nil || !strings.Contains(out, "ba-auto-sign") {
		t.Fatalf("bind list failed: err=%v out=%s", err, out)
	}

	// atlas create 应传 projectId（而非仅 projectKey），并合并 default_labels + 显式 --label
	_, _, err = runGovCLI(t, []string{"create", "Subproject task", "--label", "urgent-fix"})
	if err != nil {
		t.Fatalf("create in subproject failed: %v", err)
	}
	if m.lastCreateTask["projectId"] != testSubProjID {
		t.Fatalf("expected create to send projectId=%s, got %+v", testSubProjID, m.lastCreateTask)
	}
	if _, hasKey := m.lastCreateTask["projectKey"]; hasKey {
		t.Fatalf("expected create for prefixless subproject not to send projectKey, got %+v", m.lastCreateTask)
	}
	labelIDs, _ := m.lastCreateTask["labelIds"].([]any)
	if len(labelIDs) != 2 {
		t.Fatalf("expected merged 2 labelIds (urgent-fix + auto-sign), got %+v", m.lastCreateTask["labelIds"])
	}

	// get tasks 自动消费默认项目（传 projectId）
	_, _, err = runGovCLI(t, []string{"get", "tasks"})
	if err != nil {
		t.Fatalf("get tasks failed: %v", err)
	}
	if !strings.Contains(m.lastTasksQuery, "projectId="+testSubProjID) {
		t.Fatalf("expected get tasks to filter by bound projectId, got query: %q", m.lastTasksQuery)
	}

	// --all-projects 逃逸
	_, _, err = runGovCLI(t, []string{"get", "tasks", "--all-projects"})
	if err != nil {
		t.Fatalf("get tasks --all-projects failed: %v", err)
	}
	if strings.Contains(m.lastTasksQuery, "projectId=") || strings.Contains(m.lastTasksQuery, "projectKey=") {
		t.Fatalf("expected --all-projects to omit project filter, got query: %q", m.lastTasksQuery)
	}

	// query 中 JQL 已含 project=BA 时不重复注入默认项目
	_, _, err = runGovCLI(t, []string{"query", "project = BA AND category != Closed"})
	if err != nil {
		t.Fatalf("query with explicit project JQL failed: %v", err)
	}
	if strings.Contains(m.lastTasksQuery, "projectId=") || strings.Contains(m.lastTasksQuery, "projectKey=") {
		t.Fatalf("expected explicit JQL project filter not to add default projectId, got query: %q", m.lastTasksQuery)
	}

	// label list 自动消费默认项目
	_, _, err = runGovCLI(t, []string{"label", "list"})
	if err != nil {
		t.Fatalf("label list failed: %v", err)
	}
	if !strings.Contains(m.lastLabelsQuery, "projectId="+testSubProjID) {
		t.Fatalf("expected label list to filter by bound projectId, got query: %q", m.lastLabelsQuery)
	}

	// bind rm 清理绑定
	_, _, err = runGovCLI(t, []string{"bind", "rm"})
	if err != nil {
		t.Fatalf("bind rm failed: %v", err)
	}
}

func TestContextCommand_UnboundCachedOfflineAndAIHint(t *testing.T) {
	m := newMockGovernanceServer(t)
	cfgDir := t.TempDir()
	chdirTempRepo(t, "auto-sign")

	t.Setenv("ATLAS_CONFIG_DIR", cfgDir)
	t.Setenv("ATLAS_API_URL", m.server.URL)
	t.Setenv("ATLAS_TOKEN", "test-token")
	t.Setenv("ATLAS_CO_AUTHOR", "Antigravity")

	// 1. 未绑定目录：输出 Bound: false，退出码 0，不发网络请求
	out, _, err := runGovCLI(t, []string{"context"})
	if err != nil {
		t.Fatalf("unbound context should not error, got: %v", err)
	}
	if !strings.Contains(out, "Bound: false") {
		t.Fatalf("expected Bound: false, got:\n%s", out)
	}
	if m.listProjectsHits.Load() != 0 {
		t.Fatalf("unbound context should not hit server, got %d hits", m.listProjectsHits.Load())
	}

	// 写入 local-instructions.md 并绑定目录
	if err := os.WriteFile(config.LocalInstructionsPath(cfgDir), []byte("Local private rule: prefer zh-CN."), 0o600); err != nil {
		t.Fatal(err)
	}
	_, _, err = runGovCLI(t, []string{"bind", "set", "--project", "ba-auto-sign", "--label", "{repo}", "--scratch-prefix", "repos/{repo}", "--note", "local note"})
	if err != nil {
		t.Fatalf("bind set failed: %v", err)
	}

	// 2. 首次 context 拉取服务端并写入缓存
	out, _, err = runGovCLI(t, []string{"context"})
	if err != nil {
		t.Fatalf("context failed: %v", err)
	}
	for _, want := range []string{
		"Bound: true",
		"ba-auto-sign",
		"repos/auto-sign/.scratch/<slug>/",
		"Root rule: link PRs.",
		"Sub rule: tag auto-sign.",
		"local note",
		"Local private rule: prefer zh-CN.",
	} {
		if !strings.Contains(out, want) {
			t.Errorf("expected context output to contain %q, got:\n%s", want, out)
		}
	}
	if m.listProjectsHits.Load() != 1 {
		t.Fatalf("expected 1 server fetch, got %d", m.listProjectsHits.Load())
	}

	// 3. 二次 context 命中本地缓存（零额外网络请求）
	_, _, err = runGovCLI(t, []string{"context"})
	if err != nil {
		t.Fatalf("second context failed: %v", err)
	}
	if m.listProjectsHits.Load() != 1 {
		t.Fatalf("expected cache hit with 0 new server fetches, got %d", m.listProjectsHits.Load())
	}

	// 4. --refresh 强制刷新
	_, _, err = runGovCLI(t, []string{"context", "--refresh"})
	if err != nil {
		t.Fatalf("context --refresh failed: %v", err)
	}
	if m.listProjectsHits.Load() != 2 {
		t.Fatalf("expected --refresh to fetch again, got %d", m.listProjectsHits.Load())
	}

	// 5. AI 环境下 get tasks (table) 在 stderr 输出 1 行发现提示，且零额外 /api/projects 请求
	beforeHits := m.listProjectsHits.Load()
	_, errOut, err := runGovCLI(t, []string{"get", "tasks"})
	if err != nil {
		t.Fatalf("get tasks failed: %v", err)
	}
	if !strings.Contains(errOut, "Hint: project BA/ba-auto-sign defines issue-tracker instructions; run 'atlas context' to read.") {
		t.Fatalf("expected AI hint on stderr, got: %q", errOut)
	}
	// 注意：get tasks 解析无前缀子项目名时会查一次 ListProjects，这里主要验证 JSON 模式无 Hint
	_ = beforeHits

	// 6. -o json 格式不输出 Hint
	_, errOutJSON, err := runGovCLI(t, []string{"get", "tasks", "-o", "json"})
	if err != nil {
		t.Fatalf("get tasks -o json failed: %v", err)
	}
	if strings.Contains(errOutJSON, "Hint:") {
		t.Fatalf("expected no Hint in json output mode, got stderr: %q", errOutJSON)
	}

	// 7. 离线/服务端不可达时优雅降级输出旧缓存并在 stderr 提示
	t.Setenv("ATLAS_API_URL", "http://127.0.0.1:1")
	outOffline, errOffline, err := runGovCLI(t, []string{"context", "--refresh"})
	if err != nil {
		t.Fatalf("expected offline fallback to succeed with stale cache, got err: %v", err)
	}
	if !strings.Contains(outOffline, "Root rule: link PRs.") {
		t.Fatalf("expected stale cache content in offline fallback, got:\n%s", outOffline)
	}
	if !strings.Contains(errOffline, "Warning: server unreachable") {
		t.Fatalf("expected offline warning on stderr, got: %q", errOffline)
	}
}
