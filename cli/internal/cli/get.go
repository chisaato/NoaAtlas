package cli

import (
	"context"
	"fmt"
	"io"
	"strconv"
	"strings"
	"time"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/compat"
	"noa-atlas/cli/internal/media"
	"noa-atlas/cli/internal/output"
)

func newGetCmd(profileFlag *string) *cobra.Command {
	getCmd := &cobra.Command{
		Use:   "get",
		Short: "Display one or many resources",
	}

	getCmd.AddCommand(newGetTasksCmd(profileFlag))
	getCmd.AddCommand(newGetProjectsCmd(profileFlag))
	getCmd.AddCommand(newGetCyclesCmd(profileFlag))
	getCmd.AddCommand(newGetViewsCmd(profileFlag))
	getCmd.AddCommand(newGetWorkflowsCmd(profileFlag))
	getCmd.AddCommand(newGetLinkTypesCmd(profileFlag))
	return getCmd
}

type taskQueryOptions struct {
	outputFormat string
	project      string
	jql          string
	category     string
	readyOnly    bool
	cycle        string
	keyword      string
	limit        int
	cursor       string
	all          bool
	fields       string
}

type taskListPageOutput[T any] struct {
	Items      []T     `json:"items" yaml:"items"`
	NextCursor *string `json:"nextCursor" yaml:"nextCursor"`
	HasMore    bool    `json:"hasMore" yaml:"hasMore"`
	TotalCount *int32  `json:"totalCount,omitempty" yaml:"totalCount,omitempty"`
}

type taskFieldSpec struct {
	name        string
	header      string
	description string
	jsonValue   func(api.TaskListItemResponse) any
	tableValue  func(api.TaskListItemResponse) string
}

