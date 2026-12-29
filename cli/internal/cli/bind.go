package cli

import (
	"fmt"
	"sort"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/output"
)

func newBindCmd() *cobra.Command {
	cmd := &cobra.Command{
		Use:   "bind",
		Short: "Manage local directory-to-project bindings (bindings.json)",
	}

	cmd.AddCommand(newBindListCmd())
	cmd.AddCommand(newBindSetCmd())
	cmd.AddCommand(newBindRmCmd())
	return cmd
}

type bindListRow struct {
	Path          string   `json:"path" yaml:"path"`
	Project       string   `json:"project,omitempty" yaml:"project,omitempty"`
	Workspace     string   `json:"workspace,omitempty" yaml:"workspace,omitempty"`
	Profile       string   `json:"profile,omitempty" yaml:"profile,omitempty"`
	RepoAlias     string   `json:"repo_alias,omitempty" yaml:"repo_alias,omitempty"`
	DefaultLabels []string `json:"default_labels,omitempty" yaml:"default_labels,omitempty"`
	ScratchPrefix string   `json:"scratch_prefix,omitempty" yaml:"scratch_prefix,omitempty"`
	Note          string   `json:"note,omitempty" yaml:"note,omitempty"`
	Disabled      bool     `json:"disabled,omitempty" yaml:"disabled,omitempty"`
}

