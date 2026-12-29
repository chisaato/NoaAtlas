package cli

import (
	"fmt"
	"sort"
	"strconv"
	"strings"

	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
)

const defaultBottleneckTopN = 5

// GraphNodeRef 描述星图简报中的精简节点引用。
type GraphNodeRef struct {
	ID            openapi_types.UUID
	DisplayKey    string
	Title         string
	StateName     string
	StateCategory api.StateCategory
	Priority      api.TaskPriority
	IsReady       bool
}

// GraphWaveNode 描述执行波次中的单个任务节点。
type GraphWaveNode struct {
	Node      GraphNodeRef
	BlockedBy []string
}

// GraphWave 描述拓扑分层后的单个并行执行波次。
type GraphWave struct {
	Wave  int
	Nodes []GraphWaveNode
}

// GraphBottleneck 描述高杠杆瓶颈节点的解锁能力。
type GraphBottleneck struct {
	Node              GraphNodeRef
	DirectUnlocks     int
	TransitiveUnlocks int
}

// StarMapBriefReport 汇总确定性星图算子的完整分析结果（0 LLM 调用）。
type StarMapBriefReport struct {
	TotalNodes      int
	OpenNodes       int
	ReadyNodes      int
	BlockedNodes    int
	ClosedNodes     int
	EdgeCount       int
	Waves           []GraphWave
	ExternalBlocked []GraphNodeRef
	CycleNodes      []string
	HasCycle        bool
	CriticalPath    []GraphNodeRef
	Bottlenecks     []GraphBottleneck
}

// GraphRootBlocker 描述阻挡目标任务的根因叶子节点及其最短阻塞链。
type GraphRootBlocker struct {
	Node          GraphNodeRef
	ShortestChain []string
}

// GraphWhyReport 汇总 --why <KEY> 定向根因分析结果。
type GraphWhyReport struct {
	Target           GraphNodeRef
	IsClosed         bool
	IsReady          bool
	ExternalBlockers int32
	RootBlockers     []GraphRootBlocker
	AllBlockers      []GraphNodeRef
	HasCycle         bool
}

// GraphBlastItem 描述 --blast <KEY> 波及的单个下游未完成任务。
type GraphBlastItem struct {
	Node        GraphNodeRef
	Depth       int
	ViaKind     string
	ParentKey   string
	ParentTitle string
}

// GraphAffectedParent 描述受下游延期波及的父任务摘要。
type GraphAffectedParent struct {
	ParentKey    string
	ParentTitle  string
	ImpactedKeys []string
}

// GraphBlastReport 汇总 --blast <KEY> 定向影响半径分析结果。
type GraphBlastReport struct {
	Source          GraphNodeRef
	Impacted        []GraphBlastItem
	AffectedParents []GraphAffectedParent
}

type openBlockingGraph struct {
	allByID    map[openapi_types.UUID]api.StarMapNodeResponse
	openByID   map[openapi_types.UUID]api.StarMapNodeResponse
	blocksOut  map[openapi_types.UUID][]openapi_types.UUID
	blocksIn   map[openapi_types.UUID][]openapi_types.UUID
	hasSelfLop bool
}

func toGraphNodeRef(n api.StarMapNodeResponse) GraphNodeRef {
	return GraphNodeRef{
		ID:            n.Id,
		DisplayKey:    n.DisplayKey,
		Title:         n.Title,
		StateName:     n.StateName,
		StateCategory: n.StateCategory,
		Priority:      n.Priority,
		IsReady:       n.IsReady,
	}
}

