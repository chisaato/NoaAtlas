package cli

import (
	"context"
	"fmt"
	"io"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli/render"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/output"
)

func newProjectCmd(profileFlag *string) *cobra.Command {
	cmd := &cobra.Command{
		Use:     "project",
		Aliases: []string{"projects", "proj"},
		Short:   "Manage projects, workflows, label sets, ACLs, and directory bindings",
	}

	cmd.AddCommand(newProjectListCmd(profileFlag))
	cmd.AddCommand(newProjectViewCmd(profileFlag))
	cmd.AddCommand(newProjectCreateCmd(profileFlag))
	cmd.AddCommand(newProjectUpdateCmd(profileFlag))
	cmd.AddCommand(newProjectSetWorkflowCmd(profileFlag))
	cmd.AddCommand(newProjectSetLabelSetCmd(profileFlag))
	cmd.AddCommand(newProjectAclCmd(profileFlag))
	cmd.AddCommand(newProjectUseCmd(profileFlag))
	return cmd
}

func newProjectListCmd(profileFlag *string) *cobra.Command {
	var outputFormat string
	cmd := &cobra.Command{
		Use:     "list",
		Aliases: []string{"ls"},
		Short:   "List accessible projects",
		Args:    cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatWide, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			projects, err := client.ListProjects(cmd.Context())
			if err != nil {
				return err
			}
			return render.RenderProjects(cmd.OutOrStdout(), format, projects)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml")
	return cmd
}

func newProjectViewCmd(profileFlag *string) *cobra.Command {
	var outputFormat string
	cmd := &cobra.Command{
		Use:     "view <key-or-id>",
		Aliases: []string{"show"},
		Short:   "View project details including workflow, label set, and agent instructions",
		Args:    cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatJSON, output.FormatYAML, output.FormatMD)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			projects, err := client.ListProjects(cmd.Context())
			if err != nil {
				return err
			}
			proj, err := matchProjectInList(projects, args[0])
			if err != nil {
				return err
			}
			return renderProjectDetail(cmd.OutOrStdout(), format, proj, projects)
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml|md")
	return cmd
}

func newProjectCreateCmd(profileFlag *string) *cobra.Command {
	var (
		prefix       string
		description  string
		parent       string
		visibility   string
		workflow     string
		labelSet     string
		instructions string
		implicit     bool
		bindDir      bool
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "create <name>",
		Short: "Create a new project",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			name := strings.TrimSpace(args[0])
			if name == "" {
				return fmt.Errorf("项目名称不能为空")
			}
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}

			eff, err := resolveEffectiveForCmd(cmd, *profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			payload := api.CreateProjectPayload{Name: name}
			if p := strings.TrimSpace(prefix); p != "" {
				upper := strings.ToUpper(p)
				payload.KeyPrefix = &upper
			}
			if d := strings.TrimSpace(description); d != "" {
				payload.Description = &d
			}
			if par := strings.TrimSpace(parent); par != "" {
				pid, err := resolveProjectID(cmd, client, par)
				if err != nil {
					return err
				}
				payload.ParentID = &pid
			}
			if v := strings.TrimSpace(visibility); v != "" {
				vis, err := normalizeProjectVisibility(v)
				if err != nil {
					return err
				}
				payload.Visibility = &vis
			}
			if wf := strings.TrimSpace(workflow); wf != "" {
				w, err := resolveWorkflowByKeyOrID(cmd.Context(), client, wf)
				if err != nil {
					return err
				}
				payload.WorkflowID = &w.Id
			}
			if ls := strings.TrimSpace(labelSet); ls != "" {
				lsID, err := resolveLabelSetID(cmd.Context(), client, ls)
				if err != nil {
					return err
				}
				payload.LabelSetID = &lsID
			}
			if cmd.Flags().Changed("instructions") {
				inst := instructions
				payload.AgentInstructions = &inst
			}
			if cmd.Flags().Changed("implicit") {
				imp := implicit
				payload.IsImplicit = &imp
			}

			created, err := client.CreateProject(cmd.Context(), payload)
			if err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "projects")

			if bindDir {
				targetPath, err := config.DefaultBindTargetPath("")
				if err != nil {
					return fmt.Errorf("项目 %s 已创建，但解析当前目录失败: %w", created.Name, err)
				}
				projRef := preferredProjectRef(*created)
				if err := config.UpdateBindings(eff.ConfigDir, func(bf *config.BindingsFile) error {
					entry := bf.Bindings[targetPath]
					entry.Project = projRef
					entry.Disabled = false
					bf.Bindings[targetPath] = entry
					return nil
				}); err != nil {
					return fmt.Errorf("项目 %s 已创建，但写入目录绑定失败: %w", created.Name, err)
				}
			}

			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				return output.WriteJSON(out, created)
			case output.FormatYAML:
				return output.WriteYAML(out, created)
			default:
				_, err = fmt.Fprintf(out, "Created project %q (prefix: %s, id: %s)\n", created.Name, render.ProjectPrefix(*created), created.Id.String())
				return err
			}
		},
	}

	cmd.Flags().StringVarP(&prefix, "prefix", "k", "", "Project key prefix (e.g. ATLAS)")
	cmd.Flags().StringVar(&description, "description", "", "Optional project description")
	cmd.Flags().StringVar(&parent, "parent", "", "Parent project key, name, or UUID")
	cmd.Flags().StringVar(&visibility, "visibility", "", "Project visibility: Private|Shared|Workspace")
	cmd.Flags().StringVar(&workflow, "workflow", "", "Workflow template key, name, or UUID")
	cmd.Flags().StringVar(&labelSet, "label-set", "", "Label set template name or UUID")
	cmd.Flags().StringVar(&instructions, "instructions", "", "Issue-tracker agent instructions (Markdown)")
	cmd.Flags().BoolVar(&implicit, "implicit", false, "Mark project as implicit personal project")
	cmd.Flags().BoolVar(&bindDir, "bind", false, "Bind the current directory (or git root) to this project")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")
	return cmd
}

