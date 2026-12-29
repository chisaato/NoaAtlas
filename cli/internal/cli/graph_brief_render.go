package cli

import (
	"fmt"
	"io"
	"strings"

	"noa-atlas/cli/internal/api"
)

func renderStarMapBrief(out io.Writer, graph *api.StarMapConstellationResponse) error {
	report := AnalyzeStarMapBrief(graph, defaultBottleneckTopN)

	if _, err := fmt.Fprintf(
		out,
		"StarMap Brief | Nodes: %d (Open: %d, Ready: %d, Blocked: %d, Closed: %d) | Edges: %d\n",
		report.TotalNodes, report.OpenNodes, report.ReadyNodes, report.BlockedNodes, report.ClosedNodes, report.EdgeCount,
	); err != nil {
		return err
	}

	if _, err := fmt.Fprintln(out, "\nExecution Waves:"); err != nil {
		return err
	}
	if len(report.Waves) == 0 {
		if _, err := fmt.Fprintln(out, "  (none)"); err != nil {
			return err
		}
	} else {
		for _, w := range report.Waves {
			label := fmt.Sprintf("Wave %d", w.Wave)
			if w.Wave == 0 {
				label = "Wave 0 (Ready now)"
			}
			if _, err := fmt.Fprintf(out, "  %s (%d):\n", label, len(w.Nodes)); err != nil {
				return err
			}
			for _, item := range w.Nodes {
				after := ""
				if len(item.BlockedBy) > 0 {
					after = fmt.Sprintf(" (after: %s)", strings.Join(item.BlockedBy, ", "))
				}
				if _, err := fmt.Fprintf(out, "    - %s [%s] %s%s\n", item.Node.DisplayKey, item.Node.StateName, item.Node.Title, after); err != nil {
					return err
				}
			}
		}
	}

	if len(report.ExternalBlocked) > 0 {
		if _, err := fmt.Fprintf(out, "\nExternally Blocked (%d, waiting on tasks outside current graph):\n", len(report.ExternalBlocked)); err != nil {
			return err
		}
		for _, n := range report.ExternalBlocked {
			if _, err := fmt.Fprintf(out, "  - %s [%s] %s\n", n.DisplayKey, n.StateName, n.Title); err != nil {
				return err
			}
		}
	}

	if report.HasCycle {
		if _, err := fmt.Fprintf(out, "\nCycle Detected (degraded): %s\n", strings.Join(report.CycleNodes, ", ")); err != nil {
			return err
		}
	}

	if len(report.CriticalPath) > 0 {
		keys := make([]string, 0, len(report.CriticalPath))
		for _, n := range report.CriticalPath {
			keys = append(keys, n.DisplayKey)
		}
		if _, err := fmt.Fprintf(out, "\nCritical Path (%d nodes):\n  %s\n", len(report.CriticalPath), strings.Join(keys, " -> ")); err != nil {
			return err
		}
	} else {
		if _, err := fmt.Fprintln(out, "\nCritical Path:\n  none (no open blocking chains)"); err != nil {
			return err
		}
	}

	if _, err := fmt.Fprintf(out, "\nHigh-Leverage Bottlenecks (Top %d):\n", defaultBottleneckTopN); err != nil {
		return err
	}
	if len(report.Bottlenecks) == 0 {
		if _, err := fmt.Fprintln(out, "  none"); err != nil {
			return err
		}
	} else {
		for _, b := range report.Bottlenecks {
			tag := "[blocked]"
			if b.Node.IsReady {
				tag = "[READY]"
			}
			if _, err := fmt.Fprintf(
				out,
				"  - %s %s unlocks %d downstream (%d direct) — %s\n",
				b.Node.DisplayKey, tag, b.TransitiveUnlocks, b.DirectUnlocks, b.Node.Title,
			); err != nil {
				return err
			}
		}
	}

	return nil
}

