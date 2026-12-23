package cli

import (
	"fmt"
	"os"
	"strconv"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/output"
)

// 构建时可通过 -ldflags 注入版本信息。
var (
	Version = "dev"
	Commit  = "unknown"
)

// NewRootCmd 构造 atlas CLI 根命令树。
func NewRootCmd() *cobra.Command {
	rootCmd := &cobra.Command{
		Use:   "atlas",
		Short: "NoaAtlas command-line interface",
	}

	rootCmd.AddCommand(newVersionCmd())
	rootCmd.AddCommand(newGetCmd())

	return rootCmd
}

func newVersionCmd() *cobra.Command {
	return &cobra.Command{
		Use:   "version",
		Short: "Print atlas CLI version information",
		RunE: func(cmd *cobra.Command, _ []string) error {
			_, err := fmt.Fprintf(cmd.OutOrStdout(), "atlas %s (%s)\n", Version, Commit)
			return err
		},
	}
}

func newGetCmd() *cobra.Command {
	getCmd := &cobra.Command{
		Use:   "get",
		Short: "Display one or many resources",
	}

	var outputFormat string
	projectsCmd := &cobra.Command{
		Use:     "projects",
		Aliases: []string{"p", "project"},
		Short:   "List accessible projects",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}

			baseURL := strings.TrimSpace(os.Getenv("ATLAS_API_URL"))
			if baseURL == "" {
				return fmt.Errorf("未指定 API 服务地址，请设置 ATLAS_API_URL 环境变量")
			}
			token := strings.TrimSpace(os.Getenv("ATLAS_TOKEN"))

			client, err := api.NewAtlasClient(baseURL, token, nil)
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
	projectsCmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")

	getCmd.AddCommand(projectsCmd)
	return getCmd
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

func projectPrefix(p api.ProjectResponse) string {
	if p.EffectivePrefix != nil && *p.EffectivePrefix != "" {
		return *p.EffectivePrefix
	}
	if p.KeyPrefix != nil && *p.KeyPrefix != "" {
		return *p.KeyPrefix
	}
	return "-"
}