var taskFieldSpecs = []taskFieldSpec{
	{
		name:        "id",
		header:      "ID",
		description: "Task UUID",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.Id.String() },
		tableValue:  func(t api.TaskListItemResponse) string { return t.Id.String() },
	},
	{
		name:        "key",
		header:      "KEY",
		description: "Display key (e.g. PROJ-12 or #42)",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.DisplayKey },
		tableValue:  func(t api.TaskListItemResponse) string { return t.DisplayKey },
	},
	{
		name:        "number",
		header:      "NUMBER",
		description: "Global numeric task number",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.Number },
		tableValue:  func(t api.TaskListItemResponse) string { return strconv.FormatInt(t.Number, 10) },
	},
	{
		name:        "title",
		header:      "TITLE",
		description: "Task title",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.Title },
		tableValue:  func(t api.TaskListItemResponse) string { return t.Title },
	},
	{
		name:        "state",
		header:      "STATE",
		description: "Workflow state name",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.StateName },
		tableValue:  func(t api.TaskListItemResponse) string { return t.StateName },
	},
	{
		name:        "category",
		header:      "CATEGORY",
		description: "State category (Open|Active|Closed)",
		jsonValue:   func(t api.TaskListItemResponse) any { return string(t.StateCategory) },
		tableValue:  func(t api.TaskListItemResponse) string { return string(t.StateCategory) },
	},
	{
		name:        "priority",
		header:      "PRIORITY",
		description: "Task priority",
		jsonValue:   func(t api.TaskListItemResponse) any { return string(t.Priority) },
		tableValue:  func(t api.TaskListItemResponse) string { return string(t.Priority) },
	},
	{
		name:        "assignee",
		header:      "ASSIGNEE",
		description: "Assignee display name",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.AssigneeName },
		tableValue:  func(t api.TaskListItemResponse) string { return derefOr(t.AssigneeName, "-") },
	},
	{
		name:        "project",
		header:      "PROJECT",
		description: "Project prefix or name",
		jsonValue:   func(t api.TaskListItemResponse) any { return taskListItemProject(t) },
		tableValue:  func(t api.TaskListItemResponse) string { return taskListItemProject(t) },
	},
	{
		name:        "cycle",
		header:      "CYCLE",
		description: "Associated cycle IDs",
		jsonValue: func(t api.TaskListItemResponse) any {
			ids := make([]string, 0, len(t.CycleIds))
			for _, id := range t.CycleIds {
				ids = append(ids, id.String())
			}
			return ids
		},
		tableValue: func(t api.TaskListItemResponse) string {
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
		name:        "resolution",
		header:      "RESOLUTION",
		description: "Task resolution",
		jsonValue:   func(t api.TaskListItemResponse) any { return string(t.Resolution) },
		tableValue:  func(t api.TaskListItemResponse) string { return string(t.Resolution) },
	},
	{
		name:        "ready",
		header:      "READY",
		description: "Whether the task has no unresolved blockers",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.IsReady },
		tableValue: func(t api.TaskListItemResponse) string {
			if t.IsReady {
				return "yes"
			}
			return "no"
		},
	},
	{
		name:        "blockers",
		header:      "BLOCKERS",
		description: "Unresolved blocker count",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.UnresolvedBlockerCount },
		tableValue:  func(t api.TaskListItemResponse) string { return strconv.Itoa(int(t.UnresolvedBlockerCount)) },
	},
	{
		name:        "parent",
		header:      "PARENT",
		description: "Parent task key or ID",
		jsonValue: func(t api.TaskListItemResponse) any {
			if t.ParentKey != nil && strings.TrimSpace(*t.ParentKey) != "" {
				return strings.TrimSpace(*t.ParentKey)
			}
			if t.ParentTaskId != nil {
				return t.ParentTaskId.String()
			}
			return nil
		},
		tableValue: func(t api.TaskListItemResponse) string {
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
		name:        "children",
		header:      "CHILDREN",
		description: "Child task progress (done/total)",
		jsonValue: func(t api.TaskListItemResponse) any {
			return map[string]int32{
				"done":  t.ChildDone,
				"total": t.ChildTotal,
			}
		},
		tableValue: func(t api.TaskListItemResponse) string {
			return fmt.Sprintf("%d/%d", t.ChildDone, t.ChildTotal)
		},
	},
	{
		name:        "created",
		header:      "CREATED",
		description: "Creation timestamp",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.CreatedAt.Format(time.RFC3339) },
		tableValue:  func(t api.TaskListItemResponse) string { return t.CreatedAt.Format("2006-01-02 15:04") },
	},
	{
		name:        "updated",
		header:      "UPDATED",
		description: "Last update timestamp",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.UpdatedAt.Format(time.RFC3339) },
		tableValue:  func(t api.TaskListItemResponse) string { return t.UpdatedAt.Format("2006-01-02 15:04") },
	},
	{
		name:        "closed",
		header:      "CLOSED",
		description: "Close timestamp",
		jsonValue: func(t api.TaskListItemResponse) any {
			if t.ClosedAt == nil {
				return nil
			}
			return t.ClosedAt.Format(time.RFC3339)
		},
		tableValue: func(t api.TaskListItemResponse) string {
			if t.ClosedAt == nil {
				return "-"
			}
			return t.ClosedAt.Format("2006-01-02 15:04")
		},
	},
	{
		name:        "labels",
		header:      "LABELS",
		description: "Attached task labels",
		jsonValue: func(t api.TaskListItemResponse) any {
			return formatTaskLabelNames(t.Labels)
		},
		tableValue: func(t api.TaskListItemResponse) string {
			names := formatTaskLabelNames(t.Labels)
			if len(names) == 0 {
				return "-"
			}
			return strings.Join(names, ",")
		},
	},
	{
		name:        "body",
		header:      "BODY",
		description: "Markdown description body",
		jsonValue:   func(t api.TaskListItemResponse) any { return t.DescriptionMd },
		tableValue: func(t api.TaskListItemResponse) string {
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

func validTaskFieldNames() []string {
	names := make([]string, 0, len(taskFieldSpecs))
	for _, s := range taskFieldSpecs {
		names = append(names, s.name)
	}
	return names
}

func parseTaskFields(raw string) ([]taskFieldSpec, error) {
	trimmed := strings.TrimSpace(raw)
	if trimmed == "" {
		return nil, nil
	}

	lookup := make(map[string]taskFieldSpec, len(taskFieldSpecs))
	for _, s := range taskFieldSpecs {
		lookup[s.name] = s
	}

	parts := strings.Split(trimmed, ",")
	selected := make([]taskFieldSpec, 0, len(parts))
	seen := make(map[string]struct{}, len(parts))
	for _, p := range parts {
		name := strings.ToLower(strings.TrimSpace(p))
		if name == "" {
			continue
		}
		spec, ok := lookup[name]
		if !ok {
			return nil, fmt.Errorf("未知的 --fields 字段 %q（可选: %s）", strings.TrimSpace(p), strings.Join(validTaskFieldNames(), ", "))
		}
		if _, dup := seen[spec.name]; dup {
			continue
		}
		seen[spec.name] = struct{}{}
		selected = append(selected, spec)
	}
	if len(selected) == 0 {
		return nil, fmt.Errorf("--fields 不能为空（可选: %s）", strings.Join(validTaskFieldNames(), ", "))
	}
	return selected, nil
}

func executeTaskListQuery(cmd *cobra.Command, profileFlag string, opts taskQueryOptions) error {
	format, err := output.ParseFormat(opts.outputFormat)
	if err != nil {
		return err
	}
	if opts.limit < 0 {
		return fmt.Errorf("--limit 不能为负数（当前: %d）", opts.limit)
	}
	cursor := strings.TrimSpace(opts.cursor)
	if opts.all && cursor != "" {
		return fmt.Errorf("--all 与 --cursor 不能同时使用")
	}
	selectedFields, err := parseTaskFields(opts.fields)
	if err != nil {
		return err
	}

	client, err := resolveClient(cmd, profileFlag)
	if err != nil {
		return err
	}

	params := &api.ListTasksParams{}
	if p := strings.TrimSpace(opts.project); p != "" {
		if id, err := uuid.Parse(p); err == nil {
			params.ProjectId = (*openapi_types.UUID)(&id)
		} else {
			upper := strings.ToUpper(p)
			params.ProjectKey = &upper
		}
	}
	if j := strings.TrimSpace(opts.jql); j != "" {
		params.Jql = &j
	}
	if c := strings.TrimSpace(opts.category); c != "" {
		cat, err := normalizeCategory(c)
		if err != nil {
			return err
		}
		sc := api.StateCategory(cat)
		params.Category = &sc
	}
	if opts.readyOnly {
		v := true
		params.ReadyOnly = &v
	}
	if cyc := strings.TrimSpace(opts.cycle); cyc != "" {
		cycleID, err := resolveCycleID(cmd.Context(), client, cyc)
		if err != nil {
			return err
		}
		params.CycleId = &cycleID
	}
	if q := strings.TrimSpace(opts.keyword); q != "" {
		params.Q = &q
	}
	if cursor != "" {
		params.Cursor = &cursor
	}

	var page *api.TaskListPageResponse
	if opts.all {
		allTasks, err := client.ListAllTasks(cmd.Context(), params)
		if err != nil {
			return err
		}
		if opts.limit > 0 && len(allTasks) > opts.limit {
			allTasks = allTasks[:opts.limit]
		}
		page = &api.TaskListPageResponse{
			Items:      allTasks,
			HasMore:    false,
			NextCursor: nil,
		}
	} else {
		if opts.limit > 0 {
			l := int32(opts.limit)
			params.Limit = &l
		}
		page, err = client.ListTasksPage(cmd.Context(), params)
		if err != nil {
			return err
		}
		if opts.limit > 0 && len(page.Items) > opts.limit {
			page.Items = page.Items[:opts.limit]
		}
	}

	if len(selectedFields) > 0 {
		if err := renderProjectedTasks(cmd, format, page, selectedFields); err != nil {
			return err
		}
	} else {
		if err := renderTasks(cmd, format, page); err != nil {
			return err
		}
	}

	if format != output.FormatJSON && format != output.FormatYAML {
		writeTaskPaginationNotice(cmd.ErrOrStderr(), page)
	}
	return nil
}

func writeTaskPaginationNotice(errOut io.Writer, page *api.TaskListPageResponse) {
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

func renderProjectedTasks(cmd *cobra.Command, format output.Format, page *api.TaskListPageResponse, fields []taskFieldSpec) error {
	out := cmd.OutOrStdout()
	tasks := page.Items
	switch format {
	case output.FormatJSON, output.FormatYAML:
		projected := make([]map[string]any, 0, len(tasks))
		for _, t := range tasks {
			item := make(map[string]any, len(fields))
			for _, f := range fields {
				item[f.name] = f.jsonValue(t)
			}
			projected = append(projected, item)
		}
		envelope := taskListPageOutput[map[string]any]{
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
			headers = append(headers, f.header)
			seps = append(seps, "---")
		}
		fmt.Fprintf(&b, "| %s |\n", strings.Join(headers, " | "))
		fmt.Fprintf(&b, "| %s |\n", strings.Join(seps, " | "))
		for _, t := range tasks {
			vals := make([]string, 0, len(fields))
			for _, f := range fields {
				vals = append(vals, strings.ReplaceAll(f.tableValue(t), "|", "\\|"))
			}
			fmt.Fprintf(&b, "| %s |\n", strings.Join(vals, " | "))
		}
		_, err := fmt.Fprint(out, b.String())
		return err
	default:
		headers := make([]string, 0, len(fields))
		for _, f := range fields {
			headers = append(headers, f.header)
		}
		rows := make([][]string, 0, len(tasks))
		for _, t := range tasks {
			row := make([]string, 0, len(fields))
			for _, f := range fields {
				row = append(row, f.tableValue(t))
			}
			rows = append(rows, row)
		}
		return output.WriteTable(out, headers, rows)
	}
}

func newGetTasksCmd(profileFlag *string) *cobra.Command {
	var opts taskQueryOptions

	cmd := &cobra.Command{
		Use:     "tasks [KEY]",
		Aliases: []string{"t", "task"},
		Short:   "List tasks or show a single task by key",
		Args:    cobra.MaximumNArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			if len(args) == 1 {
				format, err := output.ParseFormat(opts.outputFormat)
				if err != nil {
					return err
				}
				client, err := resolveClient(cmd, *profileFlag)
				if err != nil {
					return err
				}
				task, err := client.GetTask(cmd.Context(), args[0])
				if err != nil {
					return err
				}
				return renderTaskDetail(cmd, client, format, task)
			}

			return executeTaskListQuery(cmd, *profileFlag, opts)
		},
	}

	cmd.Flags().StringVarP(&opts.outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml|md")
	cmd.Flags().StringVarP(&opts.project, "project", "p", "", "Filter by project key prefix or ID")
	cmd.Flags().StringVar(&opts.jql, "jql", "", "Filter using JQL query")
	cmd.Flags().StringVar(&opts.category, "category", "", "Filter by state category: Open|Active|Closed")
	cmd.Flags().BoolVar(&opts.readyOnly, "ready", false, "Show only tasks with no unresolved blockers")
	cmd.Flags().StringVar(&opts.cycle, "cycle", "", "Filter by cycle name or ID")
	cmd.Flags().StringVarP(&opts.keyword, "query", "q", "", "Filter by keyword")
	cmd.Flags().IntVar(&opts.limit, "limit", 0, "Maximum number of tasks per page (or total cap with --all; 0 = server default)")
	cmd.Flags().StringVar(&opts.cursor, "cursor", "", "Pagination cursor token from a previous page")
	cmd.Flags().BoolVar(&opts.all, "all", false, "Automatically fetch all matching pages")
	cmd.Flags().StringVar(&opts.fields, "fields", "", "Comma-separated whitelist of fields to include in output")
	return cmd
}

func newGetProjectsCmd(profileFlag *string) *cobra.Command {
	var outputFormat string
	cmd := &cobra.Command{
		Use:     "projects",
		Aliases: []string{"p", "project"},
		Short:   "List accessible projects",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			projects, err := client.ListProjects(cmd.Context())
			if err != nil {
				return err
			}
			return renderProjects(cmd, format, projects)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newGetCyclesCmd(profileFlag *string) *cobra.Command {
	var outputFormat string
	cmd := &cobra.Command{
		Use:     "cycles",
		Aliases: []string{"c", "cycle"},
		Short:   "List cycles",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			cycles, err := client.ListCycles(cmd.Context())
			if err != nil {
				return err
			}
			return renderCycles(cmd, format, cycles)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newGetViewsCmd(profileFlag *string) *cobra.Command {
	var outputFormat string
	cmd := &cobra.Command{
		Use:     "views",
		Aliases: []string{"v", "view"},
		Short:   "List saved views",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			views, err := client.ListViews(cmd.Context())
			if err != nil {
				return err
			}
			return renderViews(cmd, format, views)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newGetWorkflowsCmd(profileFlag *string) *cobra.Command {
	var outputFormat string
	cmd := &cobra.Command{
		Use:     "workflows",
		Aliases: []string{"wf", "workflow"},
		Short:   "List workflow definitions",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			workflows, err := client.ListWorkflows(cmd.Context())
			if err != nil {
				return err
			}
			return renderWorkflows(cmd, format, workflows)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newGetLinkTypesCmd(profileFlag *string) *cobra.Command {
	var (
		outputFormat    string
		includeDisabled bool
	)
	cmd := &cobra.Command{
		Use:     "link-types",
		Aliases: []string{"linktype", "linktypes", "lt"},
		Short:   "List task link type definitions",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			if err := requireCapability(cmd, *profileFlag, client, compat.Requirement{
				Capability:    compat.CapLinksExtensible,
				MinAPIVersion: 2,
				Policy:        compat.PolicyHardError,
				Command:       "atlas get link-types",
			}); err != nil {
				return err
			}
			items, err := client.ListLinkTypes(cmd.Context(), includeDisabled)
			if err != nil {
				return err
			}
			return renderLinkTypes(cmd, format, items)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	cmd.Flags().BoolVar(&includeDisabled, "include-disabled", false, "Include disabled link types")
	return cmd
}

func newDescribeCmd(profileFlag *string) *cobra.Command {
	describeCmd := &cobra.Command{
		Use:   "describe",
		Short: "Show details of a specific resource",
	}

	var outputFormat string
	taskCmd := &cobra.Command{
		Use:     "task <KEY>",
		Aliases: []string{"t", "tasks"},
		Short:   "Show full details of a task",
		Args:    cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			task, err := client.GetTask(cmd.Context(), args[0])
			if err != nil {
				return err
			}
			return renderTaskDetail(cmd, client, format, task)
		},
	}
	taskCmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml|md")
	describeCmd.AddCommand(taskCmd)
	return describeCmd
}

func newViewCmd(profileFlag *string) *cobra.Command {
	var outputFormat string
	cmd := &cobra.Command{
		Use:   "view <KEY>",
		Short: "Show full details of a task",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			task, err := client.GetTask(cmd.Context(), args[0])
			if err != nil {
				return err
			}
			return renderTaskDetail(cmd, client, format, task)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml|md")
	return cmd
}

func renderTasks(cmd *cobra.Command, format output.Format, page *api.TaskListPageResponse) error {
	out := cmd.OutOrStdout()
	tasks := page.Items
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, taskListPageOutput[api.TaskListItemResponse]{
			Items:      tasks,
			NextCursor: page.NextCursor,
			HasMore:    page.HasMore,
			TotalCount: page.TotalCount,
		})
	case output.FormatYAML:
		return output.WriteYAML(out, taskListPageOutput[api.TaskListItemResponse]{
			Items:      tasks,
			NextCursor: page.NextCursor,
			HasMore:    page.HasMore,
			TotalCount: page.TotalCount,
		})
	case output.FormatMD:
		data, err := renderTaskListMarkdown(tasks)
		if err != nil {
			return err
		}
		_, err = out.Write(data)
		return err
	case output.FormatWide:
		headers := []string{"KEY", "STATE", "CATEGORY", "PRIORITY", "ASSIGNEE", "PROJECT", "LABELS", "READY", "TITLE"}
		rows := make([][]string, 0, len(tasks))
		for _, t := range tasks {
			assignee := derefOr(t.AssigneeName, "-")
			ready := "no"
			if t.IsReady {
				ready = "yes"
			}
			proj := t.ProjectName
			if t.ProjectPrefix != nil && *t.ProjectPrefix != "" {
				proj = *t.ProjectPrefix
			}
			labelStr := "-"
			if names := formatTaskLabelNames(t.Labels); len(names) > 0 {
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
				derefOr(t.AssigneeName, "-"),
				t.Title,
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

func renderTaskDetail(cmd *cobra.Command, client *api.AtlasClient, format output.Format, task *api.TaskDetailResponse) error {
	out := cmd.OutOrStdout()
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, task)
	case output.FormatYAML:
		return output.WriteYAML(out, task)
	case output.FormatMD:
		data, err := renderTaskDetailMarkdown(cmd.Context(), client, task)
		if err != nil {
			return err
		}
		_, err = out.Write(data)
		return err
	default:
		noImages, _ := cmd.Flags().GetBool("no-images")
		var tokenProvider func(context.Context) string
		if tok := client.BearerToken(); tok != "" {
			tokenProvider = func(context.Context) string { return tok }
		}
		renderer := media.NewDefaultRendererWithAuth(out, noImages, client.BaseURL(), client.HTTPClient(), tokenProvider)
		ctx := cmd.Context()

		var b strings.Builder
		fmt.Fprintf(&b, "Key:      %s\n", task.DisplayKey)
		fmt.Fprintf(&b, "Title:    %s\n", task.Title)
		fmt.Fprintf(&b, "State:    %s (%s)\n", derefOr(task.StateName, "-"), orDash(api.UnionString(task.StateCategory)))
		fmt.Fprintf(&b, "Priority: %s\n", string(task.Priority))
		fmt.Fprintf(&b, "Project:  %s\n", taskProjectLabel(task))
		if task.ParentTaskId != nil {
			parentLabel := strings.TrimSpace(derefOr(task.ParentKey, ""))
			if parentLabel == "" {
				parentLabel = task.ParentTaskId.String()
			}
			if task.ParentTitle != nil && strings.TrimSpace(*task.ParentTitle) != "" {
				parentLabel = fmt.Sprintf("%s (%s)", parentLabel, strings.TrimSpace(*task.ParentTitle))
			}
			fmt.Fprintf(&b, "Parent:   %s\n", parentLabel)
		}
		assigneeLabel := derefOr(task.AssigneeName, "-")
		if renderer.Enabled() && task.AssigneePrincipalId != nil {
			if principals, err := client.ListPrincipals(ctx); err == nil {
				for _, p := range principals {
					if p.Id == *task.AssigneePrincipalId && p.AvatarUrl != nil && strings.TrimSpace(*p.AvatarUrl) != "" {
						avatar := renderer.RenderAvatar(ctx, *p.AvatarUrl, assigneeLabel)
						if avatar != "" {
							assigneeLabel = avatar + " " + assigneeLabel
						}
						break
					}
				}
			}
		}
		fmt.Fprintf(&b, "Assignee: %s\n", assigneeLabel)
		if names := formatTaskLabelNames(task.Labels); len(names) > 0 {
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
			comments := extractComments(task.Activities)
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

func renderProjects(cmd *cobra.Command, format output.Format, projects []api.ProjectResponse) error {
	out := cmd.OutOrStdout()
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
				projectPrefix(p),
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
				projectPrefix(p),
				p.Name,
				string(p.Visibility),
				strconv.Itoa(int(p.TaskCount)),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

func renderCycles(cmd *cobra.Command, format output.Format, cycles []api.CycleResponse) error {
	out := cmd.OutOrStdout()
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
				derefOr(c.Goal, "-"),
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

func renderViews(cmd *cobra.Command, format output.Format, views []api.SavedViewResponse) error {
	out := cmd.OutOrStdout()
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
				orDash(v.Jql),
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
				orDash(v.Jql),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

func renderWorkflows(cmd *cobra.Command, format output.Format, workflows []api.WorkflowResponse) error {
	out := cmd.OutOrStdout()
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

func renderLinkTypes(cmd *cobra.Command, format output.Format, items []api.TaskLinkTypeResponse) error {
	out := cmd.OutOrStdout()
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

func projectPrefix(p api.ProjectResponse) string {
	if p.EffectivePrefix != nil && *p.EffectivePrefix != "" {
		return *p.EffectivePrefix
	}
	if p.KeyPrefix != nil && *p.KeyPrefix != "" {
		return *p.KeyPrefix
	}
	return "-"
}

func taskProjectLabel(t *api.TaskDetailResponse) string {
	if t.ProjectPrefix != nil && *t.ProjectPrefix != "" {
		if t.ProjectName != nil && *t.ProjectName != "" {
			return fmt.Sprintf("%s (%s)", *t.ProjectPrefix, *t.ProjectName)
		}
		return *t.ProjectPrefix
	}
	return derefOr(t.ProjectName, "-")
}

func derefOr(p *string, fallback string) string {
	if p == nil || strings.TrimSpace(*p) == "" {
		return fallback
	}
	return *p
}

func orDash(s string) string {
	if strings.TrimSpace(s) == "" {
		return "-"
	}
	return s
}
