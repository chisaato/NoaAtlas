package cli

import (
	"context"
	"fmt"
	"strconv"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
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
	return getCmd
}

func newGetTasksCmd(profileFlag *string) *cobra.Command {
	var (
		outputFormat string
		project      string
		jql          string
		category     string
		readyOnly    bool
		cycle        string
		keyword      string
	)

	cmd := &cobra.Command{
		Use:     "tasks [KEY]",
		Aliases: []string{"t", "task"},
		Short:   "List tasks or show a single task by key",
		Args:    cobra.MaximumNArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(*profileFlag)
			if err != nil {
				return err
			}

			if len(args) == 1 {
				task, err := client.GetTask(cmd.Context(), args[0])
				if err != nil {
					return err
				}
				return renderTaskDetail(cmd, client, format, task)
			}

			params := &api.ListTasksParams{}
			if p := strings.TrimSpace(project); p != "" {
				if id, err := uuid.Parse(p); err == nil {
					params.ProjectId = (*openapi_types.UUID)(&id)
				} else {
					upper := strings.ToUpper(p)
					params.ProjectKey = &upper
				}
			}
			if j := strings.TrimSpace(jql); j != "" {
				params.Jql = &j
			}
			if c := strings.TrimSpace(category); c != "" {
				cat, err := normalizeCategory(c)
				if err != nil {
					return err
				}
				sc := api.StateCategory(cat)
				params.Category = &sc
			}
			if readyOnly {
				v := true
				params.ReadyOnly = &v
			}
			if cyc := strings.TrimSpace(cycle); cyc != "" {
				cycleID, err := resolveCycleID(cmd.Context(), client, cyc)
				if err != nil {
					return err
				}
				params.CycleId = &cycleID
			}
			if q := strings.TrimSpace(keyword); q != "" {
				params.Q = &q
			}

			tasks, err := client.ListTasks(cmd.Context(), params)
			if err != nil {
				return err
			}
			return renderTasks(cmd, format, tasks)
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml|md")
	cmd.Flags().StringVarP(&project, "project", "p", "", "Filter by project key prefix or ID")
	cmd.Flags().StringVar(&jql, "jql", "", "Filter using JQL query")
	cmd.Flags().StringVar(&category, "category", "", "Filter by state category: Open|Active|Closed")
	cmd.Flags().BoolVar(&readyOnly, "ready", false, "Show only tasks with no unresolved blockers")
	cmd.Flags().StringVar(&cycle, "cycle", "", "Filter by cycle name or ID")
	cmd.Flags().StringVarP(&keyword, "query", "q", "", "Filter by keyword")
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
			client, err := resolveClient(*profileFlag)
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
			client, err := resolveClient(*profileFlag)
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
			client, err := resolveClient(*profileFlag)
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
			client, err := resolveClient(*profileFlag)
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
			client, err := resolveClient(*profileFlag)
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
			client, err := resolveClient(*profileFlag)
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

func renderTasks(cmd *cobra.Command, format output.Format, tasks []api.TaskListItemResponse) error {
	out := cmd.OutOrStdout()
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, tasks)
	case output.FormatYAML:
		return output.WriteYAML(out, tasks)
	case output.FormatMD:
		data, err := renderTaskListMarkdown(tasks)
		if err != nil {
			return err
		}
		_, err = out.Write(data)
		return err
	case output.FormatWide:
		headers := []string{"KEY", "STATE", "CATEGORY", "PRIORITY", "ASSIGNEE", "PROJECT", "READY", "TITLE"}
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
			rows = append(rows, []string{
				t.DisplayKey,
				t.StateName,
				string(t.StateCategory),
				string(t.Priority),
				assignee,
				proj,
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
				fmt.Fprintf(&b, "  - %s %s -> %s (%s)\n", l.SourceKey, l.LinkType, l.TargetKey, l.TargetTitle)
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
