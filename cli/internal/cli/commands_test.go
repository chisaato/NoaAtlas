package cli_test

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"regexp"
	"strings"
	"sync"
	"testing"

	"github.com/spf13/cobra"
	"github.com/spf13/pflag"
	"gopkg.in/yaml.v3"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli"
	"noa-atlas/cli/internal/compat"
	"noa-atlas/cli/internal/taskdoc"
)

const (
	testProjectID    = "01900000-0000-7000-8000-000000000010"
	testWorkflowID   = "01900000-0000-7000-8000-000000000020"
	testStateTodoID  = "01900000-0000-7000-8000-000000000021"
	testStateProgID  = "01900000-0000-7000-8000-000000000022"
	testStateDoneID  = "01900000-0000-7000-8000-000000000023"
	testTaskID       = "01900000-0000-7000-8000-000000000100"
	testCycleID      = "01900000-0000-7000-8000-000000000200"
	testCycle2ID     = "01900000-0000-7000-8000-000000000201"
	testViewID       = "01900000-0000-7000-8000-000000000300"
	testAliceID      = "01900000-0000-7000-8000-000000000401"
	testBobID        = "01900000-0000-7000-8000-000000000402"
	testCreatorID    = "01900000-0000-7000-8000-000000000001"
)

type mockContractServer struct {
	server *httptest.Server

	mu               sync.Mutex
	patchCalls       []map[string]any
	lastListQuery    string
	lastCreateBody   map[string]any
	lastCommentBody  map[string]any
	linkCalls        []map[string]any
	lastStarMapQuery string
	cycleAdds        []string
	cycleRemoves     []string
	failPatch400     bool
}

