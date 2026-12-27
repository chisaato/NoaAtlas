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

func newWorkflowCmd(profileFlag *string) *cobra.Command {
	cmd := &cobra.Command{
		Use:     "workflow",
		Aliases: []string{"workflows", "wf"},
		Short:   "Manage workflow templates",
	}

	cmd.AddCommand(newWorkflowListCmd(profileFlag))
	cmd.AddCommand(newWorkflowViewCmd(profileFlag))
	cmd.AddCommand(newWorkflowCloneCmd(profileFlag))
	return cmd
}

func newWorkflowListCmd(profileFlag *string) *cobra.Command {
	var outputFormat string

	cmd := &cobra.Command{
		Use:     "list",
		Aliases: []string{"ls"},
		Short:   "List workflow templates",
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
			workflows, err := client.ListWorkflows(cmd.Context())
			if err != nil {
				return err
			}
			return render.RenderWorkflowTemplates(cmd.OutOrStdout(), format, workflows)
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newWorkflowViewCmd(profileFlag *string) *cobra.Command {
	var outputFormat string

	cmd := &cobra.Command{
		Use:     "view <key-or-id>",
		Aliases: []string{"show"},
		Short:   "View workflow template states and allowed transitions",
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
			wf, err := resolveWorkflowByKeyOrID(cmd.Context(), client, args[0])
			if err != nil {
				return err
			}
			return render.RenderWorkflowDetail(cmd.OutOrStdout(), format, *wf)
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")
	return cmd
}

func newWorkflowCloneCmd(profileFlag *string) *cobra.Command {
	var (
		name         string
		key          string
		description  string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "clone <key-or-id>",
		Short: "Clone an existing workflow into a workspace workflow template",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			trimmedName := strings.TrimSpace(name)
			if trimmedName == "" {
				return fmt.Errorf("必须通过 --name 指定新工作流名称")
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

			src, err := resolveWorkflowByKeyOrID(cmd.Context(), client, args[0])
			if err != nil {
				return err
			}

			req := api.CloneWorkflowRequest{
				Name: &trimmedName,
			}
			if k := strings.TrimSpace(key); k != "" {
				req.Key = &k
			}
			if d := strings.TrimSpace(description); d != "" {
				req.Description = &d
			}

			cloned, err := client.CloneWorkflow(cmd.Context(), src.Id, req)
			if err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "workflows")

			out := cmd.OutOrStdout()
			switch format {
			case "json":
				return output.WriteJSON(out, cloned)
			case "yaml":
				return output.WriteYAML(out, cloned)
			default:
				_, err = fmt.Fprintf(out, "Cloned workflow %q -> %q (key: %s, states: %d)\n", src.Key, cloned.Name, cloned.Key, len(cloned.States))
				return err
			}
		},
	}

	cmd.Flags().StringVar(&name, "name", "", "Name for the cloned workspace workflow template (required)")
	cmd.Flags().StringVar(&key, "key", "", "Optional unique key for the cloned workflow")
	cmd.Flags().StringVar(&description, "description", "", "Optional description for the cloned workflow")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|json|yaml")
	return cmd
}

func resolveWorkflowByKeyOrID(ctx context.Context, client *api.AtlasClient, raw string) (*api.WorkflowResponse, error) {
	target := strings.TrimSpace(raw)
	if target == "" {
		return nil, fmt.Errorf("工作流标识不能为空")
	}

	workflows, err := client.ListWorkflows(ctx)
	if err != nil {
		return nil, err
	}

	if parsed, err := uuid.Parse(target); err == nil {
		uid := openapi_types.UUID(parsed)
		for i := range workflows {
			if workflows[i].Id == uid {
				return &workflows[i], nil
			}
		}
	}

	for i := range workflows {
		if strings.EqualFold(workflows[i].Key, target) {
			return &workflows[i], nil
		}
	}
	for i := range workflows {
		if strings.EqualFold(workflows[i].Name, target) {
			return &workflows[i], nil
		}
	}

	avail := make([]string, 0, len(workflows))
	for _, wf := range workflows {
		avail = append(avail, wf.Key)
	}
	if len(avail) > 0 {
		return nil, fmt.Errorf("未找到工作流 %q（可用工作流: %s）", raw, strings.Join(avail, ", "))
	}
	return nil, fmt.Errorf("未找到工作流 %q", raw)
}
