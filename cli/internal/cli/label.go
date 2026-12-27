package cli

import (
	"context"
	"fmt"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/output"
)

func newLabelCmd(profileFlag *string) *cobra.Command {
	cmd := &cobra.Command{
		Use:     "label",
		Aliases: []string{"labels"},
		Short:   "Manage workspace and project labels",
	}

	cmd.AddCommand(newLabelListCmd(profileFlag))
	cmd.AddCommand(newLabelCreateCmd(profileFlag))
	return cmd
}

func newLabelListCmd(profileFlag *string) *cobra.Command {
	var (
		project      string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:     "list",
		Aliases: []string{"ls"},
		Short:   "List workspace and optional project labels",
		Args:    cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			var projectID *openapi_types.UUID
			if p := strings.TrimSpace(project); p != "" {
				pid, err := resolveProjectID(cmd, client, p)
				if err != nil {
					return err
				}
				projectID = &pid
			}

			labels, err := client.ListLabels(cmd.Context(), projectID)
			if err != nil {
				return err
			}
			return renderLabels(cmd, format, labels)
		},
	}

	cmd.Flags().StringVarP(&project, "project", "p", "", "Include project-scoped labels for the given project key prefix or ID")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newLabelCreateCmd(profileFlag *string) *cobra.Command {
	var (
		project      string
		color        string
		groupKey     string
		groupName    string
		description  string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "create <name>",
		Short: "Create a workspace or project label",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			name := strings.TrimSpace(args[0])
			if name == "" {
				return fmt.Errorf("标签名称不能为空")
			}

			format := strings.ToLower(strings.TrimSpace(outputFormat))
			if format == "" {
				format = "table"
			}
			switch format {
			case "table", "json", "yaml":
			default:
				return fmt.Errorf("不支持的输出格式 %q，可选值: table|json|yaml", outputFormat)
			}

			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			req := api.CreateLabelRequest{
				Name: name,
			}
			if p := strings.TrimSpace(project); p != "" {
				pid, err := resolveProjectID(cmd, client, p)
				if err != nil {
					return err
				}
				req.ProjectId = &pid
			}
			if c := strings.TrimSpace(color); c != "" {
				req.Color = &c
			}
			if g := strings.TrimSpace(groupKey); g != "" {
				req.GroupKey = &g
			}
			if gn := strings.TrimSpace(groupName); gn != "" {
				req.GroupName = &gn
			}
			if d := strings.TrimSpace(description); d != "" {
				req.Description = &d
			}

			created, err := client.CreateLabel(cmd.Context(), req)
			if err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "labels")

			out := cmd.OutOrStdout()
			switch format {
			case "json":
				return output.WriteJSON(out, created)
			case "yaml":
				return output.WriteYAML(out, created)
			default:
				groupLabel := formatLabelGroup(created.GroupKey, created.GroupName)
				if groupLabel != "-" {
					_, err = fmt.Fprintf(out, "Created label %q (%s, %s, group: %s)\n", created.Name, created.Color, formatLabelScope(created.Scope), groupLabel)
					return err
				}
				_, err = fmt.Fprintf(out, "Created label %q (%s, %s)\n", created.Name, created.Color, formatLabelScope(created.Scope))
				return err
			}
		},
	}

	cmd.Flags().StringVarP(&project, "project", "p", "", "Create as a project-scoped label (project key prefix or ID)")
	cmd.Flags().StringVar(&color, "color", "", "Hex or semantic color (e.g. #ef4444)")
	cmd.Flags().StringVar(&groupKey, "group", "", "Mutually exclusive group key (e.g. type)")
	cmd.Flags().StringVar(&groupName, "group-name", "", "Display name for the mutually exclusive group")
	cmd.Flags().StringVar(&description, "description", "", "Optional label description")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|json|yaml")
	return cmd
}

