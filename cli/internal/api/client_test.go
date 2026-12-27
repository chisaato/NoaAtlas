package api_test

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"

	"noa-atlas/cli/internal/api"
)

func TestListProjects_DeserializesTypedResponseAndSendsBearerToken(t *testing.T) {
	var gotAuth string
	var gotPath string

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		gotAuth = r.Header.Get("Authorization")
		gotPath = r.URL.Path
		w.Header().Set("Content-Type", "application/json")
		w.WriteHeader(http.StatusOK)
		_, _ = w.Write([]byte(`[
			{
				"id": "01900000-0000-7000-8000-000000000010",
				"parentId": null,
				"path": "01900000000070008000000000000010",
				"name": "Core Platform",
				"description": "平台核心项目",
				"keyPrefix": "CORE",
				"effectivePrefix": "CORE",
				"namespaceProjectId": "01900000-0000-7000-8000-000000000010",
				"seqCounter": 12,
				"workflowId": "01900000-0000-7000-8000-000000000020",
				"effectiveWorkflow": {
					"id": "01900000-0000-7000-8000-000000000020",
					"key": "simple",
					"name": "Simple",
					"strictTransitions": false,
					"states": [
						{
							"id": "01900000-0000-7000-8000-000000000021",
							"name": "Todo",
							"category": "Open",
							"color": "#64748b",
							"sortOrder": 1,
							"isDefault": true
						}
					]
				},
				"isImplicit": false,
				"visibility": "Workspace",
				"ownerPrincipalId": "01900000-0000-7000-8000-000000000001",
				"taskCount": 5,
				"createdAt": "2026-12-24T00:00:00Z"
			}
		]`))
	}))
	defer srv.Close()

	client, err := api.NewAtlasClient(srv.URL, "noa_test_pat", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClient failed: %v", err)
	}

	projects, err := client.ListProjects(context.Background())
	if err != nil {
		t.Fatalf("ListProjects failed: %v", err)
	}

	if gotPath != "/api/projects" {
		t.Fatalf("expected path /api/projects, got %q", gotPath)
	}
	if gotAuth != "Bearer noa_test_pat" {
		t.Fatalf("expected Bearer header, got %q", gotAuth)
	}
	if len(projects) != 1 {
		t.Fatalf("expected 1 project, got %d", len(projects))
	}

	p := projects[0]
	if p.Name != "Core Platform" {
		t.Errorf("expected name Core Platform, got %q", p.Name)
	}
	if p.EffectivePrefix == nil || *p.EffectivePrefix != "CORE" {
		t.Errorf("expected effectivePrefix CORE, got %v", p.EffectivePrefix)
	}
	if p.Visibility != api.Workspace {
		t.Errorf("expected visibility Workspace, got %q", p.Visibility)
	}
	if p.EffectiveWorkflow.States[0].Category != api.Open {
		t.Errorf("expected state category Open, got %q", p.EffectiveWorkflow.States[0].Category)
	}
}

func TestListProjects_MapsApiErrorResponse(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		w.WriteHeader(http.StatusUnauthorized)
		_ = json.NewEncoder(w).Encode(api.ApiErrorResponse{
			Code:  "unauthorized",
			Error: "令牌无效或已过期。",
		})
	}))
	defer srv.Close()

	client, err := api.NewAtlasClient(srv.URL, "bad_token", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClient failed: %v", err)
	}

	_, err = client.ListProjects(context.Background())
	if err == nil {
		t.Fatal("expected error, got nil")
	}

	var apiErr *api.APIError
	if !errors.As(err, &apiErr) {
		t.Fatalf("expected *api.APIError, got %T (%v)", err, err)
	}
	if apiErr.StatusCode != http.StatusUnauthorized {
		t.Errorf("expected status 401, got %d", apiErr.StatusCode)
	}
	if apiErr.Code != "unauthorized" {
		t.Errorf("expected code unauthorized, got %q", apiErr.Code)
	}
	if apiErr.Message != "令牌无效或已过期。" {
		t.Errorf("expected message 令牌无效或已过期。, got %q", apiErr.Message)
	}
}

