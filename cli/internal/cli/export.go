package cli

import (
	"context"
	"fmt"
	"os"
	"path/filepath"
	"regexp"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/taskdoc"
)

var taskKeyLikeRe = regexp.MustCompile(`^[A-Za-z][A-Za-z0-9_]*-\d+$`)

func newExportCmd(profileFlag *string) *cobra.Command {
	var (
		toPath  string
		project string
		view    string
	)

	cmd := &cobra.Command{
		Use:   "export [KEY|project|view]",
		Short: "Export a task, project, or saved view as Markdown with YAML frontmatter",
		Args:  cobra.MaximumNArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			toPath = strings.TrimSpace(toPath)
			if toPath == "" {
				return fmt.Errorf("请使用 --to <file|dir> 指定导出目标路径")
			}

			project = strings.TrimSpace(project)
			view = strings.TrimSpace(view)
			if project != "" && view != "" {
				return fmt.Errorf("--project 与 --view 不能同时指定")
			}

			var target string
			if len(args) == 1 {
				target = strings.TrimSpace(args[0])
			}
			if project == "" && view == "" && target == "" {
				return fmt.Errorf("请指定要导出的任务 Key、项目或视图名称")
			}

			client, err := resolveClient(*profileFlag)
			if err != nil {
				return err
			}
			ctx := cmd.Context()

			switch {
			case project != "":
				proj, err := findProject(ctx, client, project)
				if err != nil {
					return err
				}
				return exportProject(cmd, client, proj, toPath)
			case view != "":
				sv, err := findView(ctx, client, view)
				if err != nil {
					return err
				}
				return exportView(cmd, client, sv, toPath)
			default:
				return exportAuto(cmd, client, target, toPath)
			}
		},
	}

	cmd.Flags().StringVar(&toPath, "to", "", "Destination .md file (single task) or directory (single/batch)")
	cmd.Flags().StringVar(&project, "project", "", "Export all tasks in the specified project (prefix, name, or ID)")
	cmd.Flags().StringVar(&view, "view", "", "Export all tasks matching the specified saved view (name or ID)")
	return cmd
}

func exportAuto(cmd *cobra.Command, client *api.AtlasClient, target, toPath string) error {
	ctx := cmd.Context()

	// 形如 PROJ-42 或 UUID 的输入优先按单条任务解析。
	if taskKeyLikeRe.MatchString(target) {
		task, err := client.GetTask(ctx, target)
		if err == nil {
			return exportSingleTask(cmd, client, task, toPath)
		}
	}

	proj, projErr := tryFindProject(ctx, client, target)
	if projErr != nil {
		return projErr
	}
	sv, viewErr := tryFindView(ctx, client, target)
	if viewErr != nil {
		return viewErr
	}

	if proj != nil && sv != nil {
		return fmt.Errorf("名称 %q 同时匹配项目与视图，请使用 --project 或 --view 消歧", target)
	}
	if proj != nil {
		return exportProject(cmd, client, proj, toPath)
	}
	if sv != nil {
		return exportView(cmd, client, sv, toPath)
	}

	// 回退按任务 Key/ID 查询（支持短 key 或别名）。
	task, err := client.GetTask(ctx, target)
	if err != nil {
		return fmt.Errorf("未找到与 %q 匹配的任务、项目或视图: %w", target, err)
	}
	return exportSingleTask(cmd, client, task, toPath)
}

func exportSingleTask(cmd *cobra.Command, client *api.AtlasClient, task *api.TaskDetailResponse, toPath string) error {
	data, err := renderTaskDetailMarkdown(cmd.Context(), client, task)
	if err != nil {
		return err
	}

	dest := toPath
	if isDirDestination(toPath) {
		if err := os.MkdirAll(toPath, 0o755); err != nil {
			return fmt.Errorf("创建导出目录 %s 失败: %w", toPath, err)
		}
		dest = filepath.Join(toPath, safeTaskFilename(task.DisplayKey))
	} else {
		if err := os.MkdirAll(filepath.Dir(toPath), 0o755); err != nil {
			return fmt.Errorf("创建导出父目录失败: %w", err)
		}
	}

	if err := os.WriteFile(dest, data, 0o644); err != nil {
		return fmt.Errorf("写入导出文件 %s 失败: %w", dest, err)
	}
	_, err = fmt.Fprintf(cmd.OutOrStdout(), "Exported %s to %s\n", task.DisplayKey, dest)
	return err
}

