package cli

import (
	"fmt"
	"io"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli/render"
	"noa-atlas/cli/internal/output"
)

func newProjectSetWorkflowCmd(profileFlag *string) *cobra.Command {
	var (
		inherit      bool
		dryRun       bool
		autoMap      bool
		mappings     []string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "set-workflow <key-or-id> [workflow]",
		Short: "Switch or inherit a project's workflow with optional state migration mapping",
		Args:  cobra.RangeArgs(1, 2),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}
			if inherit && len(args) == 2 {
				return fmt.Errorf("--inherit 与 [workflow] 参数不能同时使用")
			}
			if !inherit && len(args) < 2 {
				return fmt.Errorf("请指定目标工作流 [workflow]，或传入 --inherit 恢复继承")
			}

			eff, err := resolveEffectiveForCmd(cmd, *profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			proj, err := resolveProjectByKeyOrID(cmd.Context(), client, args[0])
			if err != nil {
				return err
			}

			var targetWfID *openapi_types.UUID
			if !inherit {
				wf, err := resolveWorkflowByKeyOrID(cmd.Context(), client, args[1])
				if err != nil {
					return err
				}
				id := wf.Id
				targetWfID = &id
			}

			preview, err := client.PreviewProjectWorkflowMigration(cmd.Context(), proj.Id, targetWfID)
			if err != nil {
				return err
			}
			if dryRun {
				return renderWorkflowMigrationPreview(cmd.OutOrStdout(), format, preview)
			}

			stateMap, err := buildWorkflowStateMappings(preview, autoMap, mappings)
			if err != nil {
				return err
			}
			req := api.ApplyProjectWorkflowRequest{
				TargetWorkflowId: targetWfID,
			}
			if len(stateMap) > 0 {
				req.StateMappings = &stateMap
			}

			updated, err := client.ApplyProjectWorkflow(cmd.Context(), proj.Id, req)
			if err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "projects")

			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				return output.WriteJSON(out, updated)
			case output.FormatYAML:
				return output.WriteYAML(out, updated)
			default:
				_, err = fmt.Fprintf(out, "Updated workflow for project %q -> %s (%s)\n", updated.Name, updated.EffectiveWorkflow.Name, updated.EffectiveWorkflow.Key)
				return err
			}
		},
	}

	cmd.Flags().BoolVar(&inherit, "inherit", false, "Clear project's own workflow and inherit from parent/workspace default")
	cmd.Flags().BoolVar(&dryRun, "dry-run", false, "Preview affected tasks and suggested mappings without applying")
	cmd.Flags().BoolVar(&autoMap, "auto-map", false, "Automatically apply server-suggested state mappings")
	cmd.Flags().StringSliceVar(&mappings, "map", nil, "Explicit state mapping old=new (repeatable, by name or UUID)")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")
	return cmd
}

