package cli_test

import (
	"bytes"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli"
	"noa-atlas/cli/internal/config"
)

const (
	testWorkspaceDefaultID = "01900000-0000-7000-8000-000000000701"
	testWorkspaceAcmeID    = "01900000-0000-7000-8000-000000000702"
	testWorkspaceDupID     = "01900000-0000-7000-8000-000000000704"
	testWorkspaceNewID     = "01900000-0000-7000-8000-000000000703"
)

func newMockWorkspaceServer(t *testing.T) (*httptest.Server, *string, *map[string]any, *sync.Mutex) {
	t.Helper()
	var mu sync.Mutex
	var lastWorkspaceHeader string
	var lastCreatePayload map[string]any

	workspaces := []map[string]any{
		{
			"id":               testWorkspaceDefaultID,
			"name":             "Default Workspace",
			"description":      "默认工作区",
			"ownerPrincipalId": testCreatorID,
			"isDefault":        true,
			"myRole":           "Owner",
			"memberCount":      3,
			"projectCount":     5,
			"createdAt":        "2026-12-24T00:00:00Z",
			"updatedAt":        "2026-12-24T00:00:00Z",
		},
		{
			"id":               testWorkspaceAcmeID,
			"name":             "Acme Corp",
			"description":      "Acme 团队工作区",
			"ownerPrincipalId": testCreatorID,
			"isDefault":        false,
			"myRole":           "Admin",
			"memberCount":      8,
			"projectCount":     12,
			"createdAt":        "2026-12-24T01:00:00Z",
			"updatedAt":        "2026-12-24T01:00:00Z",
		},
		{
			"id":               testWorkspaceDupID,
			"name":             "Shared Name",
			"description":      "同名空间 A",
			"ownerPrincipalId": testCreatorID,
			"isDefault":        false,
			"myRole":           "Member",
			"memberCount":      2,
			"projectCount":     1,
			"createdAt":        "2026-12-24T02:00:00Z",
			"updatedAt":        "2026-12-24T02:00:00Z",
		},
		{
			"id":               "01900000-0000-7000-8000-000000000705",
			"name":             "Shared Name",
			"description":      "同名空间 B",
			"ownerPrincipalId": testCreatorID,
			"isDefault":        false,
			"myRole":           "Owner",
			"memberCount":      1,
			"projectCount":     0,
			"createdAt":        "2026-12-24T03:00:00Z",
			"updatedAt":        "2026-12-24T03:00:00Z",
		},
	}

	mux := http.NewServeMux()
	mux.HandleFunc("/api/workspaces", func(w http.ResponseWriter, r *http.Request) {
		mu.Lock()
		lastWorkspaceHeader = r.Header.Get(api.WorkspaceHeaderName)
		mu.Unlock()

		switch r.Method {
		case http.MethodGet:
			writeJSON(w, http.StatusOK, workspaces)
		case http.MethodPost:
			var body map[string]any
			if err := json.NewDecoder(r.Body).Decode(&body); err != nil {
				writeJSON(w, http.StatusBadRequest, api.ApiErrorResponse{Code: "bad_request", Error: err.Error()})
				return
			}
			mu.Lock()
			lastCreatePayload = body
			mu.Unlock()

			writeJSON(w, http.StatusCreated, map[string]any{
				"id":               testWorkspaceNewID,
				"name":             body["name"],
				"description":      body["description"],
				"ownerPrincipalId": testCreatorID,
				"isDefault":        false,
				"myRole":           "Owner",
				"memberCount":      1,
				"projectCount":     0,
				"createdAt":        "2026-12-24T02:00:00Z",
				"updatedAt":        "2026-12-24T02:00:00Z",
			})
		default:
			w.WriteHeader(http.StatusMethodNotAllowed)
		}
	})

	mux.HandleFunc("/api/workspaces/", func(w http.ResponseWriter, r *http.Request) {
		rest := strings.TrimPrefix(r.URL.Path, "/api/workspaces/")
		if strings.HasSuffix(rest, "/default") && r.Method == http.MethodPut {
			targetID := strings.TrimSuffix(rest, "/default")
			for i := range workspaces {
				workspaces[i]["isDefault"] = workspaces[i]["id"] == targetID
			}
			for _, ws := range workspaces {
				if ws["id"] == targetID {
					writeJSON(w, http.StatusOK, ws)
					return
				}
			}
			writeJSON(w, http.StatusNotFound, api.ApiErrorResponse{Code: "workspace_not_found", Error: "未找到工作区"})
			return
		}
		for _, ws := range workspaces {
			if ws["id"] == rest {
				writeJSON(w, http.StatusOK, ws)
				return
			}
		}
		writeJSON(w, http.StatusNotFound, api.ApiErrorResponse{
			Code:  "workspace_not_found",
			Error: "工作区不存在或无访问权限。",
		})
	})

	mux.HandleFunc("/api/projects", func(w http.ResponseWriter, r *http.Request) {
		mu.Lock()
		lastWorkspaceHeader = r.Header.Get(api.WorkspaceHeaderName)
		mu.Unlock()
		writeJSON(w, http.StatusOK, []any{})
	})

	return httptest.NewServer(mux), &lastWorkspaceHeader, &lastCreatePayload, &mu
}