func buildOpenBlockingGraph(graph *api.StarMapConstellationResponse) openBlockingGraph {
	g := openBlockingGraph{
		allByID:   make(map[openapi_types.UUID]api.StarMapNodeResponse, len(graph.Nodes)),
		openByID:  make(map[openapi_types.UUID]api.StarMapNodeResponse, len(graph.Nodes)),
		blocksOut: make(map[openapi_types.UUID][]openapi_types.UUID),
		blocksIn:  make(map[openapi_types.UUID][]openapi_types.UUID),
	}
	for _, n := range graph.Nodes {
		g.allByID[n.Id] = n
		if n.StateCategory != api.Closed {
			g.openByID[n.Id] = n
		}
	}

	type edgePair struct {
		src openapi_types.UUID
		dst openapi_types.UUID
	}
	seen := make(map[edgePair]struct{})
	for _, e := range graph.Edges {
		if e.Kind != "Blocks" {
			continue
		}
		if _, ok := g.openByID[e.Source]; !ok {
			continue
		}
		if _, ok := g.openByID[e.Target]; !ok {
			continue
		}
		if e.Source == e.Target {
			g.hasSelfLop = true
			continue
		}
		pair := edgePair{src: e.Source, dst: e.Target}
		if _, dup := seen[pair]; dup {
			continue
		}
		seen[pair] = struct{}{}
		g.blocksOut[e.Source] = append(g.blocksOut[e.Source], e.Target)
		g.blocksIn[e.Target] = append(g.blocksIn[e.Target], e.Source)
	}

	sortIDsByKey := func(ids []openapi_types.UUID) {
		sort.Slice(ids, func(i, j int) bool {
			return g.openByID[ids[i]].DisplayKey < g.openByID[ids[j]].DisplayKey
		})
	}
	for id := range g.blocksOut {
		sortIDsByKey(g.blocksOut[id])
	}
	for id := range g.blocksIn {
		sortIDsByKey(g.blocksIn[id])
	}
	return g
}

func hasExternalBlocker(n api.StarMapNodeResponse, inGraphBlockerCount int) bool {
	if int(n.UnresolvedBlockerCount) > inGraphBlockerCount {
		return true
	}
	return inGraphBlockerCount == 0 && !n.IsReady
}

// AnalyzeStarMapBrief 使用确定性 O(V+E) 图算法计算执行波次、关键路径与高杠杆瓶颈。
func AnalyzeStarMapBrief(graph *api.StarMapConstellationResponse, topN int) StarMapBriefReport {
	if topN <= 0 {
		topN = defaultBottleneckTopN
	}
	report := StarMapBriefReport{}
	if graph == nil {
		return report
	}

	bg := buildOpenBlockingGraph(graph)
	report.TotalNodes = len(graph.Nodes)
	report.EdgeCount = len(graph.Edges)
	for _, n := range graph.Nodes {
		if n.StateCategory == api.Closed {
			report.ClosedNodes++
		} else {
			report.OpenNodes++
			if n.IsReady {
				report.ReadyNodes++
			} else {
				report.BlockedNodes++
			}
		}
	}

	computeExecutionWaves(bg, &report)
	report.CriticalPath = computeCriticalPath(bg)
	report.Bottlenecks = computeBottlenecks(bg, topN)
	return report
}

