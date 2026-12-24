package cli

import (
	"fmt"
	"strconv"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/output"
)

func newWorkspaceCmd(profileFlag *string) *cobra.Command {
	wsCmd := &cobra.Command{
		Use:     "workspace",
		Aliases: []string{"ws"},
		Short:   "Manage workspaces and default workspace context",
	}

	wsCmd.AddCommand(newWorkspaceListCmd(profileFlag))
	wsCmd.AddCommand(newWorkspaceUseCmd(profileFlag))
	wsCmd.AddCommand(newWorkspaceCreateCmd(profileFlag))
	return wsCmd
}

func newWorkspaceListCmd(profileFlag *string) *cobra.Command {
	var (
		outputFormat string
		jsonFlag     bool
	)

	cmd := &cobra.Command{
		Use:     "list",
		Aliases: []string{"ls"},
		Short:   "List accessible workspaces",
		Args:    cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := resolveWorkspaceOutputFormat(outputFormat, jsonFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			workspaces, err := client.ListWorkspaces(cmd.Context())
			if err != nil {
				return err
			}
			return renderWorkspaces(cmd, format, workspaces)
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	cmd.Flags().BoolVar(&jsonFlag, "json", false, "Output result as JSON (shorthand for -o json)")
	return cmd
}

func newWorkspaceUseCmd(profileFlag *string) *cobra.Command {
	var (
		outputFormat string
		jsonFlag     bool
	)

	cmd := &cobra.Command{
		Use:   "use <id-or-slug>",
		Short: "Set the default workspace for the active CLI profile",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			target := strings.TrimSpace(args[0])
			if target == "" {
				return fmt.Errorf("工作区 ID 或 slug 不能为空")
			}

			format, err := resolveWorkspaceOutputFormat(outputFormat, jsonFlag)
			if err != nil {
				return err
			}

			eff, err := config.ResolveEffectiveWithWorkspace(*profileFlag, workspaceFlagFromCmd(cmd))
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			ws, err := client.GetWorkspace(cmd.Context(), target)
			if err != nil {
				return err
			}

			cfg, err := config.Load(eff.ConfigDir)
			if err != nil {
				return err
			}
			if cfg.Profiles == nil {
				cfg.Profiles = map[string]config.Profile{}
			}
			profile, ok := cfg.Profiles[eff.ProfileName]
			if !ok {
				profile = eff.Profile
				if profile.APIURL == "" {
					profile.APIURL = eff.APIURL
				}
			}

			selected := strings.TrimSpace(ws.Slug)
			if selected == "" {
				selected = ws.Id.String()
			}
			profile.DefaultWorkspace = selected
			cfg.Profiles[eff.ProfileName] = profile

			if err := config.Save(eff.ConfigDir, cfg); err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "workspace")

			switch format {
			case output.FormatJSON:
				return output.WriteJSON(cmd.OutOrStdout(), ws)
			case output.FormatYAML:
				return output.WriteYAML(cmd.OutOrStdout(), ws)
			default:
				_, err = fmt.Fprintf(
					cmd.OutOrStdout(),
					"已将 profile %q 的默认工作区切换为 %s (%s, id: %s)。\n",
					eff.ProfileName,
					ws.Name,
					ws.Slug,
					ws.Id.String(),
				)
				return err
			}
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")
	cmd.Flags().BoolVar(&jsonFlag, "json", false, "Output result as JSON (shorthand for -o json)")
	return cmd
}

func newWorkspaceCreateCmd(profileFlag *string) *cobra.Command {
	var (
		slugFlag        string
		descriptionFlag string
		outputFormat    string
		jsonFlag        bool
	)

	cmd := &cobra.Command{
		Use:   "create <name>",
		Short: "Create a new workspace",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			name := strings.TrimSpace(args[0])
			if name == "" {
				return fmt.Errorf("工作区名称不能为空")
			}

			format, err := resolveWorkspaceOutputFormat(outputFormat, jsonFlag)
			if err != nil {
				return err
			}

			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			req := api.CreateWorkspaceRequest{
				Name: name,
			}
			if trimmedSlug := strings.TrimSpace(slugFlag); trimmedSlug != "" {
				req.Slug = &trimmedSlug
			}
			if trimmedDesc := strings.TrimSpace(descriptionFlag); trimmedDesc != "" {
				req.Description = &trimmedDesc
			}

			ws, err := client.CreateWorkspace(cmd.Context(), req)
			if err != nil {
				return err
			}

			switch format {
			case output.FormatJSON:
				return output.WriteJSON(cmd.OutOrStdout(), ws)
			case output.FormatYAML:
				return output.WriteYAML(cmd.OutOrStdout(), ws)
			default:
				return renderWorkspaces(cmd, format, []api.WorkspaceResponse{*ws})
			}
		},
	}

	cmd.Flags().StringVar(&slugFlag, "slug", "", "Optional URL-friendly workspace slug")
	cmd.Flags().StringVar(&descriptionFlag, "description", "", "Optional workspace description")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	cmd.Flags().BoolVar(&jsonFlag, "json", false, "Output result as JSON (shorthand for -o json)")
	return cmd
}

func resolveWorkspaceOutputFormat(outputFormat string, jsonFlag bool) (output.Format, error) {
	if jsonFlag {
		return output.FormatJSON, nil
	}
	return output.ParseFormat(outputFormat)
}

func renderWorkspaces(cmd *cobra.Command, format output.Format, workspaces []api.WorkspaceResponse) error {
	out := cmd.OutOrStdout()
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, workspaces)
	case output.FormatYAML:
		return output.WriteYAML(out, workspaces)
	default:
		headers := []string{"ID", "SLUG", "NAME", "ROLE", "DEFAULT", "MEMBERS", "PROJECTS"}
		rows := make([][]string, 0, len(workspaces))
		for _, ws := range workspaces {
			isDefault := "no"
			if ws.IsDefault {
				isDefault = "yes"
			}
			rows = append(rows, []string{
				ws.Id.String(),
				ws.Slug,
				ws.Name,
				string(ws.MyRole),
				isDefault,
				strconv.Itoa(int(ws.MemberCount)),
				strconv.Itoa(int(ws.ProjectCount)),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}
