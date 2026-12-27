package render

import (
	"context"
	"fmt"
	"io"
	"net/http"
	"strconv"
	"strings"
	"time"

	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/media"
	"noa-atlas/cli/internal/output"
)

// TaskListPageEnvelope 统一封装任务列表 JSON/YAML 分页输出信封。
type TaskListPageEnvelope[T any] struct {
	Items      []T     `json:"items" yaml:"items"`
	NextCursor *string `json:"nextCursor" yaml:"nextCursor"`
	HasMore    bool    `json:"hasMore" yaml:"hasMore"`
	TotalCount *int32  `json:"totalCount,omitempty" yaml:"totalCount,omitempty"`
}

// TaskFieldSpec 描述 `--fields` 可投影的单个任务字段。
type TaskFieldSpec struct {
	Name        string
	Header      string
	Description string
	JSONValue   func(api.TaskListItemResponse) any
	TableValue  func(api.TaskListItemResponse) string
}

// TaskFieldSpecs 定义任务列表支持的全部白名单字段投影规范。
var TaskFieldSpecs = []TaskFieldSpec{
	{
		Name:        "id",
		Header:      "ID",
		Description: "Task UUID",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.Id.String() },
		TableValue:  func(t api.TaskListItemResponse) string { return t.Id.String() },
	},
	{
		Name:        "key",
		Header:      "KEY",
		Description: "Display key (e.g. PROJ-12 or #42)",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.DisplayKey },
		TableValue:  func(t api.TaskListItemResponse) string { return t.DisplayKey },
	},
	{
		Name:        "number",
		Header:      "NUMBER",
		Description: "Global numeric task number",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.Number },
		TableValue:  func(t api.TaskListItemResponse) string { return strconv.FormatInt(t.Number, 10) },
	},
	{
		Name:        "title",
		Header:      "TITLE",
		Description: "Task title",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.Title },
		TableValue:  func(t api.TaskListItemResponse) string { return t.Title },
	},
	{
		Name:        "state",
		Header:      "STATE",
		Description: "Workflow state name",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.StateName },
		TableValue:  func(t api.TaskListItemResponse) string { return t.StateName },
	},
	{
		Name:        "category",
		Header:      "CATEGORY",
		Description: "State category (Open|Active|Closed)",
		JSONValue:   func(t api.TaskListItemResponse) any { return string(t.StateCategory) },
		TableValue:  func(t api.TaskListItemResponse) string { return string(t.StateCategory) },
	},
	{
		Name:        "priority",
		Header:      "PRIORITY",
		Description: "Task priority",
		JSONValue:   func(t api.TaskListItemResponse) any { return string(t.Priority) },
		TableValue:  func(t api.TaskListItemResponse) string { return string(t.Priority) },
	},
	{
		Name:        "assignee",
		Header:      "ASSIGNEE",
		Description: "Assignee display name",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.AssigneeName },
		TableValue:  func(t api.TaskListItemResponse) string { return DerefOr(t.AssigneeName, "-") },
	},
	{
		Name:        "project",
		Header:      "PROJECT",
		Description: "Project prefix or name",
		JSONValue:   func(t api.TaskListItemResponse) any { return taskListItemProject(t) },
		TableValue:  func(t api.TaskListItemResponse) string { return taskListItemProject(t) },
	},
	{
		Name:        "cycle",
		Header:      "CYCLE",
		Description: "Associated cycle IDs",
		JSONValue: func(t api.TaskListItemResponse) any {
			ids := make([]string, 0, len(t.CycleIds))
			for _, id := range t.CycleIds {
				ids = append(ids, id.String())
			}
			return ids
		},
		TableValue: func(t api.TaskListItemResponse) string {
			if len(t.CycleIds) == 0 {
				return "-"
			}
			ids := make([]string, 0, len(t.CycleIds))
			for _, id := range t.CycleIds {
				ids = append(ids, id.String())
			}
			return strings.Join(ids, ",")
		},
	},
	{
		Name:        "resolution",
		Header:      "RESOLUTION",
		Description: "Task resolution",
		JSONValue:   func(t api.TaskListItemResponse) any { return string(t.Resolution) },
		TableValue:  func(t api.TaskListItemResponse) string { return string(t.Resolution) },
	},
	{
		Name:        "ready",
		Header:      "READY",
		Description: "Whether the task has no unresolved blockers",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.IsReady },
		TableValue: func(t api.TaskListItemResponse) string {
			if t.IsReady {
				return "yes"
			}
			return "no"
		},
	},
	{
		Name:        "blockers",
		Header:      "BLOCKERS",
		Description: "Unresolved blocker count",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.UnresolvedBlockerCount },
		TableValue:  func(t api.TaskListItemResponse) string { return strconv.Itoa(int(t.UnresolvedBlockerCount)) },
	},
	{
		Name:        "parent",
		Header:      "PARENT",
		Description: "Parent task key or ID",
		JSONValue: func(t api.TaskListItemResponse) any {
			if t.ParentKey != nil && strings.TrimSpace(*t.ParentKey) != "" {
				return strings.TrimSpace(*t.ParentKey)
			}
			if t.ParentTaskId != nil {
				return t.ParentTaskId.String()
			}
			return nil
		},
		TableValue: func(t api.TaskListItemResponse) string {
			if t.ParentKey != nil && strings.TrimSpace(*t.ParentKey) != "" {
				return strings.TrimSpace(*t.ParentKey)
			}
			if t.ParentTaskId != nil {
				return t.ParentTaskId.String()
			}
			return "-"
		},
	},
	{
		Name:        "children",
		Header:      "CHILDREN",
		Description: "Child task progress (done/total)",
		JSONValue: func(t api.TaskListItemResponse) any {
			return map[string]int32{
				"done":  t.ChildDone,
				"total": t.ChildTotal,
			}
		},
		TableValue: func(t api.TaskListItemResponse) string {
			return fmt.Sprintf("%d/%d", t.ChildDone, t.ChildTotal)
		},
	},
	{
		Name:        "created",
		Header:      "CREATED",
		Description: "Creation timestamp",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.CreatedAt.Format(time.RFC3339) },
		TableValue:  func(t api.TaskListItemResponse) string { return t.CreatedAt.Format("2006-01-02 15:04") },
	},
	{
		Name:        "updated",
		Header:      "UPDATED",
		Description: "Last update timestamp",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.UpdatedAt.Format(time.RFC3339) },
		TableValue:  func(t api.TaskListItemResponse) string { return t.UpdatedAt.Format("2006-01-02 15:04") },
	},
	{
		Name:        "closed",
		Header:      "CLOSED",
		Description: "Close timestamp",
		JSONValue: func(t api.TaskListItemResponse) any {
			if t.ClosedAt == nil {
				return nil
			}
			return t.ClosedAt.Format(time.RFC3339)
		},
		TableValue: func(t api.TaskListItemResponse) string {
			if t.ClosedAt == nil {
				return "-"
			}
			return t.ClosedAt.Format("2006-01-02 15:04")
		},
	},
	{
		Name:        "labels",
		Header:      "LABELS",
		Description: "Attached task labels",
		JSONValue: func(t api.TaskListItemResponse) any {
			return FormatTaskLabelNames(t.Labels)
		},
		TableValue: func(t api.TaskListItemResponse) string {
			names := FormatTaskLabelNames(t.Labels)
			if len(names) == 0 {
				return "-"
			}
			return strings.Join(names, ",")
		},
	},
	{
		Name:        "body",
		Header:      "BODY",
		Description: "Markdown description body",
		JSONValue:   func(t api.TaskListItemResponse) any { return t.DescriptionMd },
		TableValue: func(t api.TaskListItemResponse) string {
			if t.DescriptionMd == nil || strings.TrimSpace(*t.DescriptionMd) == "" {
				return "-"
			}
			line := strings.Join(strings.Fields(*t.DescriptionMd), " ")
			if len([]rune(line)) > 60 {
				return string([]rune(line)[:57]) + "..."
			}
			return line
		},
	},
}