func newProjectSetLabelSetCmd(profileFlag *string) *cobra.Command {
	var (
		inherit      bool
		dryRun       bool
		autoMap      bool
		mappings     []string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "set-labelset <key-or-id> [labelset]",
		Short: "Switch or inherit a project's label set with optional label migration mapping",
		Args:  cobra.RangeArgs(1, 2),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}
			if inherit && len(args) == 2 {
				return fmt.Errorf("--inherit 与 [labelset] 参数不能同时使用")
			}
			if !inherit && len(args) < 2 {
				return fmt.Errorf("请指定目标标签集 [labelset]，或传入 --inherit 恢复继承")
			}

			eff, err := resolveEffectiveForCmd(cmd, *profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			proj, err := resolveProjectByKeyOrID(cmd.Context(), client, args[0])
			if err != nil {
				return err
			}

			var targetLSID *openapi_types.UUID
			if !inherit {
				lsID, err := resolveLabelSetID(cmd.Context(), client, args[1])
				if err != nil {
					return err
				}
				targetLSID = &lsID
			}

			preview, err := client.PreviewProjectLabelSetMigration(cmd.Context(), proj.Id, targetLSID)
			if err != nil {
				return err
			}
			if dryRun {
				return renderLabelSetMigrationPreview(cmd.OutOrStdout(), format, preview)
			}

			labelMap, err := buildLabelSetMappings(preview, autoMap, mappings)
			if err != nil {
				return err
			}
			req := api.ApplyProjectLabelSetRequest{
				TargetLabelSetId: targetLSID,
			}
			if len(labelMap) > 0 {
				req.LabelMappings = &labelMap
			}

			updated, err := client.ApplyProjectLabelSet(cmd.Context(), proj.Id, req)
			if err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "projects")

			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				return output.WriteJSON(out, updated)
			case output.FormatYAML:
				return output.WriteYAML(out, updated)
			default:
				_, err = fmt.Fprintf(out, "Updated label set for project %q -> %s\n", updated.Name, preview.TargetLabelSetName)
				return err
			}
		},
	}

	cmd.Flags().BoolVar(&inherit, "inherit", false, "Clear project's own label set and inherit from parent/workspace default")
	cmd.Flags().BoolVar(&dryRun, "dry-run", false, "Preview affected tasks and suggested mappings without applying")
	cmd.Flags().BoolVar(&autoMap, "auto-map", false, "Automatically apply server-suggested label mappings")
	cmd.Flags().StringSliceVar(&mappings, "map", nil, "Explicit label mapping old=new (repeatable; use old=none to drop)")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")
	return cmd
}

func newProjectAclCmd(profileFlag *string) *cobra.Command {
	aclCmd := &cobra.Command{
		Use:   "acl",
		Short: "Manage project access control list (ACL)",
	}

	var listFormat string
	listCmd := &cobra.Command{
		Use:     "list <key-or-id>",
		Aliases: []string{"ls"},
		Short:   "List project ACL entries",
		Args:    cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormatAllowed(listFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			proj, err := resolveProjectByKeyOrID(cmd.Context(), client, args[0])
			if err != nil {
				return err
			}
			entries, err := client.ListProjectAcl(cmd.Context(), proj.Id)
			if err != nil {
				return err
			}
			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				return output.WriteJSON(out, entries)
			case output.FormatYAML:
				return output.WriteYAML(out, entries)
			default:
				headers := []string{"PRINCIPAL", "KIND", "ROLE", "PRINCIPAL_ID"}
				rows := make([][]string, 0, len(entries))
				for _, e := range entries {
					rows = append(rows, []string{
						e.DisplayName,
						render.DerefOr(e.Kind, "-"),
						e.Role,
						e.PrincipalId.String(),
					})
				}
				return output.WriteTable(out, headers, rows)
			}
		},
	}
	listCmd.Flags().StringVarP(&listFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")

	var setFormat string
	setCmd := &cobra.Command{
		Use:   "set <key-or-id> <user> <role>",
		Short: "Grant or update a principal's ACL role on a project (Viewer|Member|Admin)",
		Args:  cobra.ExactArgs(3),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormatAllowed(setFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}
			role, err := normalizeAclRole(args[2])
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			proj, err := resolveProjectByKeyOrID(cmd.Context(), client, args[0])
			if err != nil {
				return err
			}
			pid, label, err := resolvePrincipalID(cmd.Context(), client, args[1])
			if err != nil {
				return err
			}
			res, err := client.UpsertProjectAcl(cmd.Context(), proj.Id, api.UpsertProjectAclRequest{
				PrincipalId: pid,
				Role:        role,
			})
			if err != nil {
				return err
			}
			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				return output.WriteJSON(out, res)
			case output.FormatYAML:
				return output.WriteYAML(out, res)
			default:
				_, err = fmt.Fprintf(out, "Set ACL on %q: %s -> %s\n", proj.Name, label, res.Role)
				return err
			}
		},
	}
	setCmd.Flags().StringVarP(&setFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")

	removeCmd := &cobra.Command{
		Use:     "remove <key-or-id> <user>",
		Aliases: []string{"rm", "delete"},
		Short:   "Remove a principal's ACL entry from a project",
		Args:    cobra.ExactArgs(2),
		RunE: func(cmd *cobra.Command, args []string) error {
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			proj, err := resolveProjectByKeyOrID(cmd.Context(), client, args[0])
			if err != nil {
				return err
			}
			pid, label, err := resolvePrincipalID(cmd.Context(), client, args[1])
			if err != nil {
				return err
			}
			if err := client.DeleteProjectAcl(cmd.Context(), proj.Id, pid); err != nil {
				return err
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Removed ACL on %q for %s\n", proj.Name, label)
			return err
		},
	}

	aclCmd.AddCommand(listCmd, setCmd, removeCmd)
	return aclCmd
}

func normalizeAclRole(raw string) (string, error) {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case "viewer", "read":
		return "Viewer", nil
	case "member", "write":
		return "Member", nil
	case "admin":
		return "Admin", nil
	default:
		return "", fmt.Errorf("无效的 ACL 角色 %q，可选值: Viewer|Member|Admin", raw)
	}
}

