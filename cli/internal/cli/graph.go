package cli

import (
	"fmt"
	"io"
	"sort"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/compat"
	"noa-atlas/cli/internal/output"
)

func newGraphCmd(profileFlag *string) *cobra.Command {
	var (
		project       string
		cycle         string
		rootTask      string
		includeClosed bool
		maxNodes      int
		maxDepth      int
		mode          string
		maxFanout     int
		windowDays    int
		forceRefresh  bool
		outputFormat  string
		whyKey        string
		blastKey      string
	)

	cmd := &cobra.Command{
		Use:     "graph",
		Aliases: []string{"starmap"},
		Short:   "Inspect the task dependency DAG (StarMap constellation)",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format := strings.ToLower(strings.TrimSpace(outputFormat))
			if format == "" {
				format = "table"
			}
			switch format {
			case "table", "brief", "json", "yaml", "dot":
			default:
				return fmt.Errorf("不支持的输出格式 %q，可选值: table|brief|json|yaml|dot", outputFormat)
			}

			whyTarget := strings.TrimSpace(whyKey)
			blastTarget := strings.TrimSpace(blastKey)
			if whyTarget != "" && blastTarget != "" {
				return fmt.Errorf("--why 与 --blast 不能同时指定")
			}

			if maxNodes < 0 {
				return fmt.Errorf("--max-nodes 不能为负数（当前: %d）", maxNodes)
			}
			if maxDepth < 0 || maxFanout < 0 || windowDays < 0 {
				return fmt.Errorf("--max-depth / --max-fanout / --window-days 不能为负数")
			}
			modeValue := strings.ToLower(strings.TrimSpace(mode))
			if modeValue != "" && modeValue != "focus" && modeValue != "overview" {
				return fmt.Errorf("不支持的 --mode %q，可选值: focus|overview", mode)
			}

			eff, projCtx, err := resolveEffectiveAndProjectContext(cmd, *profileFlag, project)
			if err != nil {
				return err
			}
			client, err := newClientFromEffectiveWithDefaultStore(eff)
			if err != nil {
				return err
			}
			if err := requireCapability(cmd, *profileFlag, client, compat.Requirement{
				Capability:    compat.CapStarMapConstellation,
				MinAPIVersion: 2,
				Policy:        compat.PolicyHardError,
				Command:       "atlas graph",
			}); err != nil {
				return err
			}

			projScope := strings.TrimSpace(project)
			cycleScope := strings.TrimSpace(cycle)
			rootScope := strings.TrimSpace(rootTask)

			if projScope == "" && cycleScope == "" && rootScope == "" {
				projScope = strings.TrimSpace(projCtx.Project)
			}
			if projScope == "" && cycleScope == "" && rootScope == "" {
				if whyTarget != "" {
					rootScope = whyTarget
				} else if blastTarget != "" {
					rootScope = blastTarget
				}
			}
			if projScope == "" && cycleScope == "" && rootScope == "" {
				return fmt.Errorf("必须至少指定 --project、--cycle 或 --root 之一（或在 profile 中设置 default_project）")
			}

			params := &api.GetStarMapConstellationParams{}
			if projScope != "" {
				pid, err := resolveProjectID(cmd, client, projScope)
				if err != nil {
					return err
				}
				params.ProjectId = &pid
			}
			if cycleScope != "" {
				cid, err := resolveCycleID(cmd.Context(), client, cycleScope)
				if err != nil {
					return err
				}
				params.CycleId = &cid
			}
			if rootScope != "" {
				params.RootTask = &rootScope
			}
			if includeClosed || cmd.Flags().Changed("include-closed") {
				v := includeClosed
				params.IncludeClosed = &v
			}
			if maxNodes > 0 {
				v := int32(maxNodes)
				params.MaxNodes = &v
			}

			if modeValue != "" {
				params.Mode = &modeValue
			}
			if maxDepth > 0 {
				v := int32(maxDepth)
				params.MaxDepth = &v
			}
			if maxFanout > 0 {
				v := int32(maxFanout)
				params.MaxFanoutPerNode = &v
			}
			// windowDays=0 表示仅活跃任务，需按 Changed 透传
			if cmd.Flags().Changed("window-days") {
				v := int32(windowDays)
				params.WindowDays = &v
			}
			if forceRefresh {
				v := true
				params.ForceRefresh = &v
			}

			graph, err := client.GetStarMap(cmd.Context(), params)
			if err != nil {
				return err
			}

			if err := renderStarMapWithOptions(cmd.OutOrStdout(), format, graph, whyTarget, blastTarget); err != nil {
				return err
			}
			writeStarMapGuardNotice(cmd.ErrOrStderr(), graph)
			maybePrintContextHint(cmd, *profileFlag, format, projScope)
			return nil
		},
	}

	cmd.Flags().StringVarP(&project, "project", "p", "", "Filter by project key prefix or ID")
	cmd.Flags().StringVar(&cycle, "cycle", "", "Filter by cycle name or ID")
	cmd.Flags().StringVar(&rootTask, "root", "", "Expand constellation from root task key or ID")
	cmd.Flags().StringVar(&whyKey, "why", "", "Trace root blockers and shortest blocking chains for a task key")
	cmd.Flags().StringVar(&blastKey, "blast", "", "Trace downstream blast radius and affected parent tasks for a task key")
	cmd.Flags().BoolVar(&includeClosed, "include-closed", false, "Include closed tasks in the constellation graph")
	cmd.Flags().IntVar(&maxNodes, "max-nodes", 0, "Maximum number of nodes to return (0 = server default)")
	cmd.Flags().IntVar(&maxDepth, "max-depth", 0, "Maximum traversal depth for focus mode (0 = server default)")
	cmd.Flags().StringVar(&mode, "mode", "", "Constellation mode: focus|overview (default: inferred by server)")
	cmd.Flags().IntVar(&maxFanout, "max-fanout", 0, "Maximum fan-out per node in focus mode (0 = server default)")
	cmd.Flags().IntVar(&windowDays, "window-days", 0, "Overview time window in days (0 = active tasks only; omit for server default)")
	cmd.Flags().BoolVar(&forceRefresh, "force-refresh", false, "Bypass the overview snapshot cache and recompute")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|brief|json|yaml|dot")
	return cmd
}