func newMockContractServer(t *testing.T) *mockContractServer {
	t.Helper()
	m := &mockContractServer{}

	taskDetailJSON := func() map[string]any {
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
			"shortKey":               nil,
			"aliases":                []string{"NOA-42"},
			"parentTaskId":           testTaskID,
			"parentKey":              "NOA-1",
			"parentTitle":            "Epic Parent",
			"stateId":                testStateTodoID,
			"stateName":              "Todo",
			"stateCategory":          "Open",
			"stateColor":             "#64748b",
			"resolution":             "None",
			"title":                  "Implement Ticket 04",
			"descriptionMd":          "Initial body",
			"emoji":                  nil,
			"priority":               "Medium",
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
			"children":               []any{},
			"links": []map[string]any{
				{
					"sourceTaskId":         testTaskID,
					"sourceKey":            "NOA-42",
					"sourceTitle":          "Implement Ticket 04",
					"sourceCategory":       "Open",
					"targetTaskId":         "01900000-0000-7000-8000-000000000101",
					"targetKey":            "NOA-10",
					"targetTitle":          "Ticket 02 DTO",
					"targetCategory":       "Closed",
					"linkType":             "RelatesTo",
					"linkTypeDefinitionId": "01900000-0000-7000-8000-000000000003",
					"linkTypeKey":          "relates_to",
					"linkTypeName":         "关联",
					"semantics":            "Symmetric",
					"outwardLabel":         "关联",
					"inwardLabel":          "关联",
					"color":                "#64748b",
					"direction":            "Symmetric",
					"perspectiveLabel":     "关联",
					"counterpartTaskId":    "01900000-0000-7000-8000-000000000101",
					"counterpartKey":       "NOA-10",
					"counterpartTitle":     "Ticket 02 DTO",
					"counterpartCategory":  "Closed",
				},
			},
			"activities": []map[string]any{
				{
					"id":               "01900000-0000-7000-8000-000000000500",
					"actorPrincipalId": testAliceID,
					"actorName":        "alice",
					"actorKind":        "Human",
					"action":           "COMMENTED",
					"field":            nil,
					"oldValue":         nil,
					"newValue":         nil,
					"detailMd":         "Looks good to start!",
					"isAgentSummary":   false,
					"createdAt":        "2026-12-24T01:00:00Z",
				},
				{
					"id":               "01900000-0000-7000-8000-000000000501",
					"actorPrincipalId": testAliceID,
					"actorName":        "alice",
					"actorKind":        "Human",
					"action":           "STATE_CHANGED",
					"field":            "state",
					"oldValue":         "Backlog",
					"newValue":         "Todo",
					"detailMd":         "Automated transition note",
					"isAgentSummary":   false,
					"createdAt":        "2026-12-24T01:05:00Z",
				},
			},
			"createdAt": "2026-12-24T00:00:00Z",
			"updatedAt": "2026-12-24T01:00:00Z",
			"closedAt":  nil,
		}
	}

	mux := http.NewServeMux()
	mux.HandleFunc("/api/meta", func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, http.StatusOK, map[string]any{
			"service":       "Noa.Atlas",
			"version":       "0.2.0",
			"commit":        "deadbeef",
			"apiVersion":    2,
			"minCliVersion": "0.1.0",
			"capabilities": []string{
				compat.CapWorkspaces,
				compat.CapTasksParentKey,
				compat.CapLinksExtensible,
				compat.CapLinksDagCrossType,
				compat.CapJqlLinkedIssuesDirectional,
				compat.CapStarMapConstellation,
			},
		})
	})
	mux.HandleFunc("/api/projects", func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, http.StatusOK, []map[string]any{
			{
				"id":                 testProjectID,
				"parentId":           nil,
				"path":               "01900000000070008000000000000010",
				"name":               "NoaAtlas Core",
				"description":        "核心研发",
				"keyPrefix":          "NOA",
				"effectivePrefix":    "NOA",
				"namespaceProjectId": testProjectID,
				"seqCounter":         42,
				"workflowId":         testWorkflowID,
				"effectiveWorkflow": map[string]any{
					"id":                testWorkflowID,
					"key":               "simple",
					"name":              "Simple",
					"strictTransitions": false,
					"states": []map[string]any{
						{"id": testStateTodoID, "name": "Todo", "category": "Open", "color": "#64748b", "isDefault": true, "sortOrder": 1},
						{"id": testStateProgID, "name": "In Progress", "category": "Active", "color": "#3b82f6", "isDefault": false, "sortOrder": 2},
						{"id": testStateDoneID, "name": "Done", "category": "Closed", "color": "#22c55e", "isDefault": false, "sortOrder": 3},
					},
				},
				"isImplicit":       false,
				"visibility":       "Shared",
				"ownerPrincipalId": testCreatorID,
				"taskCount":        7,
				"createdAt":        "2026-12-24T00:00:00Z",
			},
		})
	})

	mux.HandleFunc("/api/workflows", func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, http.StatusOK, []map[string]any{
			{
				"id":                testWorkflowID,
				"key":               "simple",
				"name":              "Simple",
				"description":       "Standard workflow",
				"isSystem":          true,
				"strictTransitions": false,
				"states": []map[string]any{
					{"id": testStateTodoID, "name": "Todo", "category": "Open", "color": "#64748b", "isDefault": true, "sortOrder": 1},
					{"id": testStateProgID, "name": "In Progress", "category": "Active", "color": "#3b82f6", "isDefault": false, "sortOrder": 2},
					{"id": testStateDoneID, "name": "Done", "category": "Closed", "color": "#22c55e", "isDefault": false, "sortOrder": 3},
				},
			},
		})
	})

	mux.HandleFunc("/api/cycles", func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, http.StatusOK, []map[string]any{
			{
				"id":               testCycleID,
				"ownerPrincipalId": testCreatorID,
				"name":             "Sprint 12",
				"goal":             "Ship CLI",
				"startsAt":         "2026-12-01T00:00:00Z",
				"endsAt":           "2026-12-31T00:00:00Z",
				"isActive":         true,
				"taskCount":        5,
				"closedCount":      2,
				"createdAt":        "2026-12-01T00:00:00Z",
			},
			{
				"id":               testCycle2ID,
				"ownerPrincipalId": testCreatorID,
				"name":             "Sprint 13",
				"goal":             "TUI",
				"startsAt":         "2027-01-01T00:00:00Z",
				"endsAt":           "2027-01-14T00:00:00Z",
				"isActive":         false,
				"taskCount":        1,
				"closedCount":      0,
				"createdAt":        "2026-12-15T00:00:00Z",
			},
		})
	})

	mux.HandleFunc("/api/cycles/", func(w http.ResponseWriter, r *http.Request) {
		m.mu.Lock()
		defer m.mu.Unlock()
		if r.Method == http.MethodPost {
			m.cycleAdds = append(m.cycleAdds, r.URL.Path)
			w.WriteHeader(http.StatusNoContent)
			return
		}
		if r.Method == http.MethodDelete {
			m.cycleRemoves = append(m.cycleRemoves, r.URL.Path)
			w.WriteHeader(http.StatusNoContent)
			return
		}
		http.NotFound(w, r)
	})

	mux.HandleFunc("/api/views", func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, http.StatusOK, []map[string]any{
			{
				"id":           testViewID,
				"name":         "Ready Work",
				"jql":          "isReady = true",
				"displayType":  "List",
				"columnAxis":   "state",
				"swimlaneAxis": "none",
				"density":      "compact",
				"isPinned":     true,
				"sortOrder":    1,
				"createdAt":    "2026-12-24T00:00:00Z",
			},
		})
	})

	mux.HandleFunc("/api/principals", func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, http.StatusOK, []map[string]any{
			{
				"id":          testAliceID,
				"username":    "alice",
				"displayName": "Alice Chen",
				"type":        "User",
				"kind":        "Human",
				"avatarUrl":   nil,
				"createdAt":   "2026-12-24T00:00:00Z",
			},
			{
				"id":          testBobID,
				"username":    "bob",
				"displayName": "Bob Lin",
				"type":        "User",
				"kind":        "Human",
				"avatarUrl":   nil,
				"createdAt":   "2026-12-24T00:00:00Z",
			},
		})
	})

	mux.HandleFunc("/api/tasks", func(w http.ResponseWriter, r *http.Request) {
		switch r.Method {
		case http.MethodGet:
			m.mu.Lock()
			m.lastListQuery = r.URL.RawQuery
			m.mu.Unlock()
			writeJSON(w, http.StatusOK, map[string]any{
				"items": []map[string]any{
					{
						"id":                     testTaskID,
						"number":                 42,
						"displayKey":             "NOA-42",
						"projectId":              testProjectID,
						"projectName":            "NoaAtlas Core",
						"projectPrefix":          "NOA",
						"isImplicitProject":      false,
						"namespaceProjectId":     testProjectID,
						"seqNum":                 42,
						"shortKey":               nil,
						"parentTaskId":           testTaskID,
						"parentKey":              "NOA-1",
						"stateId":                testStateTodoID,
						"stateName":              "Todo",
						"stateCategory":          "Open",
						"stateColor":             "#64748b",
						"resolution":             "None",
						"title":                  "Implement Ticket 04",
						"descriptionMd":          "Initial body",
						"emoji":                  nil,
						"priority":               "Medium",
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
						"createdAt":              "2026-12-24T00:00:00Z",
						"updatedAt":              "2026-12-24T01:00:00Z",
						"closedAt":               nil,
					},
				},
				"hasMore":    false,
				"nextCursor": nil,
				"totalCount": 1,
			})
		case http.MethodPost:
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			m.mu.Lock()
			m.lastCreateBody = body
			m.mu.Unlock()
			detail := taskDetailJSON()
			if title, ok := body["title"].(string); ok {
				detail["title"] = title
			}
			writeJSON(w, http.StatusOK, detail)
		default:
			http.Error(w, "method not allowed", http.StatusMethodNotAllowed)
		}
	})

	mux.HandleFunc("/api/link-types", func(w http.ResponseWriter, r *http.Request) {
		writeJSON(w, http.StatusOK, []map[string]any{
			{
				"id":             "01900000-0000-7000-8000-000000000001",
				"key":            "blocks",
				"name":           "阻塞",
				"outwardLabel":   "阻塞",
				"inwardLabel":    "依赖于（被阻塞）",
				"semantics":      "Blocking",
				"enforceAcyclic": true,
				"isSystem":       true,
				"isEnabled":      true,
				"color":          "#f59e0b",
				"sortOrder":      10,
				"usageCount":     1,
			},
			{
				"id":             "01900000-0000-7000-8000-000000000002",
				"key":            "precedes",
				"name":           "先后顺序",
				"outwardLabel":   "先于（前置）",
				"inwardLabel":    "后于（后续）",
				"semantics":      "Directed",
				"enforceAcyclic": true,
				"isSystem":       false,
				"isEnabled":      true,
				"color":          "#3b82f6",
				"sortOrder":      20,
				"usageCount":     0,
			},
		})
	})

	mux.HandleFunc("/api/starmap", func(w http.ResponseWriter, r *http.Request) {
		m.mu.Lock()
		m.lastStarMapQuery = r.URL.RawQuery
		m.mu.Unlock()
		writeJSON(w, http.StatusOK, map[string]any{
			"nodes": []map[string]any{
				{
					"id":                     "01900000-0000-7000-8000-000000000101",
					"number":                 10,
					"displayKey":             "NOA-10",
					"title":                  "Ticket 02 DTO",
					"stateName":              "Done",
					"stateCategory":          "Closed",
					"stateColor":             "#22c55e",
					"priority":               "High",
					"isReady":                false,
					"unresolvedBlockerCount": 0,
					"projectId":              testProjectID,
					"parentTaskId":           nil,
				},
				{
					"id":                     testTaskID,
					"number":                 42,
					"displayKey":             "NOA-42",
					"title":                  "Implement Ticket 04",
					"stateName":              "Todo",
					"stateCategory":          "Open",
					"stateColor":             "#64748b",
					"priority":               "Medium",
					"isReady":                true,
					"unresolvedBlockerCount": 0,
					"projectId":              testProjectID,
					"parentTaskId":           "01900000-0000-7000-8000-000000000101",
				},
			},
			"edges": []map[string]any{
				{
					"source":       "01900000-0000-7000-8000-000000000101",
					"target":       testTaskID,
					"kind":         "Blocks",
					"linkTypeKey":  "blocks",
					"outwardLabel": "阻塞",
					"inwardLabel":  "依赖于（被阻塞）",
					"color":        "#f59e0b",
				},
			},
		})
	})

	mux.HandleFunc("/api/tasks/", func(w http.ResponseWriter, r *http.Request) {
		if strings.HasSuffix(r.URL.Path, "/links") {
			if r.Method == http.MethodPost {
				var body map[string]any
				_ = json.NewDecoder(r.Body).Decode(&body)
				m.mu.Lock()
				m.linkCalls = append(m.linkCalls, body)
				m.mu.Unlock()
				rawType, _ := body["linkTypeKey"].(string)
				rawDir, _ := body["direction"].(string)
				direction := "Outward"
				switch strings.ToLower(rawType) {
				case "blocked_by", "blockedby", "depends_on", "dependson":
					direction = "Inward"
				case "relates_to":
					direction = "Symmetric"
				default:
					if strings.EqualFold(rawDir, "Inward") {
						direction = "Inward"
					} else if strings.EqualFold(rawDir, "Symmetric") {
						direction = "Symmetric"
					}
				}
				semantics := "Blocking"
				outLabel := "阻塞"
				inLabel := "依赖于（被阻塞）"
				if strings.EqualFold(rawType, "relates_to") {
					semantics = "Symmetric"
					outLabel = "关联"
					inLabel = "关联"
				}
				writeJSON(w, http.StatusOK, map[string]any{
					"sourceTaskId":         testTaskID,
					"targetTaskId":         "01900000-0000-7000-8000-000000000101",
					"linkType":             "Blocks",
					"linkTypeDefinitionId": "01900000-0000-7000-8000-000000000001",
					"linkTypeKey":          rawType,
					"outwardLabel":         outLabel,
					"inwardLabel":          inLabel,
					"semantics":            semantics,
					"direction":            direction,
				})
				return
			}
			if r.Method == http.MethodDelete {
				w.WriteHeader(http.StatusNoContent)
				return
			}
		}
		if strings.HasSuffix(r.URL.Path, "/activities") && r.Method == http.MethodPost {
			var body map[string]any
			_ = json.NewDecoder(r.Body).Decode(&body)
			m.mu.Lock()
			m.lastCommentBody = body
			m.mu.Unlock()
			writeJSON(w, http.StatusOK, map[string]any{
				"id":               "01900000-0000-7000-8000-000000000600",
				"taskId":           testTaskID,
				"actorPrincipalId": testAliceID,
				"actorName":        "alice",
				"action":           "COMMENTED",
				"detailMd":         body["contentMd"],
				"isAgentSummary":   false,
				"createdAt":        "2026-12-24T02:00:00Z",
			})
			return
		}

		switch r.Method {
		case http.MethodGet:
			writeJSON(w, http.StatusOK, taskDetailJSON())
		case http.MethodPatch:
			raw, _ := io.ReadAll(r.Body)
			var body map[string]any
			_ = json.Unmarshal(raw, &body)
			m.mu.Lock()
			fail400 := m.failPatch400
			m.patchCalls = append(m.patchCalls, body)
			m.mu.Unlock()
			if fail400 {
				writeJSON(w, http.StatusBadRequest, api.ApiErrorResponse{
					Code:  "invalid_transition",
					Error: "工作流不允许该状态流转",
				})
				return
			}
			detail := taskDetailJSON()
			if title, ok := body["title"].(string); ok {
				detail["title"] = title
			}
			writeJSON(w, http.StatusOK, detail)
		default:
			http.Error(w, "method not allowed", http.StatusMethodNotAllowed)
		}
	})

	m.server = httptest.NewServer(mux)
	t.Cleanup(m.server.Close)
	return m
}