func buildWorkflowStateMappings(preview *api.ProjectWorkflowMigrationPreviewResponse, autoMap bool, rawMaps []string) (map[string]openapi_types.UUID, error) {
	result := make(map[string]openapi_types.UUID)
	if autoMap {
		for _, item := range preview.Items {
			result[item.OldStateId.String()] = item.SuggestedTargetStateId
		}
	}

	targetByName := make(map[string]openapi_types.UUID, len(preview.TargetStates))
	for _, st := range preview.TargetStates {
		targetByName[strings.ToLower(strings.TrimSpace(st.Name))] = st.Id
	}

	for _, raw := range rawMaps {
		left, right, ok := strings.Cut(raw, "=")
		if !ok {
			return nil, fmt.Errorf("无效的 --map 参数 %q，期望 old=new", raw)
		}
		oldKey := strings.TrimSpace(left)
		newVal := strings.TrimSpace(right)

		var oldID string
		if parsed, err := uuid.Parse(oldKey); err == nil {
			oldID = parsed.String()
		} else {
			for _, item := range preview.Items {
				if strings.EqualFold(item.OldStateName, oldKey) {
					oldID = item.OldStateId.String()
					break
				}
			}
		}
		if oldID == "" {
			return nil, fmt.Errorf("在待迁移旧状态中未找到 %q", oldKey)
		}

		var newID openapi_types.UUID
		if parsed, err := uuid.Parse(newVal); err == nil {
			newID = openapi_types.UUID(parsed)
		} else if id, ok := targetByName[strings.ToLower(newVal)]; ok {
			newID = id
		} else {
			return nil, fmt.Errorf("在目标工作流状态中未找到 %q", newVal)
		}
		result[oldID] = newID
	}

	if preview.TotalAffectedTasks > 0 {
		var missing []string
		for _, item := range preview.Items {
			if item.TaskCount <= 0 {
				continue
			}
			if _, ok := result[item.OldStateId.String()]; !ok {
				missing = append(missing, fmt.Sprintf("%s (%d tasks)", item.OldStateName, item.TaskCount))
			}
		}
		if len(missing) > 0 {
			return nil, fmt.Errorf("以下旧状态仍有受影响任务但未提供映射: %s（请使用 --auto-map 或 --map old=new，或 --dry-run 查看建议）", strings.Join(missing, ", "))
		}
	}
	return result, nil
}