func newProjectUpdateCmd(profileFlag *string) *cobra.Command {
	var (
		name              string
		description       string
		prefix            string
		clearPrefix       bool
		visibility        string
		instructions      string
		clearInstructions bool
		implicit          bool
		outputFormat      string
	)

	cmd := &cobra.Command{
		Use:   "update <key-or-id>",
		Short: "Update project metadata, prefix, visibility, or agent instructions",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}
			if clearPrefix && cmd.Flags().Changed("prefix") {
				return fmt.Errorf("--prefix 与 --clear-prefix 不能同时使用")
			}
			if clearInstructions && cmd.Flags().Changed("instructions") {
				return fmt.Errorf("--instructions 与 --clear-instructions 不能同时使用")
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

			payload := api.UpdateProjectPayload{}
			changed := false
			if cmd.Flags().Changed("name") {
				n := strings.TrimSpace(name)
				if n == "" {
					return fmt.Errorf("项目名称不能为空")
				}
				payload.Name = &n
				changed = true
			}
			if cmd.Flags().Changed("description") {
				d := description
				payload.Description = &d
				changed = true
			}
			if cmd.Flags().Changed("prefix") {
				upper := strings.ToUpper(strings.TrimSpace(prefix))
				payload.KeyPrefix = &upper
				changed = true
			}
			if clearPrefix {
				v := true
				payload.ClearKeyPrefix = &v
				changed = true
			}
			if cmd.Flags().Changed("visibility") {
				vis, err := normalizeProjectVisibility(visibility)
				if err != nil {
					return err
				}
				payload.Visibility = &vis
				changed = true
			}
			if cmd.Flags().Changed("instructions") {
				inst := instructions
				payload.AgentInstructions = &inst
				changed = true
			}
			if clearInstructions {
				v := true
				payload.ClearAgentInstructions = &v
				changed = true
			}
			if cmd.Flags().Changed("implicit") {
				imp := implicit
				payload.IsImplicit = &imp
				changed = true
			}
			if !changed {
				return fmt.Errorf("未指定任何要更新的字段")
			}

			updated, err := client.UpdateProject(cmd.Context(), proj.Id, payload)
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
				_, err = fmt.Fprintf(out, "Updated project %q (prefix: %s, id: %s)\n", updated.Name, render.ProjectPrefix(*updated), updated.Id.String())
				return err
			}
		},
	}

	cmd.Flags().StringVar(&name, "name", "", "New project name")
	cmd.Flags().StringVar(&description, "description", "", "New project description")
	cmd.Flags().StringVar(&prefix, "prefix", "", "New project key prefix")
	cmd.Flags().BoolVar(&clearPrefix, "clear-prefix", false, "Clear project's own key prefix and inherit from parent")
	cmd.Flags().StringVar(&visibility, "visibility", "", "New project visibility: Private|Shared|Workspace")
	cmd.Flags().StringVar(&instructions, "instructions", "", "Set project agent instructions (Markdown)")
	cmd.Flags().BoolVar(&clearInstructions, "clear-instructions", false, "Clear project's own agent instructions")
	cmd.Flags().BoolVar(&implicit, "implicit", false, "Set whether project is implicit")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatTable), "Output format: table|json|yaml")
	return cmd
}

