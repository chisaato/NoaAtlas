package render

import (
	"fmt"
	"io"
	"strconv"
	"strings"

	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/output"
)

// RenderWorkflowTemplates 渲染工作流模板列表（atlas workflow list）。
func RenderWorkflowTemplates(out io.Writer, format output.Format, workflows []api.WorkflowResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, workflows)
	case output.FormatYAML:
		return output.WriteYAML(out, workflows)
	case output.FormatWide:
		headers := []string{"KEY", "NAME", "SCOPE", "DEFAULT", "MODE", "STATES", "PROJECTS", "ID"}
		rows := make([][]string, 0, len(workflows))
		for _, wf := range workflows {
			stateNames := make([]string, 0, len(wf.States))
			for _, st := range wf.States {
				stateNames = append(stateNames, fmt.Sprintf("%s(%s)", st.Name, st.Category))
			}
			rows = append(rows, []string{
				wf.Key,
				wf.Name,
				formatWorkflowScope(wf.IsSystem),
				formatBoolYesNo(wf.IsWorkspaceDefault != nil && *wf.IsWorkspaceDefault),
				formatWorkflowMode(wf.StrictTransitions),
				fmt.Sprintf("%d (%s)", len(wf.States), strings.Join(stateNames, ", ")),
				formatOptionalCount(wf.UsageCount),
				wf.Id.String(),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"KEY", "NAME", "SCOPE", "DEFAULT", "MODE", "STATES", "PROJECTS"}
		rows := make([][]string, 0, len(workflows))
		for _, wf := range workflows {
			rows = append(rows, []string{
				wf.Key,
				wf.Name,
				formatWorkflowScope(wf.IsSystem),
				formatBoolYesNo(wf.IsWorkspaceDefault != nil && *wf.IsWorkspaceDefault),
				formatWorkflowMode(wf.StrictTransitions),
				strconv.Itoa(len(wf.States)),
				formatOptionalCount(wf.UsageCount),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// RenderWorkflowDetail 渲染单个工作流模板详情（状态清单及允许的流转边）。
func RenderWorkflowDetail(out io.Writer, format output.Format, wf api.WorkflowResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, wf)
	case output.FormatYAML:
		return output.WriteYAML(out, wf)
	default:
		if _, err := fmt.Fprintf(out, "Key:         %s\n", wf.Key); err != nil {
			return err
		}
		if _, err := fmt.Fprintf(out, "Name:        %s\n", wf.Name); err != nil {
			return err
		}
		if _, err := fmt.Fprintf(out, "ID:          %s\n", wf.Id.String()); err != nil {
			return err
		}
		if _, err := fmt.Fprintf(out, "Scope:       %s\n", formatWorkflowScope(wf.IsSystem)); err != nil {
			return err
		}
		if _, err := fmt.Fprintf(out, "Default:     %s\n", formatBoolYesNo(wf.IsWorkspaceDefault != nil && *wf.IsWorkspaceDefault)); err != nil {
			return err
		}
		if _, err := fmt.Fprintf(out, "Mode:        %s\n", formatWorkflowMode(wf.StrictTransitions)); err != nil {
			return err
		}
		if _, err := fmt.Fprintf(out, "Projects:    %s\n", formatOptionalCount(wf.UsageCount)); err != nil {
			return err
		}
		if wf.Description != nil && strings.TrimSpace(*wf.Description) != "" {
			if _, err := fmt.Fprintf(out, "Description: %s\n", strings.TrimSpace(*wf.Description)); err != nil {
				return err
			}
		}

		if _, err := fmt.Fprintln(out, "\nStates:"); err != nil {
			return err
		}
		stateByID := make(map[openapi_types.UUID]api.WorkflowStateResponse, len(wf.States))
		stateRows := make([][]string, 0, len(wf.States))
		for _, st := range wf.States {
			stateByID[st.Id] = st
			stateRows = append(stateRows, []string{
				st.Name,
				string(st.Category),
				st.Color,
				formatBoolYesNo(st.IsDefault),
			})
		}
		if err := output.WriteTable(out, []string{"NAME", "CATEGORY", "COLOR", "DEFAULT"}, stateRows); err != nil {
			return err
		}

		if _, err := fmt.Fprintln(out, "\nTransitions:"); err != nil {
			return err
		}
		if !wf.StrictTransitions {
			if _, err := fmt.Fprintln(out, "Flexible mode: transitions between any states in this workflow are allowed."); err != nil {
				return err
			}
		}
		var transitions []api.WorkflowTransitionResponse
		if wf.Transitions != nil {
			transitions = *wf.Transitions
		}
		if len(transitions) == 0 {
			if wf.StrictTransitions {
				_, err := fmt.Fprintln(out, "(none)")
				return err
			}
			return nil
		}
		transRows := make([][]string, 0, len(transitions))
		for _, tr := range transitions {
			fromName := tr.FromStateId.String()
			if st, ok := stateByID[tr.FromStateId]; ok {
				fromName = st.Name
			}
			toName := tr.ToStateId.String()
			if st, ok := stateByID[tr.ToStateId]; ok {
				toName = st.Name
			}
			transRows = append(transRows, []string{
				fromName,
				"->",
				toName,
				DerefOr(tr.Name, "-"),
			})
		}
		return output.WriteTable(out, []string{"FROM", "", "TO", "NAME"}, transRows)
	}
}

// RenderLabelSets 渲染标签集模板列表（atlas labelset list）。
func RenderLabelSets(out io.Writer, format output.Format, sets []api.LabelSetResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, sets)
	case output.FormatYAML:
		return output.WriteYAML(out, sets)
	case output.FormatWide:
		headers := []string{"ID", "NAME", "DEFAULT", "LABELS", "PROJECTS", "DESCRIPTION"}
		rows := make([][]string, 0, len(sets))
		for _, ls := range sets {
			rows = append(rows, []string{
				ls.Id.String(),
				ls.Name,
				formatBoolYesNo(ls.IsDefault),
				strconv.Itoa(len(ls.Labels)),
				strconv.Itoa(int(ls.UsageCount)),
				DerefOr(ls.Description, "-"),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"NAME", "DEFAULT", "LABELS", "PROJECTS", "DESCRIPTION"}
		rows := make([][]string, 0, len(sets))
		for _, ls := range sets {
			rows = append(rows, []string{
				ls.Name,
				formatBoolYesNo(ls.IsDefault),
				strconv.Itoa(len(ls.Labels)),
				strconv.Itoa(int(ls.UsageCount)),
				DerefOr(ls.Description, "-"),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// RenderLabels 渲染标签列表（table/wide/json/yaml）。
func RenderLabels(out io.Writer, format output.Format, labels []api.TaskLabelResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, labels)
	case output.FormatYAML:
		return output.WriteYAML(out, labels)
	case output.FormatWide:
		headers := []string{"ID", "NAME", "COLOR", "LABEL SET", "SCOPE", "GROUP", "DESCRIPTION"}
		rows := make([][]string, 0, len(labels))
		for _, l := range labels {
			rows = append(rows, []string{
				l.Id.String(),
				l.Name,
				l.Color,
				DerefOr(l.LabelSetName, "-"),
				FormatLabelScope(l.Scope),
				FormatLabelGroup(l.GroupKey, l.GroupName),
				DerefOr(l.Description, "-"),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"NAME", "COLOR", "LABEL SET", "SCOPE", "GROUP", "DESCRIPTION"}
		rows := make([][]string, 0, len(labels))
		for _, l := range labels {
			rows = append(rows, []string{
				l.Name,
				l.Color,
				DerefOr(l.LabelSetName, "-"),
				FormatLabelScope(l.Scope),
				FormatLabelGroup(l.GroupKey, l.GroupName),
				DerefOr(l.Description, "-"),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// FormatLabelScope 将后端 scope 枚举转为可读标签作用域名称。
func FormatLabelScope(scope string) string {
	switch strings.ToLower(strings.TrimSpace(scope)) {
	case "template":
		return "Template"
	case "project":
		return "Project"
	case "workspace":
		return "Workspace"
	default:
		if strings.TrimSpace(scope) == "" {
			return "Workspace"
		}
		return scope
	}
}

// FormatLabelGroup 格式化互斥标签组显示文本。
func FormatLabelGroup(groupKey, groupName *string) string {
	key := ""
	if groupKey != nil {
		key = strings.TrimSpace(*groupKey)
	}
	name := ""
	if groupName != nil {
		name = strings.TrimSpace(*groupName)
	}
	switch {
	case key != "" && name != "" && !strings.EqualFold(key, name):
		return fmt.Sprintf("%s (%s)", name, key)
	case name != "":
		return name
	case key != "":
		return key
	default:
		return "-"
	}
}

func formatWorkflowScope(isSystem bool) string {
	if isSystem {
		return "System"
	}
	return "Workspace"
}

func formatWorkflowMode(strict bool) string {
	if strict {
		return "strict"
	}
	return "flexible"
}

func formatBoolYesNo(v bool) string {
	if v {
		return "yes"
	}
	return "no"
}

func formatOptionalCount(v *int32) string {
	if v == nil {
		return "0"
	}
	return strconv.Itoa(int(*v))
}