func computeExecutionWaves(bg openBlockingGraph, report *StarMapBriefReport) {
	inDeg := make(map[openapi_types.UUID]int, len(bg.openByID))
	var currentWave []openapi_types.UUID
	var extQueue []openapi_types.UUID

	for id, n := range bg.openByID {
		deg := len(bg.blocksIn[id])
		inDeg[id] = deg
		if deg == 0 {
			if hasExternalBlocker(n, deg) {
				extQueue = append(extQueue, id)
			} else {
				currentWave = append(currentWave, id)
			}
		}
	}

	sortByKey := func(ids []openapi_types.UUID) {
		sort.Slice(ids, func(i, j int) bool {
			return bg.openByID[ids[i]].DisplayKey < bg.openByID[ids[j]].DisplayKey
		})
	}
	sortByKey(currentWave)
	sortByKey(extQueue)

	visited := make(map[openapi_types.UUID]bool, len(bg.openByID))
	extBlockedSet := make(map[openapi_types.UUID]bool)
	for _, id := range extQueue {
		extBlockedSet[id] = true
	}

	waveIdx := 0
	for len(currentWave) > 0 {
		wave := GraphWave{Wave: waveIdx, Nodes: make([]GraphWaveNode, 0, len(currentWave))}
		var nextWave []openapi_types.UUID

		for _, u := range currentWave {
			visited[u] = true
			node := bg.openByID[u]
			var blockers []string
			for _, bID := range bg.blocksIn[u] {
				blockers = append(blockers, bg.openByID[bID].DisplayKey)
			}
			wave.Nodes = append(wave.Nodes, GraphWaveNode{
				Node:      toGraphNodeRef(node),
				BlockedBy: blockers,
			})
		}
		report.Waves = append(report.Waves, wave)

		for _, u := range currentWave {
			for _, v := range bg.blocksOut[u] {
				inDeg[v]--
				if inDeg[v] == 0 {
					if hasExternalBlocker(bg.openByID[v], len(bg.blocksIn[v])) {
						if !extBlockedSet[v] {
							extBlockedSet[v] = true
							extQueue = append(extQueue, v)
						}
					} else {
						nextWave = append(nextWave, v)
					}
				}
			}
		}
		sortByKey(nextWave)
		currentWave = nextWave
		waveIdx++
	}

	// 将仅因图外节点阻塞而无法进入 Wave 的节点与真正环路节点区分开。
	for len(extQueue) > 0 {
		u := extQueue[0]
		extQueue = extQueue[1:]
		if visited[u] {
			continue
		}
		visited[u] = true
		report.ExternalBlocked = append(report.ExternalBlocked, toGraphNodeRef(bg.openByID[u]))
		for _, v := range bg.blocksOut[u] {
			inDeg[v]--
			if inDeg[v] == 0 && !visited[v] && !extBlockedSet[v] {
				extBlockedSet[v] = true
				extQueue = append(extQueue, v)
			}
		}
	}
	sort.Slice(report.ExternalBlocked, func(i, j int) bool {
		return report.ExternalBlocked[i].DisplayKey < report.ExternalBlocked[j].DisplayKey
	})

	for id, n := range bg.openByID {
		if !visited[id] {
			report.CycleNodes = append(report.CycleNodes, n.DisplayKey)
		}
	}
	sort.Strings(report.CycleNodes)
	if len(report.CycleNodes) > 0 || bg.hasSelfLop {
		report.HasCycle = true
	}
}