func TestWorkspaceCommands_ListUseSetDefaultCreate(t *testing.T) {
	srv, _, lastCreatePayload, mu := newMockWorkspaceServer(t)
	defer srv.Close()

	cfgHome := t.TempDir()
	t.Setenv("XDG_CONFIG_HOME", cfgHome)
	t.Setenv("ATLAS_PROFILE", "")
	t.Setenv("ATLAS_API_URL", "")
	t.Setenv("ATLAS_TOKEN", "test-pat-token")
	t.Setenv("ATLAS_WORKSPACE", "")

	dir, err := config.Dir()
	if err != nil {
		t.Fatalf("config.Dir() error: %v", err)
	}
	if err := config.Save(dir, &config.Config{
		CurrentProfile: "default",
		Profiles: map[string]config.Profile{
			"default": {
				APIURL:   srv.URL,
				AuthType: "pat",
			},
		},
	}); err != nil {
		t.Fatalf("config.Save() error: %v", err)
	}

	t.Run("workspace list table without SLUG column", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"workspace", "list"})
		if err := cmd.Execute(); err != nil {
			t.Fatalf("workspace list failed: %v", err)
		}
		out := stdout.String()
		if strings.Contains(out, "SLUG") {
			t.Errorf("expected table output not to contain SLUG column, got:\n%s", out)
		}
		for _, want := range []string{"ID", "NAME", "ROLE", "DEFAULT", "MEMBERS", "PROJECTS", testWorkspaceDefaultID, "Default Workspace", "Owner", "yes", "3", "5", testWorkspaceAcmeID, "Acme Corp", "Admin", "no", "8", "12"} {
			if !strings.Contains(out, want) {
				t.Errorf("expected table output to contain %q, got:\n%s", want, out)
			}
		}
	})

	t.Run("workspace list --json", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"workspace", "list", "--json"})
		if err := cmd.Execute(); err != nil {
			t.Fatalf("workspace list --json failed: %v", err)
		}
		var items []api.WorkspaceResponse
		if err := json.Unmarshal(stdout.Bytes(), &items); err != nil {
			t.Fatalf("invalid json output: %v\n%s", err, stdout.String())
		}
		if len(items) < 2 || items[1].Name != "Acme Corp" || items[1].MemberCount != 8 || items[1].ProjectCount != 12 {
			t.Fatalf("unexpected decoded workspaces: %+v", items)
		}
	})

	t.Run("workspace use resolves name client-side and saves UUID", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"workspace", "use", "acme corp"})
		if err := cmd.Execute(); err != nil {
			t.Fatalf("workspace use acme corp failed: %v", err)
		}

		cfg, err := config.Load(dir)
		if err != nil {
			t.Fatalf("config.Load failed: %v", err)
		}
		if got := cfg.Profiles["default"].DefaultWorkspace; got != testWorkspaceAcmeID {
			t.Fatalf("expected default_workspace=%s, got %q", testWorkspaceAcmeID, got)
		}
	})

	t.Run("workspace use reports ambiguity for duplicate names", func(t *testing.T) {
		cmd := cli.NewRootCmd()
		cmd.SilenceUsage = true
		cmd.SilenceErrors = true
		cmd.SetArgs([]string{"workspace", "use", "Shared Name"})
		err := cmd.Execute()
		if err == nil {
			t.Fatal("expected ambiguity error for duplicate workspace name, got nil")
		}
		if !strings.Contains(err.Error(), "ambiguous_workspace_name") || !strings.Contains(err.Error(), testWorkspaceDupID) {
			t.Fatalf("expected ambiguous_workspace_name with candidate IDs, got %v", err)
		}
	})

	t.Run("workspace use nonexistent workspace fails without overwriting config", func(t *testing.T) {
		cmd := cli.NewRootCmd()
		cmd.SilenceUsage = true
		cmd.SilenceErrors = true
		cmd.SetArgs([]string{"workspace", "use", "does-not-exist"})
		err := cmd.Execute()
		if err == nil {
			t.Fatal("expected error for nonexistent workspace, got nil")
		}
		if !strings.Contains(err.Error(), "workspace_not_found") {
			t.Fatalf("expected workspace_not_found error, got %v", err)
		}

		cfg, err := config.Load(dir)
		if err != nil {
			t.Fatalf("config.Load failed: %v", err)
		}
		if got := cfg.Profiles["default"].DefaultWorkspace; got != testWorkspaceAcmeID {
			t.Fatalf("expected default_workspace to remain %s, got %q", testWorkspaceAcmeID, got)
		}
	})

	t.Run("workspace set-default updates server-side default", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"workspace", "set-default", "Acme Corp", "--json"})
		if err := cmd.Execute(); err != nil {
			t.Fatalf("workspace set-default failed: %v", err)
		}
		var updated api.WorkspaceResponse
		if err := json.Unmarshal(stdout.Bytes(), &updated); err != nil {
			t.Fatalf("invalid json output: %v", err)
		}
		if updated.Id.String() != testWorkspaceAcmeID || !updated.IsDefault {
			t.Fatalf("expected Acme Corp to be default, got %+v", updated)
		}
	})

	t.Run("workspace create sends payload without slug", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"workspace", "create", "Platform Team", "--description", "核心平台组", "--json"})
		if err := cmd.Execute(); err != nil {
			t.Fatalf("workspace create failed: %v", err)
		}

		mu.Lock()
		payload := *lastCreatePayload
		mu.Unlock()
		if payload["name"] != "Platform Team" || payload["description"] != "核心平台组" {
			t.Fatalf("unexpected create payload: %+v", payload)
		}
		if _, hasSlug := payload["slug"]; hasSlug {
			t.Fatalf("expected create payload to omit slug, got %+v", payload)
		}

		var created api.WorkspaceResponse
		if err := json.Unmarshal(stdout.Bytes(), &created); err != nil {
			t.Fatalf("invalid create json output: %v\n%s", err, stdout.String())
		}
		if created.Name != "Platform Team" {
			t.Fatalf("unexpected created workspace: %+v", created)
		}
	})
}

