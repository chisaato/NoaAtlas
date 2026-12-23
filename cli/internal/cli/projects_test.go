package cli_test

import (
	"bytes"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"

	"gopkg.in/yaml.v3"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli"
)

func newMockProjectsServer(t *testing.T) *httptest.Server {
	t.Helper()
	return httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path != "/api/projects" {
			http.NotFound(w, r)
			return
		}
		if r.Header.Get("Authorization") != "Bearer test-pat-token" {
			w.Header().Set("Content-Type", "application/json")
			w.WriteHeader(http.StatusUnauthorized)
			_ = json.NewEncoder(w).Encode(api.ApiErrorResponse{
				Code:  "unauthorized",
				Error: "需要有效的认证令牌。",
			})
			return
		}
		w.Header().Set("Content-Type", "application/json")
		_, _ = w.Write([]byte(`[
			{
				"id": "01900000-0000-7000-8000-000000000010",
				"parentId": null,
				"path": "01900000000070008000000000000010",
				"name": "NoaAtlas Core",
				"description": "核心研发",
				"keyPrefix": "NOA",
				"effectivePrefix": "NOA",
				"namespaceProjectId": "01900000-0000-7000-8000-000000000010",
				"seqCounter": 42,
				"workflowId": "01900000-0000-7000-8000-000000000020",
				"effectiveWorkflow": {
					"id": "01900000-0000-7000-8000-000000000020",
					"key": "simple",
					"name": "Simple",
					"strictTransitions": false,
					"states": []
				},
				"isImplicit": false,
				"visibility": "Shared",
				"ownerPrincipalId": "01900000-0000-7000-8000-000000000001",
				"taskCount": 7,
				"createdAt": "2026-12-24T00:00:00Z"
			}
		]`))
	}))
}

func TestVersionCommand(t *testing.T) {
	var stdout bytes.Buffer
	cmd := cli.NewRootCmd()
	cmd.SetOut(&stdout)
	cmd.SetArgs([]string{"version"})

	if err := cmd.Execute(); err != nil {
		t.Fatalf("version command failed: %v", err)
	}
	if !strings.Contains(stdout.String(), "atlas") {
		t.Fatalf("expected version output to mention atlas, got %q", stdout.String())
	}
}

func TestGetProjects_OutputFormatsAndAlias(t *testing.T) {
	srv := newMockProjectsServer(t)
	defer srv.Close()

	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "test-pat-token")

	t.Run("table alias p", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"get", "p"})

		if err := cmd.Execute(); err != nil {
			t.Fatalf("get p failed: %v", err)
		}
		out := stdout.String()
		for _, want := range []string{"PREFIX", "NAME", "VISIBILITY", "TASKS", "NOA", "NoaAtlas Core", "Shared", "7"} {
			if !strings.Contains(out, want) {
				t.Errorf("expected table output to contain %q, got:\n%s", want, out)
			}
		}
	})

	t.Run("wide", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"get", "projects", "-o", "wide"})

		if err := cmd.Execute(); err != nil {
			t.Fatalf("get projects -o wide failed: %v", err)
		}
		out := stdout.String()
		for _, want := range []string{"ID", "WORKFLOW", "01900000-0000-7000-8000-000000000010", "simple"} {
			if !strings.Contains(out, want) {
				t.Errorf("expected wide output to contain %q, got:\n%s", want, out)
			}
		}
	})

	t.Run("json", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"get", "projects", "-o", "json"})

		if err := cmd.Execute(); err != nil {
			t.Fatalf("get projects -o json failed: %v", err)
		}
		var projects []api.ProjectResponse
		if err := json.Unmarshal(stdout.Bytes(), &projects); err != nil {
			t.Fatalf("invalid json output: %v\n%s", err, stdout.String())
		}
		if len(projects) != 1 || projects[0].Name != "NoaAtlas Core" {
			t.Fatalf("unexpected decoded projects: %+v", projects)
		}
	})

	t.Run("yaml", func(t *testing.T) {
		var stdout bytes.Buffer
		cmd := cli.NewRootCmd()
		cmd.SetOut(&stdout)
		cmd.SetArgs([]string{"get", "projects", "-o", "yaml"})

		if err := cmd.Execute(); err != nil {
			t.Fatalf("get projects -o yaml failed: %v", err)
		}
		var items []map[string]any
		if err := yaml.Unmarshal(stdout.Bytes(), &items); err != nil {
			t.Fatalf("invalid yaml output: %v\n%s", err, stdout.String())
		}
		if len(items) != 1 || items[0]["name"] != "NoaAtlas Core" {
			t.Fatalf("unexpected decoded yaml: %+v", items)
		}
	})
}

func TestGetProjects_ReturnsApiErrorOnUnauthorized(t *testing.T) {
	srv := newMockProjectsServer(t)
	defer srv.Close()

	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "wrong-token")

	cmd := cli.NewRootCmd()
	cmd.SilenceUsage = true
	cmd.SilenceErrors = true
	cmd.SetArgs([]string{"get", "projects"})

	err := cmd.Execute()
	if err == nil {
		t.Fatal("expected error on unauthorized response, got nil")
	}
	if !strings.Contains(err.Error(), "unauthorized") {
		t.Fatalf("expected error to include code unauthorized, got %q", err.Error())
	}
}
