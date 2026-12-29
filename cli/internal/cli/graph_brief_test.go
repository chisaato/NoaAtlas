package cli_test

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"reflect"
	"strings"
	"testing"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli"
)

func makeGraphUUID(n int) openapi_types.UUID {
	id := uuid.MustParse("01900000-0000-7000-8000-000000000000")
	id[15] = byte(n)
	return openapi_types.UUID(id)
}

func makeGraphNode(num int, key, title string, cat api.StateCategory, ready bool, unresolved int32, parent *openapi_types.UUID) api.StarMapNodeResponse {
	stateName := "Todo"
	if cat == api.Active {
		stateName = "In Progress"
	} else if cat == api.Closed {
		stateName = "Done"
	}
	sk := key
	return api.StarMapNodeResponse{
		Id:                     makeGraphUUID(num),
		Number:                 int64(num),
		DisplayKey:             key,
		ShortKey:               &sk,
		Title:                  title,
		StateName:              stateName,
		StateCategory:          cat,
		Priority:               api.TaskPriorityHigh,
		IsReady:                ready,
		UnresolvedBlockerCount: unresolved,
		ParentTaskId:           parent,
	}
}

func makeGraphEdge(srcNum, dstNum int, kind string) api.StarMapEdgeResponse {
	return api.StarMapEdgeResponse{
		Source: makeGraphUUID(srcNum),
		Target: makeGraphUUID(dstNum),
		Kind:   kind,
	}
}

func TestAnalyzeStarMapBrief_DiamondDAGWavesCriticalPathAndBottlenecks(t *testing.T) {
	// 构造多分支汇合 DAG：
	//   A (Ready) -> B -> D -> F
	//   A (Ready) -> C -> D
	//   E (Ready) -> C
	//   G (Closed) -> A  (已关闭，不应阻塞 A)
	// 期望：
	//   Wave 0: A, E
	//   Wave 1: B, C
	//   Wave 2: D
	//   Wave 3: F
	//   Critical Path (4 nodes): A -> B -> D -> F (或 A -> C -> D -> F，字典序 B < C 故稳定为 A -> B -> D -> F)
	//   Bottlenecks Top: A (direct 2, transitive 4: B, C, D, F), E (direct 1, transitive 3: C, D, F), B/C (direct 1, transitive 2: D, F), D (direct 1, transitive 1: F)
	graph := &api.StarMapConstellationResponse{
		Nodes: []api.StarMapNodeResponse{
			makeGraphNode(1, "NOA-1", "Auth Foundation", api.Active, true, 0, nil),
			makeGraphNode(2, "NOA-2", "Token Service", api.Open, false, 1, nil),
			makeGraphNode(3, "NOA-3", "Session Store", api.Open, false, 2, nil),
			makeGraphNode(4, "NOA-4", "Gateway Integration", api.Open, false, 2, nil),
			makeGraphNode(5, "NOA-5", "Redis Cluster", api.Open, true, 0, nil),
			makeGraphNode(6, "NOA-6", "E2E Rollout", api.Open, false, 1, nil),
			makeGraphNode(7, "NOA-7", "Legacy Spec", api.Closed, false, 0, nil),
		},
		Edges: []api.StarMapEdgeResponse{
			makeGraphEdge(1, 2, "Blocks"),
			makeGraphEdge(1, 3, "Blocks"),
			makeGraphEdge(5, 3, "Blocks"),
			makeGraphEdge(2, 4, "Blocks"),
			makeGraphEdge(3, 4, "Blocks"),
			makeGraphEdge(4, 6, "Blocks"),
			makeGraphEdge(7, 1, "Blocks"),
		},
	}

	report := cli.AnalyzeStarMapBrief(graph, 5)
	if report.HasCycle {
		t.Fatalf("expected acyclic graph, got cycle nodes: %v", report.CycleNodes)
	}
	if report.OpenNodes != 6 || report.ReadyNodes != 2 || report.BlockedNodes != 4 || report.ClosedNodes != 1 {
		t.Fatalf("unexpected counts: %+v", report)
	}

	if len(report.Waves) != 4 {
		t.Fatalf("expected 4 waves, got %d: %+v", len(report.Waves), report.Waves)
	}
	waveKeys := func(idx int) []string {
		var out []string
		for _, n := range report.Waves[idx].Nodes {
			out = append(out, n.Node.DisplayKey)
		}
		return out
	}
	if !reflect.DeepEqual(waveKeys(0), []string{"NOA-1", "NOA-5"}) {
		t.Errorf("wave 0 mismatch: %v", waveKeys(0))
	}
	if !reflect.DeepEqual(waveKeys(1), []string{"NOA-2", "NOA-3"}) {
		t.Errorf("wave 1 mismatch: %v", waveKeys(1))
	}
	if !reflect.DeepEqual(waveKeys(2), []string{"NOA-4"}) {
		t.Errorf("wave 2 mismatch: %v", waveKeys(2))
	}
	if !reflect.DeepEqual(waveKeys(3), []string{"NOA-6"}) {
		t.Errorf("wave 3 mismatch: %v", waveKeys(3))
	}

	var cpKeys []string
	for _, n := range report.CriticalPath {
		cpKeys = append(cpKeys, n.DisplayKey)
	}
	wantCP := []string{"NOA-1", "NOA-2", "NOA-4", "NOA-6"}
	if !reflect.DeepEqual(cpKeys, wantCP) {
		t.Errorf("critical path mismatch: got %v, want %v", cpKeys, wantCP)
	}

	if len(report.Bottlenecks) != 5 {
		t.Fatalf("expected 5 bottlenecks, got %d", len(report.Bottlenecks))
	}
	top := report.Bottlenecks[0]
	if top.Node.DisplayKey != "NOA-1" || top.DirectUnlocks != 2 || top.TransitiveUnlocks != 4 || !top.Node.IsReady {
		t.Errorf("unexpected top bottleneck: %+v", top)
	}
	second := report.Bottlenecks[1]
	if second.Node.DisplayKey != "NOA-5" || second.DirectUnlocks != 1 || second.TransitiveUnlocks != 3 {
		t.Errorf("unexpected second bottleneck: %+v", second)
	}
}

