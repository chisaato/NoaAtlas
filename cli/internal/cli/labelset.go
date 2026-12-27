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

func newLabelSetCmd(profileFlag *string) *cobra.Command {
	cmd := &cobra.Command{
		Use:     "labelset",
		Aliases: []string{"labelsets", "label-set", "label-sets"},
		Short:   "Manage label set templates",
	}

	cmd.AddCommand(newLabelSetListCmd(profileFlag))
	cmd.AddCommand(newLabelSetCreateCmd(profileFlag))
	return cmd
}

func newLabelSetListCmd(profileFlag *string) *cobra.Command {
	var outputFormat string

	cmd := &cobra.Command{
		Use:     "list",
		Aliases: []string{"ls"},
		Short:   "List workspace label set templates",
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
			sets, err := client.ListLabelSets(cmd.Context())
			if err != nil {
				return err
			}
			return render.RenderLabelSets(cmd.OutOrStdout(), format, sets)
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newLabelSetCreateCmd(profileFlag *string) *cobra.Command {
	var (
		description  string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "create <name>",
		Short: "Create a workspace label set template",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			name := strings.TrimSpace(args[0])
			if name == "" {
				return fmt.Errorf("标签集名称不能为空")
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

			req := api.CreateLabelSetRequest{
				Name: name,
			}
			if d := strings.TrimSpace(description); d != "" {
				req.Description = &d
			}

			created, err := client.CreateLabelSet(cmd.Context(), req)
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
				_, err = fmt.Fprintf(out, "Created label set %q (id: %s)\n", created.Name, created.Id.String())
				return err
			}
		},
	}

	cmd.Flags().StringVar(&description, "description", "", "Optional label set description")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|json|yaml")
	return cmd
}

func resolveLabelSetID(ctx context.Context, client *api.AtlasClient, raw string) (openapi_types.UUID, error) {
	target := strings.TrimSpace(raw)
	if target == "" {
		return openapi_types.UUID{}, fmt.Errorf("标签集标识不能为空")
	}
	if parsed, err := uuid.Parse(target); err == nil {
		return openapi_types.UUID(parsed), nil
	}

	sets, err := client.ListLabelSets(ctx)
	if err != nil {
		return openapi_types.UUID{}, err
	}
	for _, ls := range sets {
		if strings.EqualFold(strings.TrimSpace(ls.Name), target) {
			return ls.Id, nil
		}
	}

	avail := make([]string, 0, len(sets))
	for _, ls := range sets {
		avail = append(avail, ls.Name)
	}
	if len(avail) > 0 {
		return openapi_types.UUID{}, fmt.Errorf("未找到标签集 %q（可用标签集: %s）", raw, strings.Join(avail, ", "))
	}
	return openapi_types.UUID{}, fmt.Errorf("未找到标签集 %q", raw)
}