func writeJSON(w http.ResponseWriter, status int, v any) {
	w.Header().Set("Content-Type", "application/json")
	w.WriteHeader(status)
	_ = json.NewEncoder(w).Encode(v)
}

func setupTestEnv(t *testing.T, srvURL string) {
	t.Helper()
	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srvURL)
	t.Setenv("ATLAS_TOKEN", "test-pat-token")
}

func runCLI(t *testing.T, args []string, stdin io.Reader) (string, error) {
	t.Helper()
	var stdout bytes.Buffer
	cmd := cli.NewRootCmd()
	cmd.SilenceUsage = true
	cmd.SilenceErrors = true
	cmd.SetOut(&stdout)
	if stdin != nil {
		cmd.SetIn(stdin)
	}
	cmd.SetArgs(args)
	err := cmd.Execute()
	return stdout.String(), err
}

func TestNoSetDashFlagsAnywhere(t *testing.T) {
	var offenders []string
	var walk func(cmd *cobra.Command)
	walk = func(cmd *cobra.Command) {
		cmd.Flags().VisitAll(func(f *pflag.Flag) {
			if strings.HasPrefix(f.Name, "set-") {
				offenders = append(offenders, fmt.Sprintf("%s --%s", cmd.CommandPath(), f.Name))
			}
		})
		cmd.PersistentFlags().VisitAll(func(f *pflag.Flag) {
			if strings.HasPrefix(f.Name, "set-") {
				offenders = append(offenders, fmt.Sprintf("%s --%s", cmd.CommandPath(), f.Name))
			}
		})
		for _, child := range cmd.Commands() {
			walk(child)
		}
	}
	walk(cli.NewRootCmd())
	if len(offenders) > 0 {
		t.Fatalf("found forbidden --set-* flags: %v", offenders)
	}
}