func computeCriticalPath(bg openBlockingGraph) []GraphNodeRef {
	inDeg := make(map[openapi_types.UUID]int, len(bg.openByID))
	var queue []openapi_types.UUID
	for id := range bg.openByID {
		inDeg[id] = len(bg.blocksIn[id])
		if inDeg[id] == 0 {
			queue = append(queue, id)
		}
	}
	sort.Slice(queue, func(i, j int) bool {
		return bg.openByID[queue[i]].DisplayKey < bg.openByID[queue[j]].DisplayKey
	})

	topo := make([]openapi_types.UUID, 0, len(bg.openByID))
	for len(queue) > 0 {
		u := queue[0]
		queue = queue[1:]
		topo = append(topo, u)
		for _, v := range bg.blocksOut[u] {
			inDeg[v]--
			if inDeg[v] == 0 {
				queue = append(queue, v)
			}
		}
		sort.Slice(queue, func(i, j int) bool {
			return bg.openByID[queue[i]].DisplayKey < bg.openByID[queue[j]].DisplayKey
		})
	}

	if len(topo) == 0 {
		return nil
	}

	dp := make(map[openapi_types.UUID]int, len(topo))
	prev := make(map[openapi_types.UUID]openapi_types.UUID, len(topo))
	hasPrev := make(map[openapi_types.UUID]bool, len(topo))
	for _, u := range topo {
		dp[u] = 1
	}

	for _, u := range topo {
		for _, v := range bg.blocksOut[u] {
			if _, ok := dp[v]; !ok {
				continue
			}
			cand := dp[u] + 1
			if cand > dp[v] || (cand == dp[v] && (!hasPrev[v] || bg.openByID[u].DisplayKey < bg.openByID[prev[v]].DisplayKey)) {
				dp[v] = cand
				prev[v] = u
				hasPrev[v] = true
			}
		}
	}

	var bestEnd openapi_types.UUID
	bestLen := 0
	for _, u := range topo {
		l := dp[u]
		if l > bestLen || (l == bestLen && bestLen > 0 && bg.openByID[u].DisplayKey < bg.openByID[bestEnd].DisplayKey) {
			bestLen = l
			bestEnd = u
		}
	}
	if bestLen < 2 {
		return nil
	}

	pathIDs := make([]openapi_types.UUID, 0, bestLen)
	curr := bestEnd
	for {
		pathIDs = append(pathIDs, curr)
		if !hasPrev[curr] {
			break
		}
		curr = prev[curr]
	}
	for i, j := 0, len(pathIDs)-1; i < j; i, j = i+1, j-1 {
		pathIDs[i], pathIDs[j] = pathIDs[j], pathIDs[i]
	}

	path := make([]GraphNodeRef, 0, len(pathIDs))
	for _, id := range pathIDs {
		path = append(path, toGraphNodeRef(bg.openByID[id]))
	}
	return path
}

func computeBottlenecks(bg openBlockingGraph, topN int) []GraphBottleneck {
	var bottlenecks []GraphBottleneck
	for id, n := range bg.openByID {
		direct := len(bg.blocksOut[id])
		if direct == 0 {
			continue
		}
		visited := make(map[openapi_types.UUID]bool)
		queue := append([]openapi_types.UUID(nil), bg.blocksOut[id]...)
		for _, next := range queue {
			visited[next] = true
		}
		for len(queue) > 0 {
			u := queue[0]
			queue = queue[1:]
			for _, v := range bg.blocksOut[u] {
				if v == id || visited[v] {
					continue
				}
				visited[v] = true
				queue = append(queue, v)
			}
		}
		bottlenecks = append(bottlenecks, GraphBottleneck{
			Node:              toGraphNodeRef(n),
			DirectUnlocks:     direct,
			TransitiveUnlocks: len(visited),
		})
	}

	sort.Slice(bottlenecks, func(i, j int) bool {
		if bottlenecks[i].TransitiveUnlocks != bottlenecks[j].TransitiveUnlocks {
			return bottlenecks[i].TransitiveUnlocks > bottlenecks[j].TransitiveUnlocks
		}
		if bottlenecks[i].DirectUnlocks != bottlenecks[j].DirectUnlocks {
			return bottlenecks[i].DirectUnlocks > bottlenecks[j].DirectUnlocks
		}
		if bottlenecks[i].Node.IsReady != bottlenecks[j].Node.IsReady {
			return bottlenecks[i].Node.IsReady
		}
		return bottlenecks[i].Node.DisplayKey < bottlenecks[j].Node.DisplayKey
	})

	if len(bottlenecks) > topN {
		bottlenecks = bottlenecks[:topN]
	}
	return bottlenecks
}

func findGraphNodeByKey(graph *api.StarMapConstellationResponse, rawKey string) (api.StarMapNodeResponse, bool) {
	needle := strings.TrimSpace(rawKey)
	if graph == nil || needle == "" {
		return api.StarMapNodeResponse{}, false
	}
	numNeedle := strings.TrimPrefix(needle, "#")
	parsedNum, hasNum := strconv.ParseInt(numNeedle, 10, 64)

	for _, n := range graph.Nodes {
		if strings.EqualFold(n.DisplayKey, needle) {
			return n, true
		}
		if n.ShortKey != nil && strings.EqualFold(*n.ShortKey, needle) {
			return n, true
		}
		if strings.EqualFold(n.Id.String(), needle) {
			return n, true
		}
		if hasNum == nil && parsedNum > 0 && n.Number == parsedNum {
			return n, true
		}
	}
	return api.StarMapNodeResponse{}, false
}