func newBindListCmd() *cobra.Command {
	var outputFormat string

	cmd := &cobra.Command{
		Use:     "list",
		Aliases: []string{"ls"},
		Short:   "List local directory bindings",
		Args:    cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatWide, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}
			dir, err := config.Dir()
			if err != nil {
				return err
			}
			bf, err := config.LoadBindings(dir)
			if err != nil {
				return err
			}

			paths := make([]string, 0, len(bf.Bindings))
			for p := range bf.Bindings {
				paths = append(paths, p)
			}
			sort.Strings(paths)

			items := make([]bindListRow, 0, len(paths))
			for _, p := range paths {
				b := bf.Bindings[p]
				items = append(items, bindListRow{
					Path:          p,
					Project:       b.Project,
					Workspace:     b.Workspace,
					Profile:       b.Profile,
					RepoAlias:     b.RepoAlias,
					DefaultLabels: b.DefaultLabels,
					ScratchPrefix: b.ScratchPrefix,
					Note:          b.Note,
					Disabled:      b.Disabled,
				})
			}

			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				return output.WriteJSON(out, items)
			case output.FormatYAML:
				return output.WriteYAML(out, items)
			case output.FormatWide:
				headers := []string{"PATH", "PROJECT", "LABELS", "SCRATCH_PREFIX", "PROFILE", "WORKSPACE", "DISABLED", "NOTE"}
				rows := make([][]string, 0, len(items))
				for _, it := range items {
					rows = append(rows, []string{
						it.Path,
						orDash(it.Project),
						orDash(strings.Join(it.DefaultLabels, ",")),
						orDash(it.ScratchPrefix),
						orDash(it.Profile),
						orDash(it.Workspace),
						fmt.Sprintf("%t", it.Disabled),
						orDash(it.Note),
					})
				}
				return output.WriteTable(out, headers, rows)
			default:
				headers := []string{"PATH", "PROJECT", "LABELS", "DISABLED"}
				rows := make([][]string, 0, len(items))
				for _, it := range items {
					rows = append(rows, []string{
						it.Path,
						orDash(it.Project),
						orDash(strings.Join(it.DefaultLabels, ",")),
						fmt.Sprintf("%t", it.Disabled),
					})
				}
				return output.WriteTable(out, headers, rows)
			}
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newBindSetCmd() *cobra.Command {
	var (
		bindPath      string
		project       string
		workspace     string
		profile       string
		repoAlias     string
		labels        []string
		scratchPrefix string
		note          string
		disabled      bool
		outputFormat  string
	)

	cmd := &cobra.Command{
		Use:   "set",
		Short: "Create or update a local directory binding",
		Args:  cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}

			var targetPath string
			if strings.TrimSpace(bindPath) != "" {
				targetPath, err = config.NormalizePath(bindPath)
			} else {
				targetPath, err = config.DefaultBindTargetPath("")
			}
			if err != nil {
				return err
			}

			dir, err := config.Dir()
			if err != nil {
				return err
			}

			var saved config.DirBinding
			if err := config.UpdateBindings(dir, func(bf *config.BindingsFile) error {
				entry := bf.Bindings[targetPath]
				if cmd.Flags().Changed("project") {
					entry.Project = strings.TrimSpace(project)
				}
				if cmd.Flags().Changed("workspace") {
					entry.Workspace = strings.TrimSpace(workspace)
				}
				if cmd.Flags().Changed("profile") {
					entry.Profile = strings.TrimSpace(profile)
				}
				if cmd.Flags().Changed("repo-alias") {
					entry.RepoAlias = strings.TrimSpace(repoAlias)
				}
				if cmd.Flags().Changed("label") {
					cleaned := make([]string, 0, len(labels))
					for _, l := range labels {
						if t := strings.TrimSpace(l); t != "" {
							cleaned = append(cleaned, t)
						}
					}
					entry.DefaultLabels = cleaned
				}
				if cmd.Flags().Changed("scratch-prefix") {
					entry.ScratchPrefix = strings.TrimSpace(scratchPrefix)
				}
				if cmd.Flags().Changed("note") {
					entry.Note = strings.TrimSpace(note)
				}
				if cmd.Flags().Changed("disabled") {
					entry.Disabled = disabled
				}
				bf.Bindings[targetPath] = entry
				saved = entry
				return nil
			}); err != nil {
				return err
			}

			row := bindListRow{
				Path:          targetPath,
				Project:       saved.Project,
				Workspace:     saved.Workspace,
				Profile:       saved.Profile,
				RepoAlias:     saved.RepoAlias,
				DefaultLabels: saved.DefaultLabels,
				ScratchPrefix: saved.ScratchPrefix,
				Note:          saved.Note,
				Disabled:      saved.Disabled,
			}

			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				return output.WriteJSON(out, row)
			case output.FormatYAML:
				return output.WriteYAML(out, row)
			default:
				if saved.Disabled {
					_, err = fmt.Fprintf(out, "Disabled binding at %s\n", targetPath)
					return err
				}
				_, err = fmt.Fprintf(out, "Bound %s -> %s\n", targetPath, orDash(saved.Project))
				return err
			}
		},
	}

	cmd.Flags().StringVar(&bindPath, "path", "", "Directory path to bind (defaults to current git root or cwd)")
	cmd.Flags().StringVarP(&project, "project", "p", "", "Target project KeyPrefix, Name, or UUID")
	cmd.Flags().StringVar(&workspace, "workspace", "", "Optional workspace UUID")
	cmd.Flags().StringVar(&profile, "profile", "", "Optional CLI profile name")
	cmd.Flags().StringVar(&repoAlias, "repo-alias", "", "Optional repository alias (supports {repo} template)")
	cmd.Flags().StringSliceVar(&labels, "label", nil, "Default label(s) to inject on create (repeatable, supports {repo})")
	cmd.Flags().StringVar(&scratchPrefix, "scratch-prefix", "", "Optional multi-repo .scratch/ path prefix (supports {repo})")
	cmd.Flags().StringVar(&note, "note", "", "Optional local short note")
	cmd.Flags().BoolVar(&disabled, "disabled", false, "Disable binding inheritance at this directory")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")
	return cmd
}

func newBindRmCmd() *cobra.Command {
	cmd := &cobra.Command{
		Use:     "rm [path]",
		Aliases: []string{"remove", "delete"},
		Short:   "Remove a local directory binding",
		Args:    cobra.MaximumNArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			var (
				targetPath string
				err        error
			)
			if len(args) == 1 && strings.TrimSpace(args[0]) != "" {
				targetPath, err = config.NormalizePath(args[0])
			} else {
				targetPath, err = config.DefaultBindTargetPath("")
			}
			if err != nil {
				return err
			}

			dir, err := config.Dir()
			if err != nil {
				return err
			}

			removed := false
			if err := config.UpdateBindings(dir, func(bf *config.BindingsFile) error {
				if _, ok := bf.Bindings[targetPath]; ok {
					delete(bf.Bindings, targetPath)
					removed = true
				}
				return nil
			}); err != nil {
				return err
			}
			if !removed {
				return fmt.Errorf("未找到路径 %s 的绑定记录", targetPath)
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Removed binding for %s\n", targetPath)
			return err
		},
	}
	return cmd
}