func newProjectUseCmd(profileFlag *string) *cobra.Command {
	var (
		profileDefault bool
		bindPath       string
	)
	cmd := &cobra.Command{
		Use:   "use <key-or-id>",
		Short: "Bind current directory to a project (or set profile default with --profile-default)",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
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
			projRef := preferredProjectRef(*proj)

			if profileDefault {
				cfg, err := config.Load(eff.ConfigDir)
				if err != nil {
					return err
				}
				if cfg.Profiles == nil {
					cfg.Profiles = map[string]config.Profile{}
				}
				p := cfg.Profiles[eff.ProfileName]
				if p.APIURL == "" {
					p.APIURL = eff.APIURL
				}
				p.DefaultProject = projRef
				cfg.Profiles[eff.ProfileName] = p
				if err := config.Save(eff.ConfigDir, cfg); err != nil {
					return err
				}
				_, err = fmt.Fprintf(cmd.OutOrStdout(), "Set default project for profile %q -> %s (%s)\n", eff.ProfileName, proj.Name, projRef)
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
			if err := config.UpdateBindings(eff.ConfigDir, func(bf *config.BindingsFile) error {
				entry := bf.Bindings[targetPath]
				entry.Project = projRef
				entry.Disabled = false
				bf.Bindings[targetPath] = entry
				return nil
			}); err != nil {
				return err
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Bound %s -> %s (%s)\n", targetPath, proj.Name, projRef)
			return err
		},
	}
	cmd.Flags().BoolVar(&profileDefault, "profile-default", false, "Save as profile.default_project instead of directory binding")
	cmd.Flags().StringVar(&bindPath, "path", "", "Directory path to bind (defaults to git root or cwd)")
	return cmd
}

func preferredProjectRef(p api.ProjectResponse) string {
	if p.KeyPrefix != nil && strings.TrimSpace(*p.KeyPrefix) != "" {
		return strings.TrimSpace(*p.KeyPrefix)
	}
	return p.Id.String()
}

func normalizeProjectVisibility(raw string) (api.ProjectVisibility, error) {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case "private":
		return api.Private, nil
	case "shared":
		return api.Shared, nil
	case "workspace", "public":
		return api.Workspace, nil
	default:
		return "", fmt.Errorf("无效的项目可见性 %q，可选值: Private|Shared|Workspace", raw)
	}
}

func resolveProjectByKeyOrID(ctx context.Context, client *api.AtlasClient, raw string) (*api.ProjectResponse, error) {
	projects, err := client.ListProjects(ctx)
	if err != nil {
		return nil, err
	}
	return matchProjectInList(projects, raw)
}