func TestAnalyzeStarMapBrief_CycleDegradesSafely(t *testing.T) {
	graph := &api.StarMapConstellationResponse{
		Nodes: []api.StarMapNodeResponse{
			makeGraphNode(1, "NOA-1", "Ready Leaf", api.Open, true, 0, nil),
			makeGraphNode(2, "NOA-2", "Cycle A", api.Open, false, 1, nil),
			makeGraphNode(3, "NOA-3", "Cycle B", api.Open, false, 1, nil),
		},
		Edges: []api.StarMapEdgeResponse{
			makeGraphEdge(2, 3, "Blocks"),
			makeGraphEdge(3, 2, "Blocks"),
		},
	}

	report := cli.AnalyzeStarMapBrief(graph, 5)
	if !report.HasCycle {
		t.Fatalf("expected HasCycle=true")
	}
	if !reflect.DeepEqual(report.CycleNodes, []string{"NOA-2", "NOA-3"}) {
		t.Fatalf("unexpected cycle nodes: %v", report.CycleNodes)
	}
	if len(report.Waves) != 1 || len(report.Waves[0].Nodes) != 1 || report.Waves[0].Nodes[0].Node.DisplayKey != "NOA-1" {
		t.Fatalf("expected Wave 0 to still contain NOA-1, got %+v", report.Waves)
	}
}