func TestGetResources_AllFormatsAndAliases(t *testing.T) {
	m := newMockContractServer(t)
	setupTestEnv(t, m.server.URL)

	cases := []struct {
		name     string
		args     []string
		contains []string
	}{
		{"get tasks table alias t", []string{"get", "t"}, []string{"KEY", "NOA-42", "Todo", "Medium", "alice", "Implement Ticket 04"}},
		{"get tasks wide", []string{"get", "tasks", "-o", "wide"}, []string{"CATEGORY", "PROJECT", "READY", "Open", "NOA", "yes"}},
		{"get cycles alias c", []string{"get", "c"}, []string{"NAME", "Sprint 12", "yes", "2/5"}},
		{"get cycles wide", []string{"get", "cycles", "-o", "wide"}, []string{"GOAL", "Ship CLI", testCycleID}},
		{"get views alias v", []string{"get", "v"}, []string{"NAME", "Ready Work", "List", "isReady = true"}},
		{"get views wide", []string{"get", "views", "-o", "wide"}, []string{"DENSITY", "compact", testViewID}},
		{"get workflows alias wf", []string{"get", "wf"}, []string{"KEY", "simple", "Simple", "In Progress"}},
		{"get workflows wide", []string{"get", "workflows", "-o", "wide"}, []string{"SYSTEM", "In Progress(Active)", testWorkflowID}},
		{"describe task", []string{"describe", "task", "NOA-42"}, []string{"NOA-42", "Parent:   NOA-1 (Epic Parent)", "Implement Ticket 04", "Initial body", "关联 <-> NOA-10 [Closed]", "Looks good to start!"}},
		{"get tasks parent and children fields", []string{"get", "tasks", "--fields", "key,parent,children"}, []string{"PARENT", "CHILDREN", "NOA-1", "0/0"}},
		{"graph table", []string{"graph", "-p", "NOA"}, []string{"Nodes: 2", "Ready: 1", "Closed: 1", "Edges: 1", "KEY", "NOA-42", "NOA-10", "Edges:"}},
		{"graph dot", []string{"starmap", "--root", "NOA-42", "-o", "dot"}, []string{"digraph NoaAtlas", `"NOA-10" -> "NOA-42"`, "阻塞"}},
		{"version with server", []string{"version", "-s"}, []string{"atlas ", "server 0.2.0", "apiVersion=2"}},
		{"compat table", []string{"compat"}, []string{"CAPABILITY", "links.extensible", "supported", "starmap.constellation"}},
		{"get link types", []string{"get", "link-types"}, []string{"KEY", "blocks", "precedes", "Blocking", "Directed"}},
		{"get link types markdown", []string{"get", "link-types", "-o", "md"}, []string{"| KEY | NAME |", "| --- | --- |", "| blocks |"}},
		{"link tasks", []string{"link", "NOA-42", "NOA-10", "--type", "blocks"}, []string{"Linked NOA-42 -> NOA-10 (阻塞)"}},
		{"link tasks inward", []string{"link", "NOA-42", "NOA-10", "--type", "blocks", "--direction", "Inward"}, []string{"Linked NOA-42 <- NOA-10 (依赖于（被阻塞） / canonical: NOA-10 阻塞 -> NOA-42)"}},
		{"link tasks blocked_by alias", []string{"link", "NOA-42", "NOA-10", "--type", "blocked_by"}, []string{"Linked NOA-42 <- NOA-10 (依赖于（被阻塞） / canonical: NOA-10 阻塞 -> NOA-42)"}},
		{"link tasks symmetric", []string{"link", "NOA-42", "NOA-10", "--type", "relates_to", "--direction", "Symmetric"}, []string{"Linked NOA-42 <-> NOA-10 (关联)"}},
		{"unlink tasks", []string{"unlink", "NOA-42", "NOA-10", "--type", "blocks"}, []string{"Unlinked NOA-42 and NOA-10 (blocks)"}},
		{"view task", []string{"view", "NOA-42"}, []string{"NOA-42", "Implement Ticket 04", "Initial body"}},
		{"get single task", []string{"get", "t", "NOA-42"}, []string{"NOA-42", "Implement Ticket 04"}},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			out, err := runCLI(t, tc.args, nil)
			if err != nil {
				t.Fatalf("command %v failed: %v", tc.args, err)
			}
			for _, want := range tc.contains {
				if !strings.Contains(out, want) {
					t.Errorf("expected output to contain %q, got:\n%s", want, out)
				}
			}
		})
	}

	t.Run("get tasks json and yaml", func(t *testing.T) {
		outJSON, err := runCLI(t, []string{"get", "tasks", "-o", "json"}, nil)
		if err != nil {
			t.Fatalf("get tasks -o json failed: %v", err)
		}
		var page api.TaskListPageResponse
		if err := json.Unmarshal([]byte(outJSON), &page); err != nil {
			t.Fatalf("invalid json: %v\n%s", err, outJSON)
		}
		if len(page.Items) != 1 || page.Items[0].DisplayKey != "NOA-42" || page.HasMore {
			t.Fatalf("unexpected tasks json: %+v", page)
		}

		outYAML, err := runCLI(t, []string{"get", "tasks", "-o", "yaml"}, nil)
		if err != nil {
			t.Fatalf("get tasks -o yaml failed: %v", err)
		}
		var yamlPage struct {
			Items   []map[string]any `yaml:"items"`
			HasMore bool             `yaml:"hasMore"`
		}
		if err := yaml.Unmarshal([]byte(outYAML), &yamlPage); err != nil {
			t.Fatalf("invalid yaml: %v\n%s", err, outYAML)
		}
		if len(yamlPage.Items) != 1 || yamlPage.Items[0]["displayKey"] != "NOA-42" || yamlPage.HasMore {
			t.Fatalf("unexpected tasks yaml: %+v", yamlPage)
		}
	})

	t.Run("get tasks filters", func(t *testing.T) {
		_, err := runCLI(t, []string{
			"get", "tasks",
			"-p", "noa",
			"--jql", "priority = High",
			"--category", "active",
			"--ready",
			"--cycle", "Sprint 12",
			"-q", "Ticket",
		}, nil)
		if err != nil {
			t.Fatalf("get tasks with filters failed: %v", err)
		}
		q := m.lastListQuery
		for _, want := range []string{"projectKey=NOA", "category=Active", "readyOnly=true", "cycleId=" + testCycleID, "q=Ticket", "jql="} {
			if !strings.Contains(q, want) {
				t.Errorf("expected query %q to contain %q", q, want)
			}
		}
	})
}