// AnalyzeGraphWhy 沿 Blocks 边反向 BFS，定位阻挡目标任务的全部未完成根因叶子及最短阻塞链。
func AnalyzeGraphWhy(graph *api.StarMapConstellationResponse, targetKey string) (GraphWhyReport, error) {
	target, ok := findGraphNodeByKey(graph, targetKey)
	if !ok {
		return GraphWhyReport{}, fmt.Errorf("在当前星图中未找到任务 %q（可尝试调整 --project/--cycle/--root 或 --max-nodes）", targetKey)
	}

	bg := buildOpenBlockingGraph(graph)
	report := GraphWhyReport{
		Target:           toGraphNodeRef(target),
		IsClosed:         target.StateCategory == api.Closed,
		IsReady:          target.IsReady,
		ExternalBlockers: target.UnresolvedBlockerCount,
	}
	if report.IsClosed {
		return report, nil
	}

	// 反向 BFS：记录到 target 的最短跳数及下一跳，用于还原最短阻塞链。
	visited := map[openapi_types.UUID]bool{target.Id: true}
	nextHop := make(map[openapi_types.UUID]openapi_types.UUID)
	queue := []openapi_types.UUID{target.Id}

	for len(queue) > 0 {
		curr := queue[0]
		queue = queue[1:]
		for _, prevID := range bg.blocksIn[curr] {
			if visited[prevID] {
				continue
			}
			visited[prevID] = true
			nextHop[prevID] = curr
			queue = append(queue, prevID)
		}
	}

	for id := range visited {
		if id == target.Id {
			continue
		}
		node := bg.openByID[id]
		report.AllBlockers = append(report.AllBlockers, toGraphNodeRef(node))
		if len(bg.blocksIn[id]) == 0 {
			chain := []string{node.DisplayKey}
			curr := id
			guard := 0
			for curr != target.Id && guard <= len(bg.openByID) {
				next, exists := nextHop[curr]
				if !exists {
					break
				}
				chain = append(chain, bg.openByID[next].DisplayKey)
				curr = next
				guard++
			}
			report.RootBlockers = append(report.RootBlockers, GraphRootBlocker{
				Node:          toGraphNodeRef(node),
				ShortestChain: chain,
			})
		}
	}

	sort.Slice(report.AllBlockers, func(i, j int) bool {
		return report.AllBlockers[i].DisplayKey < report.AllBlockers[j].DisplayKey
	})
	sort.Slice(report.RootBlockers, func(i, j int) bool {
		if report.RootBlockers[i].Node.IsReady != report.RootBlockers[j].Node.IsReady {
			return report.RootBlockers[i].Node.IsReady
		}
		if len(report.RootBlockers[i].ShortestChain) != len(report.RootBlockers[j].ShortestChain) {
			return len(report.RootBlockers[i].ShortestChain) < len(report.RootBlockers[j].ShortestChain)
		}
		return report.RootBlockers[i].Node.DisplayKey < report.RootBlockers[j].Node.DisplayKey
	})

	if len(report.AllBlockers) > 0 && len(report.RootBlockers) == 0 {
		report.HasCycle = true
	}
	return report, nil
}

