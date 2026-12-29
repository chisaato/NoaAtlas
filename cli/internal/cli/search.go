package cli

import (
	"fmt"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/output"
)

func newSearchCmd(profileFlag *string) *cobra.Command {
	var opts taskQueryOptions

	cmd := &cobra.Command{
		Use:     "search [keywords...]",
		Aliases: []string{"find"},
		Short:   "Search tasks by multi-word keywords (matches title, key, description, and comments)",
		RunE: func(cmd *cobra.Command, args []string) error {
			posQuery := strings.TrimSpace(strings.Join(args, " "))
			flagQuery := strings.TrimSpace(opts.keyword)
			if posQuery != "" && flagQuery != "" {
				return fmt.Errorf("请勿同时通过位置参数和 -q/--query 指定搜索关键词")
			}
			if posQuery != "" {
				opts.keyword = posQuery
			}
			if strings.TrimSpace(opts.keyword) == "" {
				return fmt.Errorf("请提供搜索关键词（位置参数或 -q/--query）")
			}

			return executeTaskListQuery(cmd, *profileFlag, opts)
		},
	}

	cmd.Flags().StringVarP(&opts.outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml|md")
	cmd.Flags().StringVarP(&opts.project, "project", "p", "", "Filter by project key prefix or ID")
	cmd.Flags().BoolVar(&opts.allProjects, "all-projects", false, "Ignore default/bound project filter and search across all projects")
	cmd.Flags().StringVar(&opts.jql, "jql", "", "Filter using JQL query")
	cmd.Flags().BoolVar(&opts.readyOnly, "ready", false, "Show only tasks with no unresolved blockers")
	cmd.Flags().StringVar(&opts.category, "category", "", "Filter by state category: Open|Active|Closed")
	cmd.Flags().StringArrayVar(&opts.labels, "label", nil, "Filter by label (',' = OR, '+' = AND, e.g. inbox,idea or bug+urgent)")
	cmd.Flags().StringVar(&opts.cycle, "cycle", "", "Filter by cycle name or ID")
	cmd.Flags().StringVarP(&opts.keyword, "query", "q", "", "Search keywords (alternative to positional arguments)")
	cmd.Flags().IntVar(&opts.limit, "limit", 0, "Maximum number of tasks per page (or total cap with --all; 0 = server default)")
	cmd.Flags().StringVar(&opts.cursor, "cursor", "", "Pagination cursor token from a previous page")
	cmd.Flags().BoolVar(&opts.all, "all", false, "Automatically fetch all matching pages")
	cmd.Flags().StringVar(&opts.fields, "fields", "", "Comma-separated whitelist of fields to include in output")
	return cmd
}