func renderLabels(cmd *cobra.Command, format output.Format, labels []api.TaskLabelResponse) error {
	out := cmd.OutOrStdout()
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, labels)
	case output.FormatYAML:
		return output.WriteYAML(out, labels)
	case output.FormatWide:
		headers := []string{"ID", "NAME", "COLOR", "SCOPE", "GROUP", "DESCRIPTION"}
		rows := make([][]string, 0, len(labels))
		for _, l := range labels {
			rows = append(rows, []string{
				l.Id.String(),
				l.Name,
				l.Color,
				formatLabelScope(l.Scope),
				formatLabelGroup(l.GroupKey, l.GroupName),
				derefOr(l.Description, "-"),
			})
		}
		return output.WriteTable(out, headers, rows)
	default:
		headers := []string{"NAME", "COLOR", "SCOPE", "GROUP", "DESCRIPTION"}
		rows := make([][]string, 0, len(labels))
		for _, l := range labels {
			rows = append(rows, []string{
				l.Name,
				l.Color,
				formatLabelScope(l.Scope),
				formatLabelGroup(l.GroupKey, l.GroupName),
				derefOr(l.Description, "-"),
			})
		}
		return output.WriteTable(out, headers, rows)
	}
}

func formatLabelScope(scope string) string {
	switch strings.ToLower(strings.TrimSpace(scope)) {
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

func formatLabelGroup(groupKey, groupName *string) string {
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

func formatTaskLabelNames(labels *[]api.TaskLabelBadgeDto) []string {
	if labels == nil || len(*labels) == 0 {
		return []string{}
	}
	names := make([]string, 0, len(*labels))
	for _, l := range *labels {
		names = append(names, l.Name)
	}
	return names
}

// resolveLabelIDs 按 UUID 或大小写不敏感的名称将标签解析为 ID 列表（优先匹配项目专属标签）。
func resolveLabelIDs(ctx context.Context, client *api.AtlasClient, projectID *openapi_types.UUID, rawNames []string) ([]openapi_types.UUID, error) {
	cleaned := make([]string, 0, len(rawNames))
	for _, r := range rawNames {
		trimmed := strings.TrimSpace(r)
		if trimmed != "" {
			cleaned = append(cleaned, trimmed)
		}
	}
	if len(cleaned) == 0 {
		return nil, nil
	}

	available, err := client.ListLabels(ctx, projectID)
	if err != nil {
		return nil, err
	}

	byID := make(map[openapi_types.UUID]api.TaskLabelResponse, len(available))
	byLowerName := make(map[string]api.TaskLabelResponse, len(available))
	for _, l := range available {
		byID[l.Id] = l
		key := strings.ToLower(strings.TrimSpace(l.Name))
		if existing, exists := byLowerName[key]; !exists || (existing.ProjectId == nil && l.ProjectId != nil) {
			byLowerName[key] = l
		}
	}

	resolved := make([]openapi_types.UUID, 0, len(cleaned))
	seen := make(map[openapi_types.UUID]struct{}, len(cleaned))
	for _, raw := range cleaned {
		var matchedID openapi_types.UUID
		if parsed, err := uuid.Parse(raw); err == nil {
			uid := openapi_types.UUID(parsed)
			if _, ok := byID[uid]; ok {
				matchedID = uid
			} else {
				matchedID = uid
			}
		} else if label, ok := byLowerName[strings.ToLower(raw)]; ok {
			matchedID = label.Id
		} else {
			availNames := make([]string, 0, len(available))
			for _, l := range available {
				availNames = append(availNames, l.Name)
			}
			if len(availNames) > 0 {
				return nil, fmt.Errorf("未找到标签 %q（可用标签: %s）", raw, strings.Join(availNames, ", "))
			}
			return nil, fmt.Errorf("未找到标签 %q", raw)
		}
		if _, dup := seen[matchedID]; dup {
			continue
		}
		seen[matchedID] = struct{}{}
		resolved = append(resolved, matchedID)
	}

	return resolved, nil
}
