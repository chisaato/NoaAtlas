package cli

import (
	"context"
	"fmt"
	"strconv"
	"strings"

	"github.com/google/uuid"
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
	wsCmd.AddCommand(newWorkspaceSetDefaultCmd(profileFlag))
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
		Use:   "use <id-or-name>",
		Short: "Set the default workspace UUID for the active CLI profile",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			target := strings.TrimSpace(args[0])
			if target == "" {
				return fmt.Errorf("工作区 ID 或名称不能为空")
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

			ws, err := resolveWorkspaceByIDOrName(cmd.Context(), client, target)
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

			profile.DefaultWorkspace = ws.Id.String()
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
					"已将 profile %q 的默认工作区切换为 %s (id: %s)。\n",
					eff.ProfileName,
					ws.Name,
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

func newWorkspaceSetDefaultCmd(profileFlag *string) *cobra.Command {
	var (
		outputFormat string
		jsonFlag     bool
	)

	cmd := &cobra.Command{
		Use:   "set-default <id-or-name>",
		Short: "Set your server-side default workspace",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			target := strings.TrimSpace(args[0])
			if target == "" {
				return fmt.Errorf("工作区 ID 或名称不能为空")
			}

			format, err := resolveWorkspaceOutputFormat(outputFormat, jsonFlag)
			if err != nil {
				return err
			}

			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			ws, err := resolveWorkspaceByIDOrName(cmd.Context(), client, target)
			if err != nil {
				return err
			}

			updated, err := client.SetDefaultWorkspace(cmd.Context(), ws.Id)
			if err != nil {
				return err
			}

			switch format {
			case output.FormatJSON:
				return output.WriteJSON(cmd.OutOrStdout(), updated)
			case output.FormatYAML:
				return output.WriteYAML(cmd.OutOrStdout(), updated)
			default:
				_, err = fmt.Fprintf(
					cmd.OutOrStdout(),
					"已将 %s (id: %s) 设为你的默认工作区。\n",
					updated.Name,
					updated.Id.String(),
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

	cmd.Flags().StringVar(&descriptionFlag, "description", "", "Optional workspace description")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	cmd.Flags().BoolVar(&jsonFlag, "json", false, "Output result as JSON (shorthand for -o json)")
	return cmd
}

// resolveWorkspaceByIDOrName 在客户端侧根据 UUID 或不区分大小写的名称匹配可见工作区。
func resolveWorkspaceByIDOrName(ctx context.Context, client *api.AtlasClient, raw string) (*api.WorkspaceResponse, error) {
	workspaces, err := client.ListWorkspaces(ctx)
	if err != nil {
		return nil, err
	}

	trimmed := strings.TrimSpace(raw)
	if parsedID, parseErr := uuid.Parse(trimmed); parseErr == nil {
		for i := range workspaces {
			if workspaces[i].Id == parsedID {
				return &workspaces[i], nil
			}
		}
		return nil, fmt.Errorf("workspace_not_found: 未找到 ID 为 %s 的工作区", parsedID.String())
	}

	matches := make([]api.WorkspaceResponse, 0)
	for _, ws := range workspaces {
		if strings.EqualFold(strings.TrimSpace(ws.Name), trimmed) {
			matches = append(matches, ws)
		}
	}

	switch len(matches) {
	case 0:
		return nil, fmt.Errorf("workspace_not_found: 未找到名为 %q 的工作区", trimmed)
	case 1:
		return &matches[0], nil
	default:
		candidates := make([]string, 0, len(matches))
		for _, ws := range matches {
			candidates = append(candidates, fmt.Sprintf("%s (%s, role: %s)", ws.Id.String(), ws.Name, ws.MyRole))
		}
		return nil, fmt.Errorf("ambiguous_workspace_name: 存在多个同名工作区 %q，请改用 UUID 指定：\n  - %s", trimmed, strings.Join(candidates, "\n  - "))
	}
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
		headers := []string{"ID", "NAME", "ROLE", "DEFAULT", "MEMBERS", "PROJECTS"}
		rows := make([][]string, 0, len(workspaces))
		for _, ws := range workspaces {
			isDefault := "no"
			if ws.IsDefault {
				isDefault = "yes"
			}
			rows = append(rows, []string{
				ws.Id.String(),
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