func exportProject(cmd *cobra.Command, client *api.AtlasClient, proj *api.ProjectResponse, toDir string) error {
	id := proj.Id
	tasks, err := client.ListTasks(cmd.Context(), &api.ListTasksParams{ProjectId: &id})
	if err != nil {
		return err
	}
	return exportTaskBatch(cmd, client, tasks, toDir, fmt.Sprintf("project %s", projectPrefix(*proj)))
}

func exportView(cmd *cobra.Command, client *api.AtlasClient, sv *api.SavedViewResponse, toDir string) error {
	params := &api.ListTasksParams{}
	if jql := strings.TrimSpace(sv.Jql); jql != "" {
		params.Jql = &jql
	}
	tasks, err := client.ListTasks(cmd.Context(), params)
	if err != nil {
		return err
	}
	return exportTaskBatch(cmd, client, tasks, toDir, fmt.Sprintf("view %s", sv.Name))
}

func exportTaskBatch(cmd *cobra.Command, client *api.AtlasClient, items []api.TaskListItemResponse, toDir, label string) error {
	if info, err := os.Stat(toDir); err == nil && !info.IsDir() {
		return fmt.Errorf("批量导出目标 %s 已存在且不是目录", toDir)
	}
	if err := os.MkdirAll(toDir, 0o755); err != nil {
		return fmt.Errorf("创建导出目录 %s 失败: %w", toDir, err)
	}

	ctx := cmd.Context()
	for _, item := range items {
		detail, err := client.GetTask(ctx, item.DisplayKey)
		if err != nil {
			return fmt.Errorf("拉取任务 %s 详情失败: %w", item.DisplayKey, err)
		}
		data, err := renderTaskDetailMarkdown(ctx, client, detail)
		if err != nil {
			return fmt.Errorf("渲染任务 %s Markdown 失败: %w", item.DisplayKey, err)
		}
		dest := filepath.Join(toDir, safeTaskFilename(detail.DisplayKey))
		if err := os.WriteFile(dest, data, 0o644); err != nil {
			return fmt.Errorf("写入导出文件 %s 失败: %w", dest, err)
		}
	}

	noun := "tasks"
	if len(items) == 1 {
		noun = "task"
	}
	_, err := fmt.Fprintf(cmd.OutOrStdout(), "Exported %d %s from %s to %s\n", len(items), noun, label, toDir)
	return err
}

func renderTaskDetailMarkdown(ctx context.Context, client *api.AtlasClient, task *api.TaskDetailResponse) ([]byte, error) {
	doc := taskDetailToDoc(ctx, client, task)
	doc.Body = appendCommentsSection(doc.Body, extractComments(task.Activities))
	return taskdoc.Render(doc)
}

func renderTaskListMarkdown(items []api.TaskListItemResponse) ([]byte, error) {
	var b strings.Builder
	for i, item := range items {
		doc := taskdoc.Document{
			Key:      item.DisplayKey,
			Title:    item.Title,
			State:    item.StateName,
			Category: string(item.StateCategory),
			Priority: string(item.Priority),
			Assignee: derefOr(item.AssigneeName, ""),
			Project:  derefOr(item.ProjectPrefix, ""),
			Emoji:    derefOr(item.Emoji, ""),
			Body:     derefOr(item.DescriptionMd, ""),
		}
		rendered, err := taskdoc.Render(doc)
		if err != nil {
			return nil, err
		}
		if i > 0 {
			b.WriteByte('\n')
		}
		b.Write(rendered)
	}
	return []byte(b.String()), nil
}