func buildLabelSetMappings(preview *api.ProjectLabelSetMigrationPreviewResponse, autoMap bool, rawMaps []string) (map[string]*openapi_types.UUID, error) {
	result := make(map[string]*openapi_types.UUID)
	if autoMap {
		for _, item := range preview.Items {
			result[item.OldLabelId.String()] = item.SuggestedTargetLabelId
		}
	}

	targetByName := make(map[string]openapi_types.UUID, len(preview.TargetLabels))
	for _, lb := range preview.TargetLabels {
		targetByName[strings.ToLower(strings.TrimSpace(lb.Name))] = lb.Id
	}

	for _, raw := range rawMaps {
		left, right, ok := strings.Cut(raw, "=")
		if !ok {
			return nil, fmt.Errorf("无效的 --map 参数 %q，期望 old=new", raw)
		}
		oldKey := strings.TrimSpace(left)
		newVal := strings.TrimSpace(right)

		var oldID string
		if parsed, err := uuid.Parse(oldKey); err == nil {
			oldID = parsed.String()
		} else {
			for _, item := range preview.Items {
				if strings.EqualFold(item.OldLabelName, oldKey) {
					oldID = item.OldLabelId.String()
					break
				}
			}
		}
		if oldID == "" {
			return nil, fmt.Errorf("在待迁移旧标签中未找到 %q", oldKey)
		}

		if isClearValue(newVal) {
			result[oldID] = nil
			continue
		}
		if parsed, err := uuid.Parse(newVal); err == nil {
			u := openapi_types.UUID(parsed)
			result[oldID] = &u
		} else if id, ok := targetByName[strings.ToLower(newVal)]; ok {
			u := id
			result[oldID] = &u
		} else {
			return nil, fmt.Errorf("在目标标签集中未找到 %q", newVal)
		}
	}

	if preview.TotalAffectedTasks > 0 {
		var missing []string
		for _, item := range preview.Items {
			if item.TaskCount <= 0 {
				continue
			}
			if _, ok := result[item.OldLabelId.String()]; !ok {
				missing = append(missing, fmt.Sprintf("%s (%d tasks)", item.OldLabelName, item.TaskCount))
			}
		}
		if len(missing) > 0 {
			return nil, fmt.Errorf("以下旧标签仍有受影响任务但未提供映射: %s（请使用 --auto-map 或 --map old=new，或 --dry-run 查看建议）", strings.Join(missing, ", "))
		}
	}
	return result, nil
}

func renderWorkflowMigrationPreview(out io.Writer, format output.Format, p *api.ProjectWorkflowMigrationPreviewResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, p)
	case output.FormatYAML:
		return output.WriteYAML(out, p)
	default:
		targetNameByID := make(map[openapi_types.UUID]string, len(p.TargetStates))
		for _, st := range p.TargetStates {
			targetNameByID[st.Id] = st.Name
		}
		if _, err := fmt.Fprintf(out, "Workflow Migration Preview: %s -> %s (affected tasks: %d)\n", p.CurrentWorkflowName, p.TargetWorkflowName, p.TotalAffectedTasks); err != nil {
			return err
		}
		headers := []string{"OLD_STATE", "CATEGORY", "TASKS", "SUGGESTED_TARGET"}
		rows := make([][]string, 0, len(p.Items))
		for _, item := range p.Items {
			suggested := targetNameByID[item.SuggestedTargetStateId]
			if suggested == "" {
				suggested = item.SuggestedTargetStateId.String()
			}
			rows = append(rows, []string{item.OldStateName, string(item.OldCategory), fmt.Sprintf("%d", item.TaskCount), suggested})
		}
		return output.WriteTable(out, headers, rows)
	}
}

func renderLabelSetMigrationPreview(out io.Writer, format output.Format, p *api.ProjectLabelSetMigrationPreviewResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, p)
	case output.FormatYAML:
		return output.WriteYAML(out, p)
	default:
		targetNameByID := make(map[openapi_types.UUID]string, len(p.TargetLabels))
		for _, lb := range p.TargetLabels {
			targetNameByID[lb.Id] = lb.Name
		}
		curName := render.DerefOr(p.CurrentLabelSetName, "(none)")
		if _, err := fmt.Fprintf(out, "LabelSet Migration Preview: %s -> %s (affected tasks: %d)\n", curName, p.TargetLabelSetName, p.TotalAffectedTasks); err != nil {
			return err
		}
		headers := []string{"OLD_LABEL", "TASKS", "SUGGESTED_TARGET"}
		rows := make([][]string, 0, len(p.Items))
		for _, item := range p.Items {
			suggested := "(drop)"
			if item.SuggestedTargetLabelId != nil {
				if name := targetNameByID[*item.SuggestedTargetLabelId]; name != "" {
					suggested = name
				} else {
					suggested = item.SuggestedTargetLabelId.String()
				}
			}
			rows = append(rows, []string{item.OldLabelName, fmt.Sprintf("%d", item.TaskCount), suggested})
		}
		return output.WriteTable(out, headers, rows)
	}
}
