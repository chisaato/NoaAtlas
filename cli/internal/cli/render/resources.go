package render

import (
	"fmt"
	"io"
	"strconv"
	"strings"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/output"
)

// RenderProjects 渲染项目列表（table/wide/json/yaml）。
func RenderProjects(out io.Writer, format output.Format, projects []api.ProjectResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, projects)
	case output.FormatYAML:
		return output.WriteYAML(out, projects)
	case output.FormatWide:
		headers := []string{"PREFIX", "NAME", "VISIBILITY", "TASKS", "WORKFLOW", "ID"}
		rows := make([][]string, 0, len(projects))
		for _, p := range projects {
			rows = append(rows, []string{
				ProjectPrefix(p),
				p.Name,
				string(p.Visibility),
				strconv.Itoa(int(p.TaskCount)),
				p.EffectiveWorkflow.Key,
				p.Id.String(),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"PREFIX", "NAME", "VISIBILITY", "TASKS"}
		rows := make([][]string, 0, len(projects))
		for _, p := range projects {
			rows = append(rows, []string{
				ProjectPrefix(p),
				p.Name,
				string(p.Visibility),
				strconv.Itoa(int(p.TaskCount)),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// RenderCycles 渲染周期（Cycle）列表（table/wide/json/yaml）。
func RenderCycles(out io.Writer, format output.Format, cycles []api.CycleResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, cycles)
	case output.FormatYAML:
		return output.WriteYAML(out, cycles)
	case output.FormatWide:
		headers := []string{"NAME", "ACTIVE", "PROGRESS", "STARTS", "ENDS", "GOAL", "ID"}
		rows := make([][]string, 0, len(cycles))
		for _, c := range cycles {
			active := "no"
			if c.IsActive {
				active = "yes"
			}
			starts := "-"
			if c.StartsAt != nil {
				starts = c.StartsAt.Format("2006-01-02")
			}
			ends := "-"
			if c.EndsAt != nil {
				ends = c.EndsAt.Format("2006-01-02")
			}
			rows = append(rows, []string{
				c.Name,
				active,
				fmt.Sprintf("%d/%d", c.ClosedCount, c.TaskCount),
				starts,
				ends,
				DerefOr(c.Goal, "-"),
				c.Id.String(),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"NAME", "ACTIVE", "PROGRESS", "ENDS"}
		rows := make([][]string, 0, len(cycles))
		for _, c := range cycles {
			active := "no"
			if c.IsActive {
				active = "yes"
			}
			ends := "-"
			if c.EndsAt != nil {
				ends = c.EndsAt.Format("2006-01-02")
			}
			rows = append(rows, []string{
				c.Name,
				active,
				fmt.Sprintf("%d/%d", c.ClosedCount, c.TaskCount),
				ends,
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// RenderViews 渲染已保存视图（SavedView）列表（table/wide/json/yaml）。
func RenderViews(out io.Writer, format output.Format, views []api.SavedViewResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, views)
	case output.FormatYAML:
		return output.WriteYAML(out, views)
	case output.FormatWide:
		headers := []string{"NAME", "TYPE", "PINNED", "DENSITY", "JQL", "ID"}
		rows := make([][]string, 0, len(views))
		for _, v := range views {
			pinned := "no"
			if v.IsPinned {
				pinned = "yes"
			}
			rows = append(rows, []string{
				v.Name,
				string(v.DisplayType),
				pinned,
				v.Density,
				OrDash(v.Jql),
				v.Id.String(),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"NAME", "TYPE", "PINNED", "JQL"}
		rows := make([][]string, 0, len(views))
		for _, v := range views {
			pinned := "no"
			if v.IsPinned {
				pinned = "yes"
			}
			rows = append(rows, []string{
				v.Name,
				string(v.DisplayType),
				pinned,
				OrDash(v.Jql),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// RenderWorkflows 渲染工作流定义列表（table/wide/json/yaml）。
func RenderWorkflows(out io.Writer, format output.Format, workflows []api.WorkflowResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, workflows)
	case output.FormatYAML:
		return output.WriteYAML(out, workflows)
	case output.FormatWide:
		headers := []string{"KEY", "NAME", "STRICT", "SYSTEM", "STATES", "ID"}
		rows := make([][]string, 0, len(workflows))
		for _, wf := range workflows {
			stateNames := make([]string, 0, len(wf.States))
			for _, st := range wf.States {
				stateNames = append(stateNames, fmt.Sprintf("%s(%s)", st.Name, st.Category))
			}
			rows = append(rows, []string{
				wf.Key,
				wf.Name,
				strconv.FormatBool(wf.StrictTransitions),
				strconv.FormatBool(wf.IsSystem),
				strings.Join(stateNames, ", "),
				wf.Id.String(),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"KEY", "NAME", "STRICT", "STATES"}
		rows := make([][]string, 0, len(workflows))
		for _, wf := range workflows {
			stateNames := make([]string, 0, len(wf.States))
			for _, st := range wf.States {
				stateNames = append(stateNames, st.Name)
			}
			rows = append(rows, []string{
				wf.Key,
				wf.Name,
				strconv.FormatBool(wf.StrictTransitions),
				strings.Join(stateNames, ", "),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// RenderLinkTypes 渲染任务关联类型定义列表（table/wide/json/yaml/md）。
func RenderLinkTypes(out io.Writer, format output.Format, items []api.TaskLinkTypeResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, items)
	case output.FormatYAML:
		return output.WriteYAML(out, items)
	case output.FormatMD:
		var b strings.Builder
		b.WriteString("| KEY | NAME | OUTWARD | INWARD | SEMANTICS | ACYCLIC | ENABLED | SYSTEM |\n")
		b.WriteString("| --- | --- | --- | --- | --- | --- | --- | --- |\n")
		for _, lt := range items {
			fmt.Fprintf(&b, "| %s | %s | %s | %s | %s | %t | %t | %t |\n",
				lt.Key, lt.Name, lt.OutwardLabel, lt.InwardLabel,
				string(lt.Semantics), lt.EnforceAcyclic, lt.IsEnabled, lt.IsSystem)
		}
		_, err := io.WriteString(out, b.String())
		return err
	case output.FormatWide:
		headers := []string{"KEY", "NAME", "OUTWARD", "INWARD", "SEMANTICS", "ACYCLIC", "ENABLED", "SYSTEM", "ID"}
		rows := make([][]string, 0, len(items))
		for _, lt := range items {
			rows = append(rows, []string{
				lt.Key,
				lt.Name,
				lt.OutwardLabel,
				lt.InwardLabel,
				string(lt.Semantics),
				strconv.FormatBool(lt.EnforceAcyclic),
				strconv.FormatBool(lt.IsEnabled),
				strconv.FormatBool(lt.IsSystem),
				lt.Id.String(),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"KEY", "NAME", "OUTWARD", "INWARD", "SEMANTICS", "ENABLED"}
		rows := make([][]string, 0, len(items))
		for _, lt := range items {
			rows = append(rows, []string{
				lt.Key,
				lt.Name,
				lt.OutwardLabel,
				lt.InwardLabel,
				string(lt.Semantics),
				strconv.FormatBool(lt.IsEnabled),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// ProjectPrefix 返回项目的有效前缀（优先 EffectivePrefix，其次 KeyPrefix）。
func ProjectPrefix(p api.ProjectResponse) string {
	if p.EffectivePrefix != nil && *p.EffectivePrefix != "" {
		return *p.EffectivePrefix
	}
	if p.KeyPrefix != nil && *p.KeyPrefix != "" {
		return *p.KeyPrefix
	}
	return "-"
}

// TaskProjectLabel 格式化任务详情中的归属项目标签。
func TaskProjectLabel(t *api.TaskDetailResponse) string {
	if t.ProjectPrefix != nil && *t.ProjectPrefix != "" {
		if t.ProjectName != nil && *t.ProjectName != "" {
			return fmt.Sprintf("%s (%s)", *t.ProjectPrefix, *t.ProjectName)
		}
		return *t.ProjectPrefix
	}
	return DerefOr(t.ProjectName, "-")
}

// DerefOr 安全解引用字符串指针，为空或全空白时返回 fallback。
func DerefOr(p *string, fallback string) string {
	if p == nil || strings.TrimSpace(*p) == "" {
		return fallback
	}
	return *p
}

// OrDash 将空白字符串格式化为 "-"。
func OrDash(s string) string {
	if strings.TrimSpace(s) == "" {
		return "-"
	}
	return s
}
