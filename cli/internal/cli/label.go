package cli

import (
	"context"
	"fmt"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli/render"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/output"
)

func newLabelCmd(profileFlag *string) *cobra.Command {
	cmd := &cobra.Command{
		Use:     "label",
		Aliases: []string{"labels"},
		Short:   "Manage workspace label set labels",
	}

	cmd.AddCommand(newLabelListCmd(profileFlag))
	cmd.AddCommand(newLabelCreateCmd(profileFlag))
	return cmd
}

func newLabelListCmd(profileFlag *string) *cobra.Command {
	var (
		project      string
		labelSet     string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:     "list",
		Aliases: []string{"ls"},
		Short:   "List labels in a label set or effective for a project",
		Args:    cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			eff, projCtx, err := resolveEffectiveAndProjectContext(cmd, *profileFlag, project)
			if err != nil {
				return err
			}
			client, err := newClientFromEffectiveWithDefaultStore(eff)
			if err != nil {
				return err
			}

			effectiveProject := strings.TrimSpace(project)
			if effectiveProject == "" && strings.TrimSpace(labelSet) == "" {
				effectiveProject = strings.TrimSpace(projCtx.Project)
			}

			var projectID *openapi_types.UUID
			if effectiveProject != "" {
				pid, err := resolveProjectID(cmd, client, effectiveProject)
				if err != nil {
					return err
				}
				projectID = &pid
			}

			var labelSetID *openapi_types.UUID
			if ls := strings.TrimSpace(labelSet); ls != "" {
				lsid, err := resolveLabelSetID(cmd.Context(), client, ls)
				if err != nil {
					return err
				}
				labelSetID = &lsid
			}

			labels, err := client.ListLabelsFiltered(cmd.Context(), projectID, labelSetID)
			if err != nil {
				return err
			}
			return render.RenderLabels(cmd.OutOrStdout(), format, labels)
		},
	}

	cmd.Flags().StringVarP(&project, "project", "p", "", "List effective labels for the given project key prefix or ID")
	cmd.Flags().StringVar(&labelSet, "label-set", "", "List labels in the given label set name or ID")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newLabelCreateCmd(profileFlag *string) *cobra.Command {
	var (
		labelSet     string
		color        string
		groupKey     string
		groupName    string
		description  string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "create <name>",
		Short: "Create a label in a workspace label set",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			name := strings.TrimSpace(args[0])
			if name == "" {
				return fmt.Errorf("标签名称不能为空")
			}

			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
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
			if ls := strings.TrimSpace(labelSet); ls != "" {
				lsid, err := resolveLabelSetID(cmd.Context(), client, ls)
				if err != nil {
					return err
				}
				req.LabelSetId = &lsid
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
			case output.FormatJSON:
				return output.WriteJSON(out, created)
			case output.FormatYAML:
				return output.WriteYAML(out, created)
			default:
				targetScope := render.FormatLabelScope(created.Scope)
				if created.LabelSetName != nil && strings.TrimSpace(*created.LabelSetName) != "" {
					targetScope = strings.TrimSpace(*created.LabelSetName)
				}
				groupLabel := render.FormatLabelGroup(created.GroupKey, created.GroupName)
				if groupLabel != "-" {
					_, err = fmt.Fprintf(out, "Created label %q (%s, %s, group: %s)\n", created.Name, created.Color, targetScope, groupLabel)
					return err
				}
				_, err = fmt.Fprintf(out, "Created label %q (%s, %s)\n", created.Name, created.Color, targetScope)
				return err
			}
		},
	}

	cmd.Flags().StringVar(&labelSet, "label-set", "", "Target label set name or ID (defaults to workspace default label set)")
	cmd.Flags().StringVar(&color, "color", "", "Hex or semantic color (e.g. #ef4444)")
	cmd.Flags().StringVar(&groupKey, "group", "", "Mutually exclusive group key (e.g. type)")
	cmd.Flags().StringVar(&groupName, "group-name", "", "Display name for the mutually exclusive group")
	cmd.Flags().StringVar(&description, "description", "", "Optional label description")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|json|yaml")
	return cmd
}

// resolveLabelIDs 按 UUID 或大小写不敏感的名称将标签解析为 ID 列表。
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
		if _, exists := byLowerName[key]; !exists {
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