// AnalyzeGraphBlast 沿 Blocks/Directed 边正向 BFS，分析目标任务变更/延期波及的下游未完成任务与父任务摘要。
func AnalyzeGraphBlast(graph *api.StarMapConstellationResponse, sourceKey string) (GraphBlastReport, error) {
	source, ok := findGraphNodeByKey(graph, sourceKey)
	if !ok {
		return GraphBlastReport{}, fmt.Errorf("在当前星图中未找到任务 %q（可尝试调整 --project/--cycle/--root 或 --max-nodes）", sourceKey)
	}

	allByID := make(map[openapi_types.UUID]api.StarMapNodeResponse, len(graph.Nodes))
	openByID := make(map[openapi_types.UUID]api.StarMapNodeResponse, len(graph.Nodes))
	for _, n := range graph.Nodes {
		allByID[n.Id] = n
		if n.StateCategory != api.Closed {
			openByID[n.Id] = n
		}
	}

	type outEdge struct {
		target openapi_types.UUID
		kind   string
	}
	adj := make(map[openapi_types.UUID][]outEdge)
	for _, e := range graph.Edges {
		if e.Kind != "Blocks" && e.Kind != "Directed" {
			continue
		}
		if _, ok := openByID[e.Target]; !ok {
			continue
		}
		if e.Source == e.Target {
			continue
		}
		adj[e.Source] = append(adj[e.Source], outEdge{target: e.Target, kind: e.Kind})
	}
	for id := range adj {
		sort.Slice(adj[id], func(i, j int) bool {
			if adj[id][i].kind != adj[id][j].kind {
				return adj[id][i].kind == "Blocks"
			}
			return openByID[adj[id][i].target].DisplayKey < openByID[adj[id][j].target].DisplayKey
		})
	}

	type bfsState struct {
		id    openapi_types.UUID
		depth int
	}
	visited := map[openapi_types.UUID]bool{source.Id: true}
	queue := []bfsState{{id: source.Id, depth: 0}}

	report := GraphBlastReport{
		Source: toGraphNodeRef(source),
	}
	parentMap := make(map[string]*GraphAffectedParent)

	for len(queue) > 0 {
		curr := queue[0]
		queue = queue[1:]
		for _, edge := range adj[curr.id] {
			if visited[edge.target] {
				continue
			}
			visited[edge.target] = true
			node := openByID[edge.target]
			parentKey := ""
			parentTitle := ""
			if node.ParentTaskId != nil {
				if p, exists := allByID[*node.ParentTaskId]; exists {
					parentKey = p.DisplayKey
					parentTitle = p.Title
				} else {
					parentKey = node.ParentTaskId.String()
				}
				entry, exists := parentMap[parentKey]
				if !exists {
					entry = &GraphAffectedParent{
						ParentKey:   parentKey,
						ParentTitle: parentTitle,
					}
					parentMap[parentKey] = entry
				}
				entry.ImpactedKeys = append(entry.ImpactedKeys, node.DisplayKey)
			}

			report.Impacted = append(report.Impacted, GraphBlastItem{
				Node:        toGraphNodeRef(node),
				Depth:       curr.depth + 1,
				ViaKind:     edge.kind,
				ParentKey:   parentKey,
				ParentTitle: parentTitle,
			})
			queue = append(queue, bfsState{id: edge.target, depth: curr.depth + 1})
		}
	}

	sort.Slice(report.Impacted, func(i, j int) bool {
		if report.Impacted[i].Depth != report.Impacted[j].Depth {
			return report.Impacted[i].Depth < report.Impacted[j].Depth
		}
		return report.Impacted[i].Node.DisplayKey < report.Impacted[j].Node.DisplayKey
	})

	for _, entry := range parentMap {
		sort.Strings(entry.ImpactedKeys)
		report.AffectedParents = append(report.AffectedParents, *entry)
	}
	sort.Slice(report.AffectedParents, func(i, j int) bool {
		if len(report.AffectedParents[i].ImpactedKeys) != len(report.AffectedParents[j].ImpactedKeys) {
			return len(report.AffectedParents[i].ImpactedKeys) > len(report.AffectedParents[j].ImpactedKeys)
		}
		return report.AffectedParents[i].ParentKey < report.AffectedParents[j].ParentKey
	})

	return report, nil
}