func matchProjectInList(projects []api.ProjectResponse, raw string) (*api.ProjectResponse, error) {
	trimmed := strings.TrimSpace(raw)
	if trimmed == "" {
		return nil, fmt.Errorf("项目标识不能为空")
	}
	if id, err := uuid.Parse(trimmed); err == nil {
		uid := openapi_types.UUID(id)
		for i := range projects {
			if projects[i].Id == uid {
				return &projects[i], nil
			}
		}
		return nil, fmt.Errorf("未找到 ID 为 %s 的项目", trimmed)
	}
	for i := range projects {
		if projects[i].KeyPrefix != nil && strings.EqualFold(strings.TrimSpace(*projects[i].KeyPrefix), trimmed) {
			return &projects[i], nil
		}
	}
	var nameMatches []api.ProjectResponse
	for _, p := range projects {
		if strings.EqualFold(strings.TrimSpace(p.Name), trimmed) {
			nameMatches = append(nameMatches, p)
		}
	}
	if len(nameMatches) == 1 {
		return &nameMatches[0], nil
	}
	if len(nameMatches) > 1 {
		ids := make([]string, 0, len(nameMatches))
		for _, p := range nameMatches {
			ids = append(ids, fmt.Sprintf("%s (%s)", p.Id.String(), render.ProjectPrefix(p)))
		}
		return nil, fmt.Errorf("存在多个同名项目 %q，请改用 UUID 或 KeyPrefix：%s", trimmed, strings.Join(ids, ", "))
	}
	return nil, fmt.Errorf("未找到匹配的项目 %q", raw)
}

func renderProjectDetail(out io.Writer, format output.Format, p *api.ProjectResponse, all []api.ProjectResponse) error {
	switch format {
	case output.FormatJSON:
		return output.WriteJSON(out, p)
	case output.FormatYAML:
		return output.WriteYAML(out, p)
	default:
		parentLabel := "-"
		if p.ParentId != nil {
			parentLabel = p.ParentId.String()
			for _, candidate := range all {
				if candidate.Id == *p.ParentId {
					parentLabel = fmt.Sprintf("%s (%s)", candidate.Name, render.ProjectPrefix(candidate))
					break
				}
			}
		}
		labelSetLabel := "-"
		if p.EffectiveLabelSetId != nil {
			labelSetLabel = p.EffectiveLabelSetId.String()
			if p.LabelSetId == nil {
				labelSetLabel += " (inherited)"
			}
		}
		wfLabel := fmt.Sprintf("%s (%s)", p.EffectiveWorkflow.Name, p.EffectiveWorkflow.Key)
		if p.WorkflowId == nil {
			wfLabel += " (inherited)"
		}

		ownPrefix := render.DerefOr(p.KeyPrefix, "(inherited)")
		effPrefix := render.ProjectPrefix(*p)

		var b strings.Builder
		fmt.Fprintf(&b, "Name: %s\n", p.Name)
		fmt.Fprintf(&b, "ID: %s\n", p.Id.String())
		fmt.Fprintf(&b, "KeyPrefix: %s\n", ownPrefix)
		fmt.Fprintf(&b, "EffectivePrefix: %s\n", effPrefix)
		fmt.Fprintf(&b, "Path: %s\n", render.OrDash(p.Path))
		fmt.Fprintf(&b, "Parent: %s\n", parentLabel)
		fmt.Fprintf(&b, "Visibility: %s\n", p.Visibility)
		fmt.Fprintf(&b, "EffectiveWorkflow: %s\n", wfLabel)
		fmt.Fprintf(&b, "EffectiveLabelSet: %s\n", labelSetLabel)
		fmt.Fprintf(&b, "Tasks: %d\n", p.TaskCount)
		if p.Description != nil && strings.TrimSpace(*p.Description) != "" {
			fmt.Fprintf(&b, "Description: %s\n", strings.TrimSpace(*p.Description))
		}
		if p.AgentInstructions != nil && strings.TrimSpace(*p.AgentInstructions) != "" {
			fmt.Fprintf(&b, "\n## AgentInstructions (Own)\n%s\n", strings.TrimSpace(*p.AgentInstructions))
		}
		if p.EffectiveAgentInstructions != nil && strings.TrimSpace(*p.EffectiveAgentInstructions) != "" {
			fmt.Fprintf(&b, "\n## EffectiveAgentInstructions\n%s\n", strings.TrimSpace(*p.EffectiveAgentInstructions))
		}
		_, err := io.WriteString(out, b.String())
		return err
	}
}