func taskListItemProject(t api.TaskListItemResponse) string {
	if t.ProjectPrefix != nil && *t.ProjectPrefix != "" {
		return *t.ProjectPrefix
	}
	return t.ProjectName
}

// ValidTaskFieldNames 返回所有支持的 `--fields` 字段名称。
func ValidTaskFieldNames() []string {
	names := make([]string, 0, len(TaskFieldSpecs))
	for _, s := range TaskFieldSpecs {
		names = append(names, s.Name)
	}
	return names
}

// ParseTaskFields 解析逗号分隔的 `--fields` 白名单字段列表。
func ParseTaskFields(raw string) ([]TaskFieldSpec, error) {
	trimmed := strings.TrimSpace(raw)
	if trimmed == "" {
		return nil, nil
	}

	lookup := make(map[string]TaskFieldSpec, len(TaskFieldSpecs))
	for _, s := range TaskFieldSpecs {
		lookup[s.Name] = s
	}

	parts := strings.Split(trimmed, ",")
	selected := make([]TaskFieldSpec, 0, len(parts))
	seen := make(map[string]struct{}, len(parts))
	for _, p := range parts {
		name := strings.ToLower(strings.TrimSpace(p))
		if name == "" {
			continue
		}
		spec, ok := lookup[name]
		if !ok {
			return nil, fmt.Errorf("未知的 --fields 字段 %q（可选: %s）", strings.TrimSpace(p), strings.Join(ValidTaskFieldNames(), ", "))
		}
		if _, dup := seen[spec.Name]; dup {
			continue
		}
		seen[spec.Name] = struct{}{}
		selected = append(selected, spec)
	}
	if len(selected) == 0 {
		return nil, fmt.Errorf("--fields 不能为空（可选: %s）", strings.Join(ValidTaskFieldNames(), ", "))
	}
	return selected, nil
}