func writeFakeEditor(t *testing.T, scriptBody string) string {
	t.Helper()
	p := filepath.Join(t.TempDir(), "fake-editor.sh")
	content := "#!/bin/sh\n" + scriptBody + "\n"
	if err := os.WriteFile(p, []byte(content), 0o755); err != nil {
		t.Fatalf("write fake editor: %v", err)
	}
	return p
}

var draftPathRe = regexp.MustCompile(`(/[^\s）)]+\.md)`)

func TestEdit_DiffPatch_NoChange_AndDraftPreservation(t *testing.T) {
	t.Run("only changed fields patched", func(t *testing.T) {
		m := newMockContractServer(t)
		setupTestEnv(t, m.server.URL)

		editor := writeFakeEditor(t, `sed -i 's/title: Implement Ticket 04/title: Updated Title/' "$1"`)
		t.Setenv("VISUAL", "")
		t.Setenv("EDITOR", editor)

		var hookCalled bool
		cli.SetWriteHook(func(profile, resource string) {
			if resource == "tasks" {
				hookCalled = true
			}
		})
		t.Cleanup(func() { cli.SetWriteHook(nil) })

		out, err := runCLI(t, []string{"edit", "NOA-42"}, nil)
		if err != nil {
			t.Fatalf("edit failed: %v", err)
		}
		if !strings.Contains(out, "Updated NOA-42") {
			t.Fatalf("unexpected output: %s", out)
		}
		if !hookCalled {
			t.Fatal("expected WriteHook to be called")
		}
		if len(m.patchCalls) != 1 {
			t.Fatalf("expected 1 PATCH call, got %d", len(m.patchCalls))
		}
		if len(m.patchCalls[0]) != 1 || m.patchCalls[0]["title"] != "Updated Title" {
			t.Fatalf("expected minimal diff patch with only title, got %+v", m.patchCalls[0])
		}
	})

	t.Run("no changes sends zero patch requests", func(t *testing.T) {
		m := newMockContractServer(t)
		setupTestEnv(t, m.server.URL)

		editor := writeFakeEditor(t, `true`)
		t.Setenv("VISUAL", "")
		t.Setenv("EDITOR", editor)

		out, err := runCLI(t, []string{"edit", "NOA-42"}, nil)
		if err != nil {
			t.Fatalf("edit failed: %v", err)
		}
		if !strings.Contains(out, "No changes") {
			t.Fatalf("expected No changes message, got: %s", out)
		}
		if len(m.patchCalls) != 0 {
			t.Fatalf("expected 0 PATCH calls, got %d", len(m.patchCalls))
		}
	})

	t.Run("invalid YAML preserves draft", func(t *testing.T) {
		m := newMockContractServer(t)
		setupTestEnv(t, m.server.URL)

		editor := writeFakeEditor(t, `printf '%s\n' '---' 'title: [broken' '---' > "$1"`)
		t.Setenv("VISUAL", "")
		t.Setenv("EDITOR", editor)

		_, err := runCLI(t, []string{"edit", "NOA-42"}, nil)
		if err == nil {
			t.Fatal("expected error for invalid YAML, got nil")
		}
		match := draftPathRe.FindString(err.Error())
		if match == "" {
			t.Fatalf("expected draft path in error message, got: %s", err.Error())
		}
		t.Cleanup(func() { _ = os.Remove(match) })
		if _, statErr := os.Stat(match); statErr != nil {
			t.Fatalf("expected draft file %s to be preserved: %v", match, statErr)
		}
		if len(m.patchCalls) != 0 {
			t.Fatalf("expected 0 PATCH calls on YAML error, got %d", len(m.patchCalls))
		}
	})

	t.Run("server 400 preserves draft and supports --draft resume", func(t *testing.T) {
		m := newMockContractServer(t)
		m.failPatch400 = true
		setupTestEnv(t, m.server.URL)

		editor := writeFakeEditor(t, `sed -i 's/title: Implement Ticket 04/title: Server Rejected/' "$1"`)
		t.Setenv("VISUAL", "")
		t.Setenv("EDITOR", editor)

		_, err := runCLI(t, []string{"edit", "NOA-42"}, nil)
		if err == nil {
			t.Fatal("expected error on server 400, got nil")
		}
		draftPath := draftPathRe.FindString(err.Error())
		if draftPath == "" {
			t.Fatalf("expected draft path in error message, got: %s", err.Error())
		}
		t.Cleanup(func() { _ = os.Remove(draftPath) })

		// Now server accepts the edit; resume from preserved draft with no-op editor.
		m.mu.Lock()
		m.failPatch400 = false
		m.patchCalls = nil
		m.mu.Unlock()
		noopEditor := writeFakeEditor(t, `true`)
		t.Setenv("EDITOR", noopEditor)

		out, err := runCLI(t, []string{"edit", "NOA-42", "--draft", draftPath}, nil)
		if err != nil {
			t.Fatalf("edit --draft failed: %v", err)
		}
		if !strings.Contains(out, "Updated NOA-42") {
			t.Fatalf("unexpected output: %s", out)
		}
		if len(m.patchCalls) != 1 || m.patchCalls[0]["title"] != "Server Rejected" {
			t.Fatalf("expected resumed PATCH with title=Server Rejected, got %+v", m.patchCalls)
		}
	})
}