func writeStarMapGuardNotice(errOut io.Writer, graph *api.StarMapConstellationResponse) {
	if graph == nil {
		return
	}
	truncated := graph.Truncated != nil && *graph.Truncated
	omittedClosed := int32(0)
	if graph.OmittedClosedCount != nil && *graph.OmittedClosedCount > 0 {
		omittedClosed = *graph.OmittedClosedCount
	}
	omittedFanout := int32(0)
	if graph.OmittedFanoutCount != nil && *graph.OmittedFanoutCount > 0 {
		omittedFanout = *graph.OmittedFanoutCount
	}
	snapshotStatus := ""
	if graph.SnapshotStatus != nil {
		snapshotStatus = strings.TrimSpace(*graph.SnapshotStatus)
	}
	var snapshotNotice string
	switch strings.ToLower(snapshotStatus) {
	case "queued":
		snapshotNotice = "全览快照已排队等待后台生成（可稍后重试获取最新结果）"
	case "running":
		snapshotNotice = "全览快照正在后台生成中（当前展示已有快照，可稍后重试获取最新结果）"
	case "failed":
		if graph.SnapshotError != nil && strings.TrimSpace(*graph.SnapshotError) != "" {
			snapshotNotice = fmt.Sprintf("全览快照后台生成失败：%s（可加 --force-refresh 重试）", strings.TrimSpace(*graph.SnapshotError))
		} else {
			snapshotNotice = "全览快照后台生成失败（可加 --force-refresh 重试）"
		}
	}
	if !truncated && omittedClosed == 0 && omittedFanout == 0 && snapshotNotice == "" {
		return
	}

	var parts []string
	if snapshotNotice != "" {
		parts = append(parts, snapshotNotice)
	}
	if truncated {
		if graph.TotalNodeCount != nil && *graph.TotalNodeCount > 0 {
			if graph.AppliedMaxNodes != nil && *graph.AppliedMaxNodes > 0 {
				parts = append(parts, fmt.Sprintf("图已截断：当前展示 %d/%d 个节点（上限 %d，可调整 --max-nodes 或缩小 --project/--cycle/--root 范围）", len(graph.Nodes), *graph.TotalNodeCount, *graph.AppliedMaxNodes))
			} else {
				parts = append(parts, fmt.Sprintf("图已截断：当前展示 %d/%d 个节点（可调整 --max-nodes 或缩小 --project/--cycle/--root 范围）", len(graph.Nodes), *graph.TotalNodeCount))
			}
		} else {
			parts = append(parts, fmt.Sprintf("图已截断：当前展示 %d 个节点（可调整 --max-nodes 或缩小 --project/--cycle/--root 范围）", len(graph.Nodes)))
		}
	}
	if omittedClosed > 0 {
		parts = append(parts, fmt.Sprintf("已省略 %d 个已关闭任务（如需显示请加 --include-closed）", omittedClosed))
	}
	if omittedFanout > 0 {
		parts = append(parts, fmt.Sprintf("已折叠 %d 个并行关联节点（可调整 --max-fanout）", omittedFanout))
	}
	_, _ = fmt.Fprintf(errOut, "Note: %s\n", strings.Join(parts, "；"))
}