func TestAnalyzeGraphWhy_RootBlockersAndShortestChain(t *testing.T) {
	// NOA-1 -> NOA-2 -> NOA-4
	// NOA-1 -> NOA-4 (直连短链，从 NOA-1 到 NOA-4 最短应为 NOA-1 -> NOA-4)
	// NOA-3 -> NOA-2 -> NOA-4 (另一根因 NOA-3，链为 NOA-3 -> NOA-2 -> NOA-4)
	graph := &api.StarMapConstellationResponse{
		Nodes: []api.StarMapNodeResponse{
			makeGraphNode(1, "NOA-1", "Root One", api.Active, true, 0, nil),
			makeGraphNode(2, "NOA-2", "Middle Step", api.Open, false, 2, nil),
			makeGraphNode(3, "NOA-3", "Root Two", api.Open, true, 0, nil),
			makeGraphNode(4, "NOA-4", "Blocked Target", api.Open, false, 2, nil),
		},
		Edges: []api.StarMapEdgeResponse{
			makeGraphEdge(1, 2, "Blocks"),
			makeGraphEdge(1, 4, "Blocks"),
			makeGraphEdge(3, 2, "Blocks"),
			makeGraphEdge(2, 4, "Blocks"),
		},
	}

	why, err := cli.AnalyzeGraphWhy(graph, "noa-4")
	if err != nil {
		t.Fatalf("AnalyzeGraphWhy failed: %v", err)
	}
	if len(why.RootBlockers) != 2 {
		t.Fatalf("expected 2 root blockers, got %+v", why.RootBlockers)
	}
	if why.RootBlockers[0].Node.DisplayKey != "NOA-1" || !reflect.DeepEqual(why.RootBlockers[0].ShortestChain, []string{"NOA-1", "NOA-4"}) {
		t.Errorf("unexpected first root blocker: %+v", why.RootBlockers[0])
	}
	if why.RootBlockers[1].Node.DisplayKey != "NOA-3" || !reflect.DeepEqual(why.RootBlockers[1].ShortestChain, []string{"NOA-3", "NOA-2", "NOA-4"}) {
		t.Errorf("unexpected second root blocker: %+v", why.RootBlockers[1])
	}
}

func TestAnalyzeGraphBlast_DownstreamAndAffectedParents(t *testing.T) {
	parentEpicID := makeGraphUUID(10)
	graph := &api.StarMapConstellationResponse{
		Nodes: []api.StarMapNodeResponse{
			makeGraphNode(10, "NOA-10", "Auth Epic", api.Active, true, 0, nil),
			makeGraphNode(1, "NOA-1", "Core Schema", api.Active, true, 0, nil),
			makeGraphNode(2, "NOA-2", "API Migration", api.Open, false, 1, &parentEpicID),
			makeGraphNode(3, "NOA-3", "CLI Contract", api.Open, false, 1, &parentEpicID),
			makeGraphNode(4, "NOA-4", "Docs Update", api.Open, true, 0, nil),
			makeGraphNode(5, "NOA-5", "Already Shipped", api.Closed, false, 0, &parentEpicID),
		},
		Edges: []api.StarMapEdgeResponse{
			makeGraphEdge(1, 2, "Blocks"),
			makeGraphEdge(2, 3, "Blocks"),
			makeGraphEdge(1, 4, "Directed"),
			makeGraphEdge(1, 5, "Blocks"),
		},
	}

	blast, err := cli.AnalyzeGraphBlast(graph, "NOA-1")
	if err != nil {
		t.Fatalf("AnalyzeGraphBlast failed: %v", err)
	}
	if len(blast.Impacted) != 3 {
		t.Fatalf("expected 3 open impacted nodes (excluding closed NOA-5), got %+v", blast.Impacted)
	}
	if blast.Impacted[0].Node.DisplayKey != "NOA-2" || blast.Impacted[0].Depth != 1 || blast.Impacted[0].ViaKind != "Blocks" {
		t.Errorf("unexpected first impacted item: %+v", blast.Impacted[0])
	}
	if blast.Impacted[1].Node.DisplayKey != "NOA-4" || blast.Impacted[1].Depth != 1 || blast.Impacted[1].ViaKind != "Directed" {
		t.Errorf("unexpected second impacted item: %+v", blast.Impacted[1])
	}
	if blast.Impacted[2].Node.DisplayKey != "NOA-3" || blast.Impacted[2].Depth != 2 {
		t.Errorf("unexpected third impacted item: %+v", blast.Impacted[2])
	}
	if len(blast.AffectedParents) != 1 || blast.AffectedParents[0].ParentKey != "NOA-10" || !reflect.DeepEqual(blast.AffectedParents[0].ImpactedKeys, []string{"NOA-2", "NOA-3"}) {
		t.Errorf("unexpected affected parents: %+v", blast.AffectedParents)
	}
}