func renderGraphWhy(out io.Writer, graph *api.StarMapConstellationResponse, targetKey string) error {
	report, err := AnalyzeGraphWhy(graph, targetKey)
	if err != nil {
		return err
	}

	if _, err := fmt.Fprintf(out, "Why Blocked: %s — %s\n", report.Target.DisplayKey, report.Target.Title); err != nil {
		return err
	}
	if report.IsClosed {
		_, err := fmt.Fprintf(out, "Status: %s (already closed)\n", report.Target.StateName)
		return err
	}
	if report.IsReady && len(report.AllBlockers) == 0 {
		_, err := fmt.Fprintln(out, "Status: READY (no unresolved blockers)")
		return err
	}

	if len(report.RootBlockers) > 0 {
		if _, err := fmt.Fprintf(out, "\nRoot Blockers (%d):\n", len(report.RootBlockers)); err != nil {
			return err
		}
		for _, rb := range report.RootBlockers {
			tag := "[blocked]"
			if rb.Node.IsReady {
				tag = "[READY]"
			}
			if _, err := fmt.Fprintf(out, "  - %s %s %s\n", rb.Node.DisplayKey, tag, rb.Node.Title); err != nil {
				return err
			}
			if _, err := fmt.Fprintf(out, "    chain: %s\n", strings.Join(rb.ShortestChain, " -> ")); err != nil {
				return err
			}
		}
	} else if report.HasCycle {
		keys := make([]string, 0, len(report.AllBlockers))
		for _, b := range report.AllBlockers {
			keys = append(keys, b.DisplayKey)
		}
		if _, err := fmt.Fprintf(out, "\nCycle Detected among upstream blockers (no acyclic root): %s\n", strings.Join(keys, ", ")); err != nil {
			return err
		}
	} else if report.ExternalBlockers > 0 {
		if _, err := fmt.Fprintf(out, "\nBlocked by %d unresolved blocker(s) outside the current graph scope.\n", report.ExternalBlockers); err != nil {
			return err
		}
	}

	return nil
}

func renderGraphBlast(out io.Writer, graph *api.StarMapConstellationResponse, sourceKey string) error {
	report, err := AnalyzeGraphBlast(graph, sourceKey)
	if err != nil {
		return err
	}

	if _, err := fmt.Fprintf(out, "Blast Radius: %s — %s\n", report.Source.DisplayKey, report.Source.Title); err != nil {
		return err
	}
	if len(report.Impacted) == 0 {
		_, err := fmt.Fprintln(out, "Impacted Downstream Tasks: 0 (no open downstream tasks impacted)")
		return err
	}

	if _, err := fmt.Fprintf(out, "\nImpacted Downstream Tasks (%d):\n", len(report.Impacted)); err != nil {
		return err
	}
	for _, item := range report.Impacted {
		parentNote := ""
		if item.ParentKey != "" {
			parentNote = fmt.Sprintf(" [parent: %s]", item.ParentKey)
		}
		if _, err := fmt.Fprintf(
			out,
			"  - %s (depth %d, via %s) [%s] %s%s\n",
			item.Node.DisplayKey, item.Depth, item.ViaKind, item.Node.StateName, item.Node.Title, parentNote,
		); err != nil {
			return err
		}
	}

	if len(report.AffectedParents) > 0 {
		if _, err := fmt.Fprintf(out, "\nAffected Parent Tasks (%d):\n", len(report.AffectedParents)); err != nil {
			return err
		}
		for _, p := range report.AffectedParents {
			titleSuffix := ""
			if p.ParentTitle != "" {
				titleSuffix = " — " + p.ParentTitle
			}
			if _, err := fmt.Fprintf(
				out,
				"  - %s%s: %d impacted (%s)\n",
				p.ParentKey, titleSuffix, len(p.ImpactedKeys), strings.Join(p.ImpactedKeys, ", "),
			); err != nil {
				return err
			}
		}
	}

	return nil
}