// FormatTaskLabelNames 提取任务标签名称列表。
func FormatTaskLabelNames(labels *[]api.TaskLabelBadgeDto) []string {
	if labels == nil || len(*labels) == 0 {
		return []string{}
	}
	names := make([]string, 0, len(*labels))
	for _, l := range *labels {
		names = append(names, l.Name)
	}
	return names
}

// WriteTaskPaginationNotice 在非结构化输出下向 stderr 输出分页续翻提示。
func WriteTaskPaginationNotice(errOut io.Writer, page *api.TaskListPageResponse) {
	if page == nil || !page.HasMore {
		return
	}
	nextCursor := ""
	if page.NextCursor != nil {
		nextCursor = strings.TrimSpace(*page.NextCursor)
	}
	if page.TotalCount != nil && *page.TotalCount > 0 {
		if nextCursor != "" {
			_, _ = fmt.Fprintf(errOut, "Showing %d of %d tasks. More available: pass --cursor %s (or --all)\n", len(page.Items), *page.TotalCount, nextCursor)
			return
		}
		_, _ = fmt.Fprintf(errOut, "Showing %d of %d tasks. More available (use --all to fetch all pages)\n", len(page.Items), *page.TotalCount)
		return
	}
	if nextCursor != "" {
		_, _ = fmt.Fprintf(errOut, "More tasks available. Next page: pass --cursor %s (or --all)\n", nextCursor)
		return
	}
	_, _ = fmt.Fprintln(errOut, "More tasks available (use --all to fetch all pages)")
}

// RenderProjectedTasks 按指定字段投影渲染任务列表。
func RenderProjectedTasks(out io.Writer, format output.Format, page *api.TaskListPageResponse, fields []TaskFieldSpec) error {
	tasks := page.Items
	switch format {
	case output.FormatJSON, output.FormatYAML:
		projected := make([]map[string]any, 0, len(tasks))
		for _, t := range tasks {
			item := make(map[string]any, len(fields))
			for _, f := range fields {
				item[f.Name] = f.JSONValue(t)
			}
			projected = append(projected, item)
		}
		envelope := TaskListPageEnvelope[map[string]any]{
			Items:      projected,
			NextCursor: page.NextCursor,
			HasMore:    page.HasMore,
			TotalCount: page.TotalCount,
		}
		if format == output.FormatJSON {
			return output.WriteJSON(out, envelope)
		}
		return output.WriteYAML(out, envelope)
	case output.FormatMD:
		var b strings.Builder
		headers := make([]string, 0, len(fields))
		seps := make([]string, 0, len(fields))
		for _, f := range fields {
			headers = append(headers, f.Header)
			seps = append(seps, "---")
		}
		fmt.Fprintf(&b, "| %s |\n", strings.Join(headers, " | "))
		fmt.Fprintf(&b, "| %s |\n", strings.Join(seps, " | "))
		for _, t := range tasks {
			vals := make([]string, 0, len(fields))
			for _, f := range fields {
				vals = append(vals, strings.ReplaceAll(f.TableValue(t), "|", "\\|"))
			}
			fmt.Fprintf(&b, "| %s |\n", strings.Join(vals, " | "))
		}
		_, err := fmt.Fprint(out, b.String())
		return err
	default:
		headers := make([]string, 0, len(fields))
		for _, f := range fields {
			headers = append(headers, f.Header)
		}
		rows := make([][]string, 0, len(tasks))
		for _, t := range tasks {
			row := make([]string, 0, len(fields))
			for _, f := range fields {
				row = append(row, f.TableValue(t))
			}
			rows = append(rows, row)
		}
		return output.WriteTable(out, headers, rows)
	}
}