func TestGraphCmd_BriefWhyBlastAndJsonCompat(t *testing.T) {
	parentID := makeGraphUUID(10)
	payload := api.StarMapConstellationResponse{
		Nodes: []api.StarMapNodeResponse{
			makeGraphNode(10, "NOA-10", "Parent Epic", api.Active, true, 0, nil),
			makeGraphNode(1, "NOA-1", "Root Task", api.Active, true, 0, nil),
			makeGraphNode(2, "NOA-2", "Mid Task", api.Open, false, 1, &parentID),
			makeGraphNode(3, "NOA-3", "Final Task", api.Open, false, 1, &parentID),
		},
		Edges: []api.StarMapEdgeResponse{
			makeGraphEdge(1, 2, "Blocks"),
			makeGraphEdge(2, 3, "Blocks"),
		},
	}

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
				{"id": testProjectID, "name": "NoaAtlas Core", "keyPrefix": "NOA"},
			})
		case "/api/starmap":
			_ = json.NewEncoder(w).Encode(payload)
		default:
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()

	t.Setenv("XDG_CONFIG_HOME", t.TempDir())
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "pat-test")

	// 1. -o brief 输出 Execution Waves / Critical Path / High-Leverage Bottlenecks
	briefOut, _, err := runAtlasCmd(t, "graph", "-p", "NOA", "-o", "brief")
	if err != nil {
		t.Fatalf("graph -o brief failed: %v", err)
	}
	for _, want := range []string{"Execution Waves:", "Wave 0 (Ready now)", "Critical Path (3 nodes):", "NOA-1 -> NOA-2 -> NOA-3", "High-Leverage Bottlenecks", "NOA-1 [READY] unlocks 2 downstream (1 direct)"} {
		if !strings.Contains(briefOut, want) {
			t.Errorf("brief output missing %q:\n%s", want, briefOut)
		}
	}

	// 2. --why 聚焦输出根因叶子与最短链（未指定 -p 时自动以 --why 作为 root）
	whyOut, _, err := runAtlasCmd(t, "graph", "--why", "NOA-3")
	if err != nil {
		t.Fatalf("graph --why failed: %v", err)
	}
	for _, want := range []string{"Why Blocked: NOA-3", "Root Blockers (1):", "NOA-1 [READY]", "chain: NOA-1 -> NOA-2 -> NOA-3"} {
		if !strings.Contains(whyOut, want) {
			t.Errorf("--why output missing %q:\n%s", want, whyOut)
		}
	}

	// 3. --blast 聚焦输出下游波及与受影响父任务
	blastOut, _, err := runAtlasCmd(t, "graph", "--blast", "NOA-1", "-o", "brief")
	if err != nil {
		t.Fatalf("graph --blast failed: %v", err)
	}
	for _, want := range []string{"Blast Radius: NOA-1", "Impacted Downstream Tasks (2):", "NOA-2 (depth 1, via Blocks)", "NOA-3 (depth 2, via Blocks)", "Affected Parent Tasks (1):", "NOA-10"} {
		if !strings.Contains(blastOut, want) {
			t.Errorf("--blast output missing %q:\n%s", want, blastOut)
		}
	}

	// 4. -o json 保持原 StarMapConstellationResponse 结构兼容
	jsonOut, _, err := runAtlasCmd(t, "graph", "--why", "NOA-3", "-o", "json")
	if err != nil {
		t.Fatalf("graph --why -o json failed: %v", err)
	}
	var decoded api.StarMapConstellationResponse
	if err := json.Unmarshal([]byte(jsonOut), &decoded); err != nil {
		t.Fatalf("invalid json output: %v\n%s", err, jsonOut)
	}
	if len(decoded.Nodes) != 4 || len(decoded.Edges) != 2 {
		t.Fatalf("expected original constellation JSON shape, got %d nodes / %d edges", len(decoded.Nodes), len(decoded.Edges))
	}

	// 5. --why 与 --blast 互斥校验
	if _, _, err := runAtlasCmd(t, "graph", "--why", "NOA-3", "--blast", "NOA-1"); err == nil {
		t.Fatalf("expected error when both --why and --blast are provided")
	}
}