func TestWorkspaceHeaderPriority_FlagOverridesEnvOverridesProfile(t *testing.T) {
	srv, lastWorkspaceHeader, _, mu := newMockWorkspaceServer(t)
	defer srv.Close()

	cfgHome := t.TempDir()
	t.Setenv("XDG_CONFIG_HOME", cfgHome)
	t.Setenv("ATLAS_PROFILE", "")
	t.Setenv("ATLAS_API_URL", "")
	t.Setenv("ATLAS_TOKEN", "test-pat-token")
	t.Setenv("ATLAS_WORKSPACE", "")

	dir, err := config.Dir()
	if err != nil {
		t.Fatalf("config.Dir() error: %v", err)
	}
	if err := config.Save(dir, &config.Config{
		CurrentProfile: "default",
		Profiles: map[string]config.Profile{
			"default": {
				APIURL:           srv.URL,
				AuthType:         "pat",
				DefaultWorkspace: "ws-profile",
			},
		},
	}); err != nil {
		t.Fatalf("config.Save() error: %v", err)
	}

	runGetProjects := func(args ...string) string {
		t.Helper()
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs(args)
		if err := cmd.Execute(); err != nil {
			t.Fatalf("atlas %v failed: %v", args, err)
		}
		mu.Lock()
		defer mu.Unlock()
		return *lastWorkspaceHeader
	}

	// 1. 回退到 profile.DefaultWorkspace
	if got := runGetProjects("get", "projects"); got != "ws-profile" {
		t.Fatalf("expected X-Workspace-Id=ws-profile, got %q", got)
	}

	// 2. ATLAS_WORKSPACE 覆盖 profile.DefaultWorkspace
	t.Setenv("ATLAS_WORKSPACE", "ws-env")
	if got := runGetProjects("get", "projects"); got != "ws-env" {
		t.Fatalf("expected X-Workspace-Id=ws-env, got %q", got)
	}

	// 3. --workspace flag 覆盖 ATLAS_WORKSPACE 与 profile.DefaultWorkspace
	if got := runGetProjects("--workspace", "ws-flag", "get", "projects"); got != "ws-flag" {
		t.Fatalf("expected X-Workspace-Id=ws-flag, got %q", got)
	}
}