func TestGetMe_MapsNonJsonErrorFallback(t *testing.T) {
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "text/plain")
		w.WriteHeader(http.StatusBadGateway)
		_, _ = w.Write([]byte("bad gateway"))
	}))
	defer srv.Close()

	client, err := api.NewAtlasClient(srv.URL, "tok", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClient failed: %v", err)
	}

	_, err = client.GetMe(context.Background())
	if err == nil {
		t.Fatal("expected error, got nil")
	}

	var apiErr *api.APIError
	if !errors.As(err, &apiErr) {
		t.Fatalf("expected *api.APIError, got %T (%v)", err, err)
	}
	if apiErr.StatusCode != http.StatusBadGateway {
		t.Errorf("expected status 502, got %d", apiErr.StatusCode)
	}
}

func TestNewAtlasClientWithWorkspace_InjectsWorkspaceHeaderOnGeneratedAndUploadRequests(t *testing.T) {
	var gotGeneratedHeader string
	var gotUploadHeader string
	var gotEmptyHeader string

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch r.URL.Path {
		case "/api/projects":
			if r.Header.Get("Authorization") == "Bearer no-ws-token" {
				gotEmptyHeader = r.Header.Get(api.WorkspaceHeaderName)
			} else {
				gotGeneratedHeader = r.Header.Get(api.WorkspaceHeaderName)
			}
			w.WriteHeader(http.StatusOK)
			_, _ = w.Write([]byte(`[]`))
		case "/api/attachments":
			gotUploadHeader = r.Header.Get(api.WorkspaceHeaderName)
			w.WriteHeader(http.StatusOK)
			_, _ = w.Write([]byte(`{
				"id": "01900000-0000-7000-8000-000000000900",
				"fileName": "note.txt",
				"contentType": "text/plain",
				"sizeBytes": 5,
				"url": "/api/attachments/01900000-0000-7000-8000-000000000900",
				"createdAt": "2026-12-24T00:00:00Z"
			}`))
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	// 带 workspace 的客户端应在生成接口和 UploadAttachment 均注入 X-Workspace-Id
	wsClient, err := api.NewAtlasClientWithWorkspace(srv.URL, "ws-token", "acme-eng", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClientWithWorkspace failed: %v", err)
	}
	if _, err := wsClient.ListProjects(context.Background()); err != nil {
		t.Fatalf("ListProjects failed: %v", err)
	}
	if gotGeneratedHeader != "acme-eng" {
		t.Fatalf("expected X-Workspace-Id=acme-eng on generated request, got %q", gotGeneratedHeader)
	}

	tmpFile := filepath.Join(t.TempDir(), "note.txt")
	if err := os.WriteFile(tmpFile, []byte("hello"), 0o600); err != nil {
		t.Fatalf("write temp file: %v", err)
	}
	if _, err := wsClient.UploadAttachment(context.Background(), tmpFile, nil, nil); err != nil {
		t.Fatalf("UploadAttachment failed: %v", err)
	}
	if gotUploadHeader != "acme-eng" {
		t.Fatalf("expected X-Workspace-Id=acme-eng on UploadAttachment, got %q", gotUploadHeader)
	}

	// 不带 workspace 的客户端不应发送 X-Workspace-Id
	plainClient, err := api.NewAtlasClient(srv.URL, "no-ws-token", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClient failed: %v", err)
	}
	if _, err := plainClient.ListProjects(context.Background()); err != nil {
		t.Fatalf("ListProjects (no workspace) failed: %v", err)
	}
	if gotEmptyHeader != "" {
		t.Fatalf("expected empty X-Workspace-Id when workspace unset, got %q", gotEmptyHeader)
	}
}

func TestListTasksPageAndListAllTasks(t *testing.T) {
	var cursors []string
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path != "/api/tasks" {
			http.NotFound(w, r)
			return
		}
		cur := r.URL.Query().Get("cursor")
		cursors = append(cursors, cur)
		w.Header().Set("Content-Type", "application/json")
		switch cur {
		case "":
			_, _ = w.Write([]byte(`{
				"items": [{
					"id": "01900000-0000-7000-8000-000000000101",
					"number": 1,
					"displayKey": "NOA-1",
					"projectId": "01900000-0000-7000-8000-000000000010",
					"projectName": "Core",
					"isImplicitProject": false,
					"namespaceProjectId": "01900000-0000-7000-8000-000000000010",
					"seqNum": 1,
					"stateId": "01900000-0000-7000-8000-000000000021",
					"stateName": "Todo",
					"stateCategory": "Open",
					"stateColor": "#64748b",
					"resolution": "None",
					"title": "First",
					"priority": "High",
					"sortOrder": 1,
					"creatorPrincipalId": "01900000-0000-7000-8000-000000000001",
					"childTotal": 0,
					"childDone": 0,
					"unresolvedBlockerCount": 0,
					"isReady": true,
					"cycleIds": [],
					"mountedProjectIds": [],
					"createdAt": "2026-12-24T00:00:00Z",
					"updatedAt": "2026-12-24T00:00:00Z"
				}],
				"hasMore": true,
				"nextCursor": "c2",
				"totalCount": 2
			}`))
		case "c2":
			_, _ = w.Write([]byte(`{
				"items": [{
					"id": "01900000-0000-7000-8000-000000000102",
					"number": 2,
					"displayKey": "NOA-2",
					"projectId": "01900000-0000-7000-8000-000000000010",
					"projectName": "Core",
					"isImplicitProject": false,
					"namespaceProjectId": "01900000-0000-7000-8000-000000000010",
					"seqNum": 2,
					"stateId": "01900000-0000-7000-8000-000000000021",
					"stateName": "Todo",
					"stateCategory": "Open",
					"stateColor": "#64748b",
					"resolution": "None",
					"title": "Second",
					"priority": "Low",
					"sortOrder": 2,
					"creatorPrincipalId": "01900000-0000-7000-8000-000000000001",
					"childTotal": 0,
					"childDone": 0,
					"unresolvedBlockerCount": 0,
					"isReady": true,
					"cycleIds": [],
					"mountedProjectIds": [],
					"createdAt": "2026-12-24T00:00:00Z",
					"updatedAt": "2026-12-24T00:00:00Z"
				}],
				"hasMore": false,
				"nextCursor": null
			}`))
		case "loop":
			_, _ = w.Write([]byte(`{"items": [], "hasMore": true, "nextCursor": "loop"}`))
		}
	}))
	defer srv.Close()

	client, err := api.NewAtlasClient(srv.URL, "pat", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClient failed: %v", err)
	}

	page, err := client.ListTasksPage(context.Background(), &api.ListTasksParams{})
	if err != nil {
		t.Fatalf("ListTasksPage failed: %v", err)
	}
	if len(page.Items) != 1 || !page.HasMore || page.NextCursor == nil || *page.NextCursor != "c2" {
		t.Fatalf("unexpected page: %+v", page)
	}

	cursors = nil
	all, err := client.ListAllTasks(context.Background(), &api.ListTasksParams{})
	if err != nil {
		t.Fatalf("ListAllTasks failed: %v", err)
	}
	if len(all) != 2 || all[0].DisplayKey != "NOA-1" || all[1].DisplayKey != "NOA-2" {
		t.Fatalf("unexpected ListAllTasks result: %+v", all)
	}
	if len(cursors) != 2 || cursors[0] != "" || cursors[1] != "c2" {
		t.Fatalf("unexpected cursor sequence: %v", cursors)
	}

	loopCursor := "loop"
	if _, err := client.ListAllTasks(context.Background(), &api.ListTasksParams{Cursor: &loopCursor}); err == nil {
		t.Fatalf("expected error on repeated pagination cursor")
	}
}

