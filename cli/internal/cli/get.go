package cli

import (
	"context"
	"strings"

	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli/render"
	"noa-atlas/cli/internal/compat"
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
				if err := renderTaskDetail(cmd, client, format, task); err != nil {
					return err
				}
				maybePrintContextHint(cmd, *profileFlag, opts.outputFormat, task.ProjectId.String())
				return nil
			}

			return executeTaskListQuery(cmd, *profileFlag, opts)
		},
	}

	cmd.Flags().StringVarP(&opts.outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml|md")
	cmd.Flags().StringVarP(&opts.project, "project", "p", "", "Filter by project key prefix or ID")
	cmd.Flags().BoolVar(&opts.allProjects, "all-projects", false, "Ignore default/bound project filter and query across all projects")
	cmd.Flags().StringVar(&opts.jql, "jql", "", "Filter using JQL query")
	cmd.Flags().StringArrayVar(&opts.labels, "label", nil, "Filter by label (',' = OR, '+' = AND, e.g. inbox,idea or bug+urgent)")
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
	var (
		outputFormat string
		starredOnly  bool
	)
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
			if starredOnly {
				filtered := make([]api.ProjectResponse, 0, len(projects))
				for _, p := range projects {
					if p.IsStarred != nil && *p.IsStarred {
						filtered = append(filtered, p)
					}
				}
				projects = filtered
			}
			return render.RenderProjects(cmd.OutOrStdout(), format, projects)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	cmd.Flags().BoolVar(&starredOnly, "starred", false, "Only show starred projects")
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
			return render.RenderCycles(cmd.OutOrStdout(), format, cycles)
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
			return render.RenderViews(cmd.OutOrStdout(), format, views)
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
			return render.RenderWorkflows(cmd.OutOrStdout(), format, workflows)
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
			return render.RenderLinkTypes(cmd.OutOrStdout(), format, items)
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
			if err := renderTaskDetail(cmd, client, format, task); err != nil {
				return err
			}
			maybePrintContextHint(cmd, *profileFlag, outputFormat, task.ProjectId.String())
			return nil
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml|md")
	return cmd
}

func renderTaskDetail(cmd *cobra.Command, client *api.AtlasClient, format output.Format, task *api.TaskDetailResponse) error {
	noImages, _ := cmd.Flags().GetBool("no-images")
	return render.RenderTaskDetail(cmd.Context(), cmd.OutOrStdout(), format, task, render.TaskDetailOptions{
		NoImages:    noImages,
		BaseURL:     client.BaseURL(),
		HTTPClient:  client.HTTPClient(),
		BearerToken: client.BearerToken(),
		ResolveAvatar: func(ctx context.Context, principalID openapi_types.UUID) string {
			principals, err := client.ListPrincipals(ctx)
			if err != nil {
				return ""
			}
			for _, p := range principals {
				if p.Id == principalID && p.AvatarUrl != nil && strings.TrimSpace(*p.AvatarUrl) != "" {
					return *p.AvatarUrl
				}
			}
			return ""
		},
		RenderMarkdown: func(ctx context.Context, t *api.TaskDetailResponse) ([]byte, error) {
			return renderTaskDetailMarkdown(ctx, client, t)
		},
	})
}

func projectPrefix(p api.ProjectResponse) string { return render.ProjectPrefix(p) }
func derefOr(p *string, fallback string) string  { return render.DerefOr(p, fallback) }
func orDash(s string) string                     { return render.OrDash(s) }