func resolveProjectID(cmd *cobra.Command, client *api.AtlasClient, raw string) (openapi_types.UUID, error) {
	trimmed := strings.TrimSpace(raw)
	if id, err := uuid.Parse(trimmed); err == nil {
		return openapi_types.UUID(id), nil
	}
	projects, err := client.ListProjects(cmd.Context())
	if err != nil {
		return openapi_types.UUID{}, err
	}
	for _, p := range projects {
		if p.KeyPrefix != nil && strings.EqualFold(*p.KeyPrefix, trimmed) {
			return p.Id, nil
		}
	}
	for _, p := range projects {
		if strings.EqualFold(p.Name, trimmed) {
			return p.Id, nil
		}
	}
	return openapi_types.UUID{}, fmt.Errorf("未找到匹配的项目 %q", raw)
}

func renderStarMapWithOptions(out io.Writer, format string, graph *api.StarMapConstellationResponse, whyKey, blastKey string) error {
	switch format {
	case "json":
		return output.WriteJSON(out, graph)
	case "yaml":
		return output.WriteYAML(out, graph)
	case "dot":
		_, err := fmt.Fprint(out, renderStarMapDot(graph))
		return err
	case "brief":
		if whyKey != "" {
			return renderGraphWhy(out, graph, whyKey)
		}
		if blastKey != "" {
			return renderGraphBlast(out, graph, blastKey)
		}
		return renderStarMapBrief(out, graph)
	default:
		if whyKey != "" {
			return renderGraphWhy(out, graph, whyKey)
		}
		if blastKey != "" {
			return renderGraphBlast(out, graph, blastKey)
		}
		return renderStarMapTable(out, graph)
	}
}

func renderStarMapTable(out io.Writer, graph *api.StarMapConstellationResponse) error {
	nodeByID := make(map[openapi_types.UUID]api.StarMapNodeResponse, len(graph.Nodes))
	readyCount := 0
	blockedCount := 0
	closedCount := 0
	for _, n := range graph.Nodes {
		nodeByID[n.Id] = n
		if n.StateCategory == api.Closed {
			closedCount++
		} else if n.IsReady {
			readyCount++
		} else {
			blockedCount++
		}
	}

	blockersByTarget := make(map[openapi_types.UUID][]string)
	for _, e := range graph.Edges {
		if e.Kind != "Blocks" {
			continue
		}
		src, ok := nodeByID[e.Source]
		if !ok || src.StateCategory == api.Closed {
			continue
		}
		blockersByTarget[e.Target] = append(blockersByTarget[e.Target], src.DisplayKey)
	}
	for k := range blockersByTarget {
		sort.Strings(blockersByTarget[k])
	}

	sortedNodes := make([]api.StarMapNodeResponse, len(graph.Nodes))
	copy(sortedNodes, graph.Nodes)
	sort.Slice(sortedNodes, func(i, j int) bool {
		ri, rj := starMapNodeRank(sortedNodes[i]), starMapNodeRank(sortedNodes[j])
		if ri != rj {
			return ri < rj
		}
		return sortedNodes[i].Number < sortedNodes[j].Number
	})

	if _, err := fmt.Fprintf(
		out,
		"Nodes: %d | Ready: %d | Blocked: %d | Closed: %d | Edges: %d\n",
		len(graph.Nodes), readyCount, blockedCount, closedCount, len(graph.Edges),
	); err != nil {
		return err
	}

	if len(sortedNodes) > 0 {
		headers := []string{"KEY", "STATE", "READY", "BLOCKERS", "PARENT", "TITLE"}
		rows := make([][]string, 0, len(sortedNodes))
		for _, n := range sortedNodes {
			ready := "no"
			if n.IsReady {
				ready = "yes"
			}
			blockerStr := "-"
			if keys := blockersByTarget[n.Id]; len(keys) > 0 {
				blockerStr = strings.Join(keys, ",")
			} else if n.UnresolvedBlockerCount > 0 {
				blockerStr = fmt.Sprintf("%d external", n.UnresolvedBlockerCount)
			}
			parentStr := "-"
			if n.ParentTaskId != nil {
				if p, ok := nodeByID[*n.ParentTaskId]; ok {
					parentStr = p.DisplayKey
				} else {
					parentStr = n.ParentTaskId.String()
				}
			}
			rows = append(rows, []string{
				n.DisplayKey,
				n.StateName,
				ready,
				blockerStr,
				parentStr,
				n.Title,
			})
		}
		if err := output.WriteTable(out, headers, rows); err != nil {
			return err
		}
	}

	if len(graph.Edges) > 0 {
		if _, err := fmt.Fprintln(out, "\nEdges:"); err != nil {
			return err
		}
		for _, e := range graph.Edges {
			srcKey := e.Source.String()
			if s, ok := nodeByID[e.Source]; ok {
				srcKey = s.DisplayKey
			}
			dstKey := e.Target.String()
			if t, ok := nodeByID[e.Target]; ok {
				dstKey = t.DisplayKey
			}
			label := edgeDisplayLabel(e)
			if e.Kind == "RelatesTo" {
				if _, err := fmt.Fprintf(out, "  - %s <--[%s]--> %s (%s)\n", srcKey, label, dstKey, e.Kind); err != nil {
					return err
				}
			} else {
				if _, err := fmt.Fprintf(out, "  - %s --[%s]--> %s (%s)\n", srcKey, label, dstKey, e.Kind); err != nil {
					return err
				}
			}
		}
	}

	return nil
}

