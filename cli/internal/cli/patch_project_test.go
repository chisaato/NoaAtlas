package cli_test

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync"
	"testing"
)

func TestPatchTask_MovesProjectAndResolvesTargetLabels(t *testing.T) {
	const (
		oldProjectID = "01900000-0000-7000-8000-000000000101"
		newProjectID = "01900000-0000-7000-8000-000000000202"
		bugLabelID   = "01900000-0000-7000-8000-000000000303"
	)

	var (
		mu             sync.Mutex
		patchPayload   map[string]any
		labelQueries   []string
		returnedKey    = "NOA-1"
		initialKey     = "#123"
		initialProject = oldProjectID
	)

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		switch {
		case r.Method == http.MethodGet && r.URL.Path == "/api/projects":
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{"id": oldProjectID, "name": "Inbox", "isImplicit": true, "isStarred": false},
				{"id": newProjectID, "name": "NoaAtlas", "keyPrefix": "NOA", "isImplicit": false, "isStarred": true},
			})
		case r.Method == http.MethodGet && r.URL.Path == "/api/labels":
			mu.Lock()
			labelQueries = append(labelQueries, r.URL.Query().Get("projectId"))
			mu.Unlock()
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{"id": bugLabelID, "name": "bug", "color": "#ef4444"},
			})
		case r.Method == http.MethodGet && (r.URL.Path == "/api/tasks/#123" || r.URL.EscapedPath() == "/api/tasks/%23123"):
			_ = json.NewEncoder(w).Encode(map[string]any{
				"id":         "01900000-0000-7000-8000-000000000999",
				"number":     123,
				"displayKey": initialKey,
				"projectId":  initialProject,
				"title":      "Move me",
				"priority":   "Medium",
			})
		case r.Method == http.MethodPatch && (r.URL.Path == "/api/tasks/#123" || r.URL.EscapedPath() == "/api/tasks/%23123"):
			mu.Lock()
			_ = json.NewDecoder(r.Body).Decode(&patchPayload)
			mu.Unlock()
			_ = json.NewEncoder(w).Encode(map[string]any{
				"id":         "01900000-0000-7000-8000-000000000999",
				"number":     123,
				"displayKey": returnedKey,
				"projectId":  newProjectID,
				"title":      "Move me",
				"priority":   "Medium",
			})
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	out, _, err := runAtlasCmd(t, "patch", "#123", "project=NOA", "+label=bug")
	if err != nil {
		t.Fatalf("atlas patch move failed: %v", err)
	}
	if !strings.Contains(out, "Patched #123 -> NOA-1: Move me") {
		t.Fatalf("unexpected output: %q", out)
	}
	if got := patchPayload["moveToProjectId"]; got != newProjectID {
		t.Fatalf("expected moveToProjectId=%s, got %v", newProjectID, got)
	}
	if len(labelQueries) == 0 || labelQueries[0] != newProjectID {
		t.Fatalf("expected label resolution against target project %s, got %v", newProjectID, labelQueries)
	}

	// get projects --starred 过滤验证
	starredOut, _, err := runAtlasCmd(t, "get", "projects", "--starred", "-o", "json")
	if err != nil {
		t.Fatalf("get projects --starred failed: %v", err)
	}
	if !strings.Contains(starredOut, "NoaAtlas") || strings.Contains(starredOut, "Inbox") {
		t.Fatalf("expected only starred project, got:\n%s", starredOut)
	}
}