func extractComments(activities []api.TaskActivityResponse) []api.TaskActivityResponse {
	var comments []api.TaskActivityResponse
	for _, a := range activities {
		if a.Action == "comment" || a.Action == "commented" || (a.DetailMd != nil && strings.TrimSpace(*a.DetailMd) != "") {
			comments = append(comments, a)
		}
	}
	return comments
}

func appendCommentsSection(body string, comments []api.TaskActivityResponse) string {
	if len(comments) == 0 {
		return body
	}
	var b strings.Builder
	trimmed := strings.TrimSpace(body)
	if trimmed != "" {
		b.WriteString(trimmed)
		b.WriteString("\n\n")
	}
	b.WriteString("## Comments\n")
	for _, c := range comments {
		ts := c.CreatedAt.Format("2006-01-02 15:04")
		text := ""
		if c.DetailMd != nil {
			text = strings.TrimSpace(*c.DetailMd)
		}
		fmt.Fprintf(&b, "\n### %s (%s)\n\n%s\n", c.ActorName, ts, text)
	}
	return strings.TrimSpace(b.String())
}

func isDirDestination(p string) bool {
	if strings.HasSuffix(p, "/") || strings.HasSuffix(p, string(os.PathSeparator)) {
		return true
	}
	info, err := os.Stat(p)
	return err == nil && info.IsDir()
}

func safeTaskFilename(key string) string {
	s := strings.TrimSpace(key)
	s = strings.ReplaceAll(s, "/", "-")
	s = strings.ReplaceAll(s, "\\", "-")
	if s == "" {
		s = "task"
	}
	return s + ".md"
}

func findProject(ctx context.Context, client *api.AtlasClient, raw string) (*api.ProjectResponse, error) {
	proj, err := tryFindProject(ctx, client, raw)
	if err != nil {
		return nil, err
	}
	if proj == nil {
		return nil, fmt.Errorf("未找到项目 %q", raw)
	}
	return proj, nil
}

func tryFindProject(ctx context.Context, client *api.AtlasClient, raw string) (*api.ProjectResponse, error) {
	projects, err := client.ListProjects(ctx)
	if err != nil {
		return nil, err
	}
	trimmed := strings.TrimSpace(raw)
	if id, parseErr := uuid.Parse(trimmed); parseErr == nil {
		u := openapi_types.UUID(id)
		for i := range projects {
			if projects[i].Id == u {
				return &projects[i], nil
			}
		}
		return nil, nil
	}
	lower := strings.ToLower(trimmed)
	for i := range projects {
		if strings.ToLower(projectPrefix(projects[i])) == lower {
			return &projects[i], nil
		}
	}
	for i := range projects {
		if strings.ToLower(projects[i].Name) == lower {
			return &projects[i], nil
		}
	}
	return nil, nil
}

func findView(ctx context.Context, client *api.AtlasClient, raw string) (*api.SavedViewResponse, error) {
	sv, err := tryFindView(ctx, client, raw)
	if err != nil {
		return nil, err
	}
	if sv == nil {
		return nil, fmt.Errorf("未找到视图 %q", raw)
	}
	return sv, nil
}

func tryFindView(ctx context.Context, client *api.AtlasClient, raw string) (*api.SavedViewResponse, error) {
	views, err := client.ListViews(ctx)
	if err != nil {
		return nil, err
	}
	trimmed := strings.TrimSpace(raw)
	if id, parseErr := uuid.Parse(trimmed); parseErr == nil {
		u := openapi_types.UUID(id)
		for i := range views {
			if views[i].Id == u {
				return &views[i], nil
			}
		}
		return nil, nil
	}
	lower := strings.ToLower(trimmed)
	for i := range views {
		if strings.ToLower(views[i].Name) == lower {
			return &views[i], nil
		}
	}
	return nil, nil
}