func starMapNodeRank(n api.StarMapNodeResponse) int {
	if n.StateCategory == api.Closed {
		return 2
	}
	if n.IsReady {
		return 0
	}
	return 1
}

func edgeDisplayLabel(e api.StarMapEdgeResponse) string {
	if e.OutwardLabel != nil && strings.TrimSpace(*e.OutwardLabel) != "" {
		return strings.TrimSpace(*e.OutwardLabel)
	}
	if e.LinkTypeKey != nil && strings.TrimSpace(*e.LinkTypeKey) != "" {
		return strings.TrimSpace(*e.LinkTypeKey)
	}
	return e.Kind
}

func renderStarMapDot(graph *api.StarMapConstellationResponse) string {
	var b strings.Builder
	b.WriteString("digraph NoaAtlas {\n")
	b.WriteString("  rankdir=LR;\n")
	b.WriteString("  node [shape=box, style=rounded];\n")

	for _, n := range graph.Nodes {
		id := escapeDot(n.DisplayKey)
		label := escapeDot(n.DisplayKey + "\\n" + n.Title)
		color := "#64748b"
		if n.StateCategory == api.Closed {
			color = "#16a34a"
		} else if n.IsReady {
			color = "#2563eb"
		} else {
			color = "#dc2626"
		}
		fmt.Fprintf(&b, "  \"%s\" [label=\"%s\", color=\"%s\"];\n", id, label, color)
	}

	nodeKey := make(map[openapi_types.UUID]string, len(graph.Nodes))
	for _, n := range graph.Nodes {
		nodeKey[n.Id] = n.DisplayKey
	}

	for _, e := range graph.Edges {
		src, okSrc := nodeKey[e.Source]
		if !okSrc {
			src = e.Source.String()
		}
		dst, okDst := nodeKey[e.Target]
		if !okDst {
			dst = e.Target.String()
		}
		label := escapeDot(edgeDisplayLabel(e))
		switch e.Kind {
		case "Blocks":
			fmt.Fprintf(&b, "  \"%s\" -> \"%s\" [label=\"%s\", style=solid, color=\"#dc2626\"];\n", escapeDot(src), escapeDot(dst), label)
		case "Directed":
			fmt.Fprintf(&b, "  \"%s\" -> \"%s\" [label=\"%s\", style=dashed, color=\"#2563eb\"];\n", escapeDot(src), escapeDot(dst), label)
		case "ParentChild":
			fmt.Fprintf(&b, "  \"%s\" -> \"%s\" [label=\"%s\", style=dotted, color=\"#64748b\"];\n", escapeDot(src), escapeDot(dst), label)
		case "RelatesTo":
			fmt.Fprintf(&b, "  \"%s\" -> \"%s\" [label=\"%s\", style=dotted, dir=none, color=\"#94a3b8\"];\n", escapeDot(src), escapeDot(dst), label)
		default:
			fmt.Fprintf(&b, "  \"%s\" -> \"%s\" [label=\"%s\", style=dotted, color=\"#94a3b8\"];\n", escapeDot(src), escapeDot(dst), label)
		}
	}

	b.WriteString("}\n")
	return b.String()
}

func escapeDot(s string) string {
	s = strings.ReplaceAll(s, `\`, `\\`)
	s = strings.ReplaceAll(s, `"`, `\"`)
	s = strings.ReplaceAll(s, "\n", `\n`)
	return s
}