// RenderTasks 渲染完整任务列表（table/wide/json/yaml/md）。
func RenderTasks(out io.Writer, format output.Format, page *api.TaskListPageResponse, mdRenderer func([]api.TaskListItemResponse) ([]byte, error)) error {
	tasks := page.Items
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, TaskListPageEnvelope[api.TaskListItemResponse]{
			Items:      tasks,
			NextCursor: page.NextCursor,
			HasMore:    page.HasMore,
			TotalCount: page.TotalCount,
		})
	case output.FormatYAML:
		return output.WriteYAML(out, TaskListPageEnvelope[api.TaskListItemResponse]{
			Items:      tasks,
			NextCursor: page.NextCursor,
			HasMore:    page.HasMore,
			TotalCount: page.TotalCount,
		})
	case output.FormatMD:
		data, err := mdRenderer(tasks)
		if err != nil {
			return err
		}
		_, err = out.Write(data)
		return err
	case output.FormatWide:
		headers := []string{"KEY", "STATE", "CATEGORY", "PRIORITY", "ASSIGNEE", "PROJECT", "LABELS", "READY", "TITLE"}
		rows := make([][]string, 0, len(tasks))
		for _, t := range tasks {
			assignee := DerefOr(t.AssigneeName, "-")
			ready := "no"
			if t.IsReady {
				ready = "yes"
			}
			proj := t.ProjectName
			if t.ProjectPrefix != nil && *t.ProjectPrefix != "" {
				proj = *t.ProjectPrefix
			}
			labelStr := "-"
			if names := FormatTaskLabelNames(t.Labels); len(names) > 0 {
				labelStr = strings.Join(names, ",")
			}
			rows = append(rows, []string{
				t.DisplayKey,
				t.StateName,
				string(t.StateCategory),
				string(t.Priority),
				assignee,
				proj,
				labelStr,
				ready,
				t.Title,
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"KEY", "STATE", "PRIORITY", "ASSIGNEE", "TITLE"}
		rows := make([][]string, 0, len(tasks))
		for _, t := range tasks {
			rows = append(rows, []string{
				t.DisplayKey,
				t.StateName,
				string(t.Priority),
				DerefOr(t.AssigneeName, "-"),
				t.Title,
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

// TaskDetailOptions 为 RenderTaskDetail 提供可选的媒体/Markdown 渲染适配回调。
type TaskDetailOptions struct {
	NoImages       bool
	BaseURL        string
	HTTPClient     *http.Client
	BearerToken    string
	ResolveAvatar  func(ctx context.Context, principalID openapi_types.UUID) string
	RenderMarkdown func(ctx context.Context, task *api.TaskDetailResponse) ([]byte, error)
}

// RenderTaskDetail 渲染单个任务的完整详情（table/wide/json/yaml/md）。
func RenderTaskDetail(ctx context.Context, out io.Writer, format output.Format, task *api.TaskDetailResponse, opts TaskDetailOptions) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, task)
	case output.FormatYAML:
		return output.WriteYAML(out, task)
	case output.FormatMD:
		data, err := opts.RenderMarkdown(ctx, task)
		if err != nil {
			return err
		}
		_, err = out.Write(data)
		return err
	default:
		var tokenProvider func(context.Context) string
		if opts.BearerToken != "" {
			tok := opts.BearerToken
			tokenProvider = func(context.Context) string { return tok }
		}
		renderer := media.NewDefaultRendererWithAuth(out, opts.NoImages, opts.BaseURL, opts.HTTPClient, tokenProvider)

		var b strings.Builder
		fmt.Fprintf(&b, "Key:      %s\n", task.DisplayKey)
		fmt.Fprintf(&b, "Title:    %s\n", task.Title)
		fmt.Fprintf(&b, "State:    %s (%s)\n", DerefOr(task.StateName, "-"), OrDash(api.UnionString(task.StateCategory)))
		fmt.Fprintf(&b, "Priority: %s\n", string(task.Priority))
		fmt.Fprintf(&b, "Project:  %s\n", TaskProjectLabel(task))
		if task.ParentTaskId != nil {
			parentLabel := strings.TrimSpace(DerefOr(task.ParentKey, ""))
			if parentLabel == "" {
				parentLabel = task.ParentTaskId.String()
			}
			if task.ParentTitle != nil && strings.TrimSpace(*task.ParentTitle) != "" {
				parentLabel = fmt.Sprintf("%s (%s)", parentLabel, strings.TrimSpace(*task.ParentTitle))
			}
			fmt.Fprintf(&b, "Parent:   %s\n", parentLabel)
		}
		assigneeLabel := DerefOr(task.AssigneeName, "-")
		if renderer.Enabled() && task.AssigneePrincipalId != nil && opts.ResolveAvatar != nil {
			if avatarURL := opts.ResolveAvatar(ctx, *task.AssigneePrincipalId); avatarURL != "" {
				if avatar := renderer.RenderAvatar(ctx, avatarURL, assigneeLabel); avatar != "" {
					assigneeLabel = avatar + " " + assigneeLabel
				}
			}
		}
		fmt.Fprintf(&b, "Assignee: %s\n", assigneeLabel)
		if names := FormatTaskLabelNames(task.Labels); len(names) > 0 {
			fmt.Fprintf(&b, "Labels:   %s\n", strings.Join(names, ", "))
		}
		if format == output.FormatWide {
			fmt.Fprintf(&b, "ID:       %s\n", task.Id.String())
			fmt.Fprintf(&b, "Ready:    %t (blockers: %d)\n", task.IsReady, task.UnresolvedBlockerCount)
			fmt.Fprintf(&b, "Children: %d/%d\n", task.ChildDone, task.ChildTotal)
			if len(task.Aliases) > 0 {
				fmt.Fprintf(&b, "Aliases:  %s\n", strings.Join(task.Aliases, ", "))
			}
			fmt.Fprintf(&b, "Updated:  %s\n", task.UpdatedAt.Format("2006-01-02 15:04:05Z07:00"))
		}

		if task.DescriptionMd != nil && strings.TrimSpace(*task.DescriptionMd) != "" {
			desc := renderer.RenderMarkdown(ctx, strings.TrimSpace(*task.DescriptionMd))
			fmt.Fprintf(&b, "\nDescription:\n%s\n", desc)
		}

		if len(task.Links) > 0 {
			fmt.Fprintf(&b, "\nLinks:\n")
			for _, l := range task.Links {
				label := strings.TrimSpace(l.PerspectiveLabel)
				if label == "" {
					label = string(l.LinkType)
				}
				counterpartKey := strings.TrimSpace(l.CounterpartKey)
				counterpartTitle := strings.TrimSpace(l.CounterpartTitle)
				if counterpartKey == "" {
					if l.SourceTaskId == task.Id {
						counterpartKey = l.TargetKey
						counterpartTitle = l.TargetTitle
					} else {
						counterpartKey = l.SourceKey
						counterpartTitle = l.SourceTitle
					}
				}
				arrow := "->"
				switch l.Direction {
				case api.TaskLinkDirectionInward:
					arrow = "<-"
				case api.TaskLinkDirectionSymmetric:
					arrow = "<->"
				case "":
					if l.SourceTaskId != task.Id {
						arrow = "<-"
					}
				}
				cat := strings.TrimSpace(string(l.CounterpartCategory))
				if cat == "" {
					if l.SourceTaskId == task.Id {
						cat = strings.TrimSpace(string(l.TargetCategory))
					} else {
						cat = strings.TrimSpace(string(l.SourceCategory))
					}
				}
				if cat != "" {
					fmt.Fprintf(&b, "  - %s %s %s [%s] (%s)\n", label, arrow, counterpartKey, cat, counterpartTitle)
				} else {
					fmt.Fprintf(&b, "  - %s %s %s (%s)\n", label, arrow, counterpartKey, counterpartTitle)
				}
			}
		}

		if len(task.Children) > 0 {
			fmt.Fprintf(&b, "\nChildren:\n")
			for _, ch := range task.Children {
				fmt.Fprintf(&b, "  - %s [%s] %s\n", ch.DisplayKey, ch.StateName, ch.Title)
			}
		}

		if len(task.Activities) > 0 {
			var comments []api.TaskActivityResponse
			for _, a := range task.Activities {
				if strings.EqualFold(a.Action, "COMMENTED") {
					comments = append(comments, a)
				}
			}
			if len(comments) > 0 {
				fmt.Fprintf(&b, "\nComments:\n")
				for _, c := range comments {
					ts := c.CreatedAt.Format("2006-01-02 15:04")
					body := ""
					if c.DetailMd != nil {
						body = renderer.RenderMarkdown(ctx, strings.TrimSpace(*c.DetailMd))
					}
					fmt.Fprintf(&b, "  [%s] %s: %s\n", ts, c.ActorName, body)
				}
			}
		}

		_, err := fmt.Fprint(out, b.String())
		return err
	}
}