func TestEditInteractive_FuzzyPicker(t *testing.T) {
	m := newMockContractServer(t)
	setupTestEnv(t, m.server.URL)

	// Select field "prio" (fuzzy matches priority), then "urg" (fuzzy matches Urgent).
	input := strings.NewReader("prio\nurg\n")
	out, err := runCLI(t, []string{"edit", "NOA-42", "-i"}, input)
	if err != nil {
		t.Fatalf("edit -i failed: %v\noutput:\n%s", err, out)
	}
	if len(m.patchCalls) != 1 || m.patchCalls[0]["priority"] != "Urgent" {
		t.Fatalf("expected interactive PATCH priority=Urgent, got %+v", m.patchCalls)
	}
}

func TestEditInteractive_CancelVsClear(t *testing.T) {
	t.Run("assignee cancel does not clear", func(t *testing.T) {
		m := newMockContractServer(t)
		setupTestEnv(t, m.server.URL)

		// Choose field "assignee", then empty line to cancel.
		out, err := runCLI(t, []string{"edit", "NOA-42", "-i"}, strings.NewReader("assignee\n\n"))
		if err != nil {
			t.Fatalf("edit -i failed: %v\noutput:\n%s", err, out)
		}
		if len(m.patchCalls) != 0 {
			t.Fatalf("expected 0 PATCH calls when cancelling assignee picker, got %+v", m.patchCalls)
		}
	})

	t.Run("assignee explicit none clears", func(t *testing.T) {
		m := newMockContractServer(t)
		setupTestEnv(t, m.server.URL)

		// Choose field "assignee", then option 1 "(unassign / none)".
		out, err := runCLI(t, []string{"edit", "NOA-42", "-i"}, strings.NewReader("assignee\n1\n"))
		if err != nil {
			t.Fatalf("edit -i failed: %v\noutput:\n%s", err, out)
		}
		if len(m.patchCalls) != 1 || m.patchCalls[0]["clearAssignee"] != true {
			t.Fatalf("expected PATCH with clearAssignee=true, got %+v", m.patchCalls)
		}
	})

	t.Run("cycle cancel does not remove from cycle", func(t *testing.T) {
		m := newMockContractServer(t)
		setupTestEnv(t, m.server.URL)

		// Choose field "cycle", then empty line to cancel.
		out, err := runCLI(t, []string{"edit", "NOA-42", "-i"}, strings.NewReader("cycle\n\n"))
		if err != nil {
			t.Fatalf("edit -i failed: %v\noutput:\n%s", err, out)
		}
		if len(m.cycleRemoves) != 0 {
			t.Fatalf("expected 0 cycle removals when cancelling cycle picker, got %v", m.cycleRemoves)
		}
	})

	t.Run("cycle explicit clear removes from cycle", func(t *testing.T) {
		m := newMockContractServer(t)
		setupTestEnv(t, m.server.URL)

		// Choose field "cycle", then option 1 "(clear cycle)".
		out, err := runCLI(t, []string{"edit", "NOA-42", "-i"}, strings.NewReader("cycle\n1\n"))
		if err != nil {
			t.Fatalf("edit -i failed: %v\noutput:\n%s", err, out)
		}
		if len(m.cycleRemoves) != 1 || !strings.Contains(m.cycleRemoves[0], testCycleID) {
			t.Fatalf("expected RemoveTaskFromCycle for Sprint 12, got %v", m.cycleRemoves)
		}
	})
}

