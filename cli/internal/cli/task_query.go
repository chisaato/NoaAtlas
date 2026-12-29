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
	"noa-atlas/cli/internal/output"
)

type taskQueryOptions struct {
	outputFormat string
	project      string
	allProjects  bool
	jql          string
	labels       []string
	category     string
	readyOnly    bool
	cycle        string
	keyword      string
	limit        int
	cursor       string
	all          bool
	fields       string
}

// TaskQueryRunner 封装任务列表的筛选构建、游标分页（--limit/--cursor/--all）、字段投影与分页提示输出。
type TaskQueryRunner struct {
	Client *api.AtlasClient
	Out    io.Writer
	ErrOut io.Writer
}

// Run 执行任务列表查询并按指定格式渲染到 Out，必要时在 ErrOut 输出续翻提示。
func (r TaskQueryRunner) Run(ctx context.Context, opts taskQueryOptions) error {
	format, err := output.ParseFormat(opts.outputFormat)
	if err != nil {
		return err
	}
	if opts.limit < 0 {
		return fmt.Errorf("--limit 不能为负数（当前: %d）", opts.limit)
	}
	cursor := strings.TrimSpace(opts.cursor)
	if opts.all && cursor != "" {
		return fmt.Errorf("--all 与 --cursor 不能同时使用")
	}
	selectedFields, err := render.ParseTaskFields(opts.fields)
	if err != nil {
		return err
	}
	labelJql, err := BuildLabelFilterJQL(opts.labels)
	if err != nil {
		return err
	}
	opts.jql = CombineJQL(opts.jql, labelJql)

	params := &api.ListTasksParams{}
	if p := strings.TrimSpace(opts.project); p != "" {
		if id, err := uuid.Parse(p); err == nil {
			params.ProjectId = (*openapi_types.UUID)(&id)
		} else if proj, err := resolveProjectByKeyOrID(ctx, r.Client, p); err == nil && proj != nil && (proj.KeyPrefix == nil || strings.TrimSpace(*proj.KeyPrefix) == "") {
			id := proj.Id
			params.ProjectId = &id
		} else {
			upper := strings.ToUpper(p)
			params.ProjectKey = &upper
		}
	}
	if j := strings.TrimSpace(opts.jql); j != "" {
		params.Jql = &j
	}
	if c := strings.TrimSpace(opts.category); c != "" {
		cat, err := normalizeCategory(c)
		if err != nil {
			return err
		}
		sc := api.StateCategory(cat)
		params.Category = &sc
	}
	if opts.readyOnly {
		v := true
		params.ReadyOnly = &v
	}
	if cyc := strings.TrimSpace(opts.cycle); cyc != "" {
		cycleID, err := resolveCycleID(ctx, r.Client, cyc)
		if err != nil {
			return err
		}
		params.CycleId = &cycleID
	}
	if q := strings.TrimSpace(opts.keyword); q != "" {
		params.Q = &q
	}
	if cursor != "" {
		params.Cursor = &cursor
	}

	var page *api.TaskListPageResponse
	if opts.all {
		allTasks, err := r.Client.ListAllTasks(ctx, params)
		if err != nil {
			return err
		}
		if opts.limit > 0 && len(allTasks) > opts.limit {
			allTasks = allTasks[:opts.limit]
		}
		page = &api.TaskListPageResponse{
			Items:      allTasks,
			HasMore:    false,
			NextCursor: nil,
		}
	} else {
		if opts.limit > 0 {
			l := int32(opts.limit)
			params.Limit = &l
		}
		page, err = r.Client.ListTasksPage(ctx, params)
		if err != nil {
			return err
		}
		if opts.limit > 0 && len(page.Items) > opts.limit {
			page.Items = page.Items[:opts.limit]
		}
	}

	if len(selectedFields) > 0 {
		if err := render.RenderProjectedTasks(r.Out, format, page, selectedFields); err != nil {
			return err
		}
	} else {
		if err := render.RenderTasks(r.Out, format, page, renderTaskListMarkdown); err != nil {
			return err
		}
	}

	if format != output.FormatJSON && format != output.FormatYAML {
		render.WriteTaskPaginationNotice(r.ErrOut, page)
	}
	return nil
}

func executeTaskListQuery(cmd *cobra.Command, profileFlag string, opts taskQueryOptions) error {
	// 提前校验纯参数错误，避免无效参数触发客户端配置/网络初始化。
	if _, err := output.ParseFormat(opts.outputFormat); err != nil {
		return err
	}
	if opts.limit < 0 {
		return fmt.Errorf("--limit 不能为负数（当前: %d）", opts.limit)
	}
	if opts.all && strings.TrimSpace(opts.cursor) != "" {
		return fmt.Errorf("--all 与 --cursor 不能同时使用")
	}
	if _, err := render.ParseTaskFields(opts.fields); err != nil {
		return err
	}
	labelJql, err := BuildLabelFilterJQL(opts.labels)
	if err != nil {
		return err
	}
	opts.jql = CombineJQL(opts.jql, labelJql)
	opts.labels = nil

	eff, projCtx, err := resolveEffectiveAndProjectContext(cmd, profileFlag, opts.project)
	if err != nil {
		return err
	}
	if !opts.allProjects && strings.TrimSpace(opts.project) == "" && !jqlHasExplicitProjectFilter(opts.jql) && projCtx.Project != "" {
		opts.project = projCtx.Project
	}

	client, err := newClientFromEffectiveWithDefaultStore(eff)
	if err != nil {
		return err
	}
	runner := TaskQueryRunner{
		Client: client,
		Out:    cmd.OutOrStdout(),
		ErrOut: cmd.ErrOrStderr(),
	}
	if err := runner.Run(cmd.Context(), opts); err != nil {
		return err
	}
	maybePrintContextHint(cmd, profileFlag, opts.outputFormat, opts.project)
	return nil
}