func TestLabelsCRUDClientMethods(t *testing.T) {
	const labelID = "01900000-0000-7000-8000-000000000501"
	var deleted bool
	var gotProjectQuery string

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch {
		case r.URL.Path == "/api/labels" && r.Method == http.MethodGet:
			gotProjectQuery = r.URL.Query().Get("projectId")
			_, _ = w.Write([]byte(`[{
				"id": "` + labelID + `",
				"workspaceId": "01900000-0000-7000-8000-000000000099",
				"projectId": null,
				"name": "Bug",
				"color": "#ef4444",
				"description": "Defect",
				"groupKey": "type",
				"groupName": "类型",
				"scope": "workspace",
				"sortOrder": 1,
				"createdAt": "2026-12-27T00:00:00Z",
				"updatedAt": "2026-12-27T00:00:00Z"
			}]`))
		case r.URL.Path == "/api/labels" && r.Method == http.MethodPost:
			w.WriteHeader(http.StatusCreated)
			_, _ = w.Write([]byte(`{
				"id": "` + labelID + `",
				"workspaceId": "01900000-0000-7000-8000-000000000099",
				"projectId": null,
				"name": "Bug",
				"color": "#ef4444",
				"description": "Defect",
				"groupKey": "type",
				"groupName": "类型",
				"scope": "workspace",
				"sortOrder": 1,
				"createdAt": "2026-12-27T00:00:00Z",
				"updatedAt": "2026-12-27T00:00:00Z"
			}`))
		case r.URL.Path == "/api/labels/"+labelID && r.Method == http.MethodPatch:
			_, _ = w.Write([]byte(`{
				"id": "` + labelID + `",
				"workspaceId": "01900000-0000-7000-8000-000000000099",
				"projectId": null,
				"name": "Bugfix",
				"color": "#dc2626",
				"description": "Defect",
				"groupKey": "type",
				"groupName": "类型",
				"scope": "workspace",
				"sortOrder": 1,
				"createdAt": "2026-12-27T00:00:00Z",
				"updatedAt": "2026-12-27T00:00:00Z"
			}`))
		case r.URL.Path == "/api/labels/"+labelID && r.Method == http.MethodDelete:
			deleted = true
			w.WriteHeader(http.StatusNoContent)
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	client, err := api.NewAtlasClient(srv.URL, "pat", srv.Client())
	if err != nil {
		t.Fatalf("NewAtlasClient failed: %v", err)
	}

	labels, err := client.ListLabels(context.Background(), nil)
	if err != nil || len(labels) != 1 || labels[0].Name != "Bug" {
		t.Fatalf("ListLabels failed: labels=%+v err=%v", labels, err)
	}
	if gotProjectQuery != "" {
		t.Fatalf("expected empty projectId query, got %q", gotProjectQuery)
	}

	color := "#ef4444"
	created, err := client.CreateLabel(context.Background(), api.CreateLabelRequest{
		Name:  "Bug",
		Color: &color,
	})
	if err != nil || created.Name != "Bug" || created.Id != labels[0].Id {
		t.Fatalf("CreateLabel failed: created=%+v err=%v", created, err)
	}

	newName := "Bugfix"
	updated, err := client.UpdateLabel(context.Background(), created.Id, api.UpdateLabelRequest{
		Name: &newName,
	})
	if err != nil || updated.Name != "Bugfix" {
		t.Fatalf("UpdateLabel failed: updated=%+v err=%v", updated, err)
	}

	if err := client.DeleteLabel(context.Background(), created.Id); err != nil || !deleted {
		t.Fatalf("DeleteLabel failed: deleted=%v err=%v", deleted, err)
	}
}