func TestCreate_InvalidStateReturnsError(t *testing.T) {
	m := newMockContractServer(t)
	setupTestEnv(t, m.server.URL)

	_, err := runCLI(t, []string{"create", "Bad State Task", "--state", "not-a-category"}, nil)
	if err == nil {
		t.Fatal("expected error for invalid --state, got nil")
	}
	if m.lastCreateBody != nil {
		t.Fatalf("expected no create POST request on invalid --state, got %+v", m.lastCreateBody)
	}
}

func TestShortVerbsAndPatch(t *testing.T) {
	m := newMockContractServer(t)
	setupTestEnv(t, m.server.URL)

	t.Run("create", func(t *testing.T) {
		m.linkCalls = nil
		out, err := runCLI(t, []string{"create", "New Task", "-p", "noa", "--priority", "high", "--assignee", "@bob", "--parent", "NOA-1", "--blocks", "NOA-10", "--blocked-by", "NOA-11"}, nil)
		if err != nil {
			t.Fatalf("create failed: %v", err)
		}
		if !strings.Contains(out, "Created NOA-42") {
			t.Fatalf("unexpected create output: %s", out)
		}
		if m.lastCreateBody["title"] != "New Task" || m.lastCreateBody["projectKey"] != "NOA" || m.lastCreateBody["priority"] != "High" || m.lastCreateBody["assigneePrincipalId"] != testBobID || m.lastCreateBody["parentTaskId"] != testTaskID {
			t.Fatalf("unexpected create body: %+v", m.lastCreateBody)
		}
		if len(m.linkCalls) != 2 {
			t.Fatalf("expected 2 link calls from create flags, got %d: %+v", len(m.linkCalls), m.linkCalls)
		}
		if m.linkCalls[0]["linkTypeKey"] != "blocks" || m.linkCalls[0]["targetIdOrKey"] != "NOA-10" {
			t.Fatalf("unexpected first link call: %+v", m.linkCalls[0])
		}
		if m.linkCalls[1]["linkTypeKey"] != "blocked_by" || m.linkCalls[1]["targetIdOrKey"] != "NOA-11" {
			t.Fatalf("unexpected second link call: %+v", m.linkCalls[1])
		}
	})

	t.Run("mv by state name", func(t *testing.T) {
		m.patchCalls = nil
		out, err := runCLI(t, []string{"mv", "NOA-42", "In Progress"}, nil)
		if err != nil {
			t.Fatalf("mv failed: %v", err)
		}
		if !strings.Contains(out, "In Progress") {
			t.Fatalf("unexpected mv output: %s", out)
		}
		if len(m.patchCalls) != 1 || m.patchCalls[0]["stateId"] != testStateProgID {
			t.Fatalf("unexpected mv patch: %+v", m.patchCalls)
		}
	})

	t.Run("assign and clear", func(t *testing.T) {
		m.patchCalls = nil
		if _, err := runCLI(t, []string{"assign", "NOA-42", "@bob"}, nil); err != nil {
			t.Fatalf("assign @bob failed: %v", err)
		}
		if m.patchCalls[0]["assigneePrincipalId"] != testBobID {
			t.Fatalf("unexpected assign patch: %+v", m.patchCalls[0])
		}
		if _, err := runCLI(t, []string{"assign", "NOA-42", "none"}, nil); err != nil {
			t.Fatalf("assign none failed: %v", err)
		}
		if m.patchCalls[1]["clearAssignee"] != true {
			t.Fatalf("expected clearAssignee=true, got %+v", m.patchCalls[1])
		}
	})

	t.Run("comment arg and stdin", func(t *testing.T) {
		if _, err := runCLI(t, []string{"comment", "NOA-42", "Hello from arg"}, nil); err != nil {
			t.Fatalf("comment arg failed: %v", err)
		}
		if m.lastCommentBody["contentMd"] != "Hello from arg" {
			t.Fatalf("unexpected comment body: %+v", m.lastCommentBody)
		}
		if _, err := runCLI(t, []string{"comment", "NOA-42"}, strings.NewReader("Hello from stdin\n")); err != nil {
			t.Fatalf("comment stdin failed: %v", err)
		}
		if m.lastCommentBody["contentMd"] != "Hello from stdin" {
			t.Fatalf("unexpected stdin comment body: %+v", m.lastCommentBody)
		}
	})

	t.Run("patch key=value including cycle", func(t *testing.T) {
		m.patchCalls = nil
		m.cycleAdds = nil
		m.cycleRemoves = nil
		out, err := runCLI(t, []string{"patch", "NOA-42", "title=Patched Title", "priority=Urgent", "assignee=@bob", "cycle=Sprint 13"}, nil)
		if err != nil {
			t.Fatalf("patch failed: %v", err)
		}
		if !strings.Contains(out, "Patched NOA-42") {
			t.Fatalf("unexpected patch output: %s", out)
		}
		if len(m.patchCalls) != 1 {
			t.Fatalf("expected 1 patch call, got %d", len(m.patchCalls))
		}
		p := m.patchCalls[0]
		if p["title"] != "Patched Title" || p["priority"] != "Urgent" || p["assigneePrincipalId"] != testBobID {
			t.Fatalf("unexpected patch body: %+v", p)
		}
		if len(m.cycleAdds) != 1 || !strings.Contains(m.cycleAdds[0], testCycle2ID) {
			t.Fatalf("expected cycle add for Sprint 13, got %v", m.cycleAdds)
		}
		if len(m.cycleRemoves) != 1 || !strings.Contains(m.cycleRemoves[0], testCycleID) {
			t.Fatalf("expected cycle remove for Sprint 12, got %v", m.cycleRemoves)
		}
	})

	t.Run("patch --from-file", func(t *testing.T) {
		m.patchCalls = nil
		doc := taskdoc.Document{
			Key:      "NOA-42",
			Title:    "From File Title",
			State:    "Todo",
			Category: "Open",
			Priority: "Medium",
			Assignee: "alice",
			Cycle:    "Sprint 12",
			Parent:   "NOA-1",
			Body:     "Initial body",
		}
		raw, err := taskdoc.Render(doc)
		if err != nil {
			t.Fatalf("render doc: %v", err)
		}
		fp := filepath.Join(t.TempDir(), "task.md")
		if err := os.WriteFile(fp, raw, 0o600); err != nil {
			t.Fatalf("write file: %v", err)
		}

		if _, err := runCLI(t, []string{"patch", "NOA-42", "--from-file", fp}, nil); err != nil {
			t.Fatalf("patch --from-file failed: %v", err)
		}
		if len(m.patchCalls) != 1 || len(m.patchCalls[0]) != 1 || m.patchCalls[0]["title"] != "From File Title" {
			t.Fatalf("expected minimal diff PATCH from file, got %+v", m.patchCalls)
		}
	})
}

func TestHelpLocalization_EnAndZhCN(t *testing.T) {
	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_LANG", "zh-CN")
	outZh, err := runCLI(t, []string{"--help"}, nil)
	if err != nil {
		t.Fatalf("zh-CN --help failed: %v", err)
	}
	for _, want := range []string{"用法:", "可用命令:", "查看任务依赖 DAG（星图 Constellation）", "检查 CLI 与服务端的版本及能力兼容矩阵"} {
		if !strings.Contains(outZh, want) {
			t.Errorf("expected zh-CN help to contain %q, got:\n%s", want, outZh)
		}
	}

	t.Setenv("ATLAS_LANG", "en")
	outEn, err := runCLI(t, []string{"--help"}, nil)
	if err != nil {
		t.Fatalf("en --help failed: %v", err)
	}
	for _, want := range []string{"Usage:", "Available Commands:", "Inspect the task dependency DAG", "Check CLI and server version/capability compatibility matrix"} {
		if !strings.Contains(outEn, want) {
			t.Errorf("expected en help to contain %q, got:\n%s", want, outEn)
		}
	}
}
