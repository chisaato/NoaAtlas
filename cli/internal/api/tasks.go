package api

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"strings"

	openapi_types "github.com/oapi-codegen/runtime/types"
)

// ListTasksPage 按筛选条件获取单页任务列表及游标分页元数据。
func (c *AtlasClient) ListTasksPage(ctx context.Context, params *ListTasksParams) (*TaskListPageResponse, error) {
	resp, err := c.raw.ListTasksWithResponse(ctx, params)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return &TaskListPageResponse{Items: []TaskListItemResponse{}}, nil
	}
	if resp.JSON200.Items == nil {
		resp.JSON200.Items = []TaskListItemResponse{}
	}
	return resp.JSON200, nil
}

// ListTasks 按筛选条件获取单页任务列表条目。
func (c *AtlasClient) ListTasks(ctx context.Context, params *ListTasksParams) ([]TaskListItemResponse, error) {
	page, err := c.ListTasksPage(ctx, params)
	if err != nil {
		return nil, err
	}
	return page.Items, nil
}

// ListAllTasks 自动循环游标翻页拉取全部匹配任务。
func (c *AtlasClient) ListAllTasks(ctx context.Context, params *ListTasksParams) ([]TaskListItemResponse, error) {
	var pageParams ListTasksParams
	if params != nil {
		pageParams = *params
	}
	if pageParams.Limit == nil || *pageParams.Limit <= 0 {
		defaultPageSize := int32(100)
		pageParams.Limit = &defaultPageSize
	}

	all := make([]TaskListItemResponse, 0)
	seenCursors := make(map[string]struct{})

	for {
		page, err := c.ListTasksPage(ctx, &pageParams)
		if err != nil {
			return nil, err
		}
		all = append(all, page.Items...)

		if !page.HasMore || page.NextCursor == nil {
			break
		}
		next := strings.TrimSpace(*page.NextCursor)
		if next == "" {
			break
		}
		if _, dup := seenCursors[next]; dup {
			return nil, fmt.Errorf("分页游标重复，已中止拉取以防止死循环")
		}
		seenCursors[next] = struct{}{}
		pageParams.Cursor = &next
	}

	return all, nil
}

// GetTask 获取单条任务详情（含正文、关联与活动/评论）。
func (c *AtlasClient) GetTask(ctx context.Context, idOrKey string) (*TaskDetailResponse, error) {
	resp, err := c.raw.GetTaskWithResponse(ctx, idOrKey)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的任务详情响应")
	}
	return resp.JSON200, nil
}

// CreateTaskPayload 封装创建任务的可选字段，避免生成类型的 union 零值污染 JSON。
type CreateTaskPayload struct {
	ProjectID           *openapi_types.UUID  `json:"projectId,omitempty"`
	ProjectKey          *string              `json:"projectKey,omitempty"`
	Title               string               `json:"title"`
	DescriptionMd       *string              `json:"descriptionMd,omitempty"`
	Emoji               *string              `json:"emoji,omitempty"`
	StateID             *openapi_types.UUID  `json:"stateId,omitempty"`
	InitialCategory     *string              `json:"initialCategory,omitempty"`
	Priority            *string              `json:"priority,omitempty"`
	ParentTaskID        *openapi_types.UUID  `json:"parentTaskId,omitempty"`
	AssigneePrincipalID *openapi_types.UUID  `json:"assigneePrincipalId,omitempty"`
	CycleID             *openapi_types.UUID  `json:"cycleId,omitempty"`
	LabelIDs            []openapi_types.UUID `json:"labelIds,omitempty"`
}

// CreateTask 创建新任务。
func (c *AtlasClient) CreateTask(ctx context.Context, payload CreateTaskPayload) (*TaskDetailResponse, error) {
	data, err := json.Marshal(payload)
	if err != nil {
		return nil, err
	}
	resp, err := c.raw.CreateTaskWithBodyWithResponse(ctx, nil, "application/json", bytes.NewReader(data))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的创建任务响应")
	}
	return resp.JSON200, nil
}

// PatchTask 仅提交 patch map 中包含的字段更新任务。
func (c *AtlasClient) PatchTask(ctx context.Context, idOrKey string, patch map[string]any) (*TaskDetailResponse, error) {
	data, err := json.Marshal(patch)
	if err != nil {
		return nil, err
	}
	resp, err := c.raw.UpdateTaskWithBodyWithResponse(ctx, idOrKey, "application/json", bytes.NewReader(data))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的任务更新响应")
	}
	return resp.JSON200, nil
}

// AddTaskComment 向指定任务发表评论。
func (c *AtlasClient) AddTaskComment(ctx context.Context, idOrKey, contentMd string, isAgentSummary bool) (*TaskCommentResponse, error) {
	body := AddCommentRequest{
		ContentMd: contentMd,
	}
	if isAgentSummary {
		v := true
		body.IsAgentSummary = &v
	}
	resp, err := c.raw.AddTaskCommentWithResponse(ctx, idOrKey, nil, body)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的评论响应")
	}
	return resp.JSON200, nil
}

// ListCycles 获取周期（Cycle）列表。
func (c *AtlasClient) ListCycles(ctx context.Context) ([]CycleResponse, error) {
	resp, err := c.raw.ListCyclesWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []CycleResponse{}, nil
	}
	return *resp.JSON200, nil
}

// AddTaskToCycle 将任务加入指定周期。
func (c *AtlasClient) AddTaskToCycle(ctx context.Context, cycleID openapi_types.UUID, taskIDOrKey string) error {
	resp, err := c.raw.AddTaskToCycleWithResponse(ctx, cycleID, AddTaskToCycleRequest{TaskIdOrKey: taskIDOrKey})
	if err != nil {
		return err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return parseAPIError(resp.StatusCode(), resp.Body)
	}
	return nil
}

// RemoveTaskFromCycle 将任务从指定周期移除。
func (c *AtlasClient) RemoveTaskFromCycle(ctx context.Context, cycleID openapi_types.UUID, taskIDOrKey string) error {
	resp, err := c.raw.RemoveTaskFromCycleWithResponse(ctx, cycleID, taskIDOrKey)
	if err != nil {
		return err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return parseAPIError(resp.StatusCode(), resp.Body)
	}
	return nil
}

// ListViews 获取保存的视图（Saved View）列表。
func (c *AtlasClient) ListViews(ctx context.Context) ([]SavedViewResponse, error) {
	resp, err := c.raw.ListViewsWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []SavedViewResponse{}, nil
	}
	return *resp.JSON200, nil
}

// ListLinkTypes 获取任务关联类型定义列表。
func (c *AtlasClient) ListLinkTypes(ctx context.Context, includeDisabled bool) ([]TaskLinkTypeResponse, error) {
	var params *ListLinkTypesParams
	if includeDisabled {
		v := true
		params = &ListLinkTypesParams{IncludeDisabled: &v}
	}
	resp, err := c.raw.ListLinkTypesWithResponse(ctx, params)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []TaskLinkTypeResponse{}, nil
	}
	return *resp.JSON200, nil
}

// GetStarMap 获取星图（任务依赖 DAG）节点与边集合。
func (c *AtlasClient) GetStarMap(ctx context.Context, params *GetStarMapConstellationParams) (*StarMapConstellationResponse, error) {
	resp, err := c.raw.GetStarMapConstellationWithResponse(ctx, params)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return &StarMapConstellationResponse{}, nil
	}
	return resp.JSON200, nil
}

// AddTaskLinkPayload 封装创建任务关联的请求体，避免可空枚举 union 零值污染 JSON。
type AddTaskLinkPayload struct {
	TargetIDOrKey string `json:"targetIdOrKey"`
	LinkTypeKey   string `json:"linkTypeKey,omitempty"`
	LinkType      string `json:"linkType,omitempty"`
	Direction     string `json:"direction,omitempty"`
}

// AddTaskLink 建立任务之间的关联关系。
func (c *AtlasClient) AddTaskLink(ctx context.Context, idOrKey string, payload AddTaskLinkPayload) (*TaskLinkResponse, error) {
	data, err := json.Marshal(payload)
	if err != nil {
		return nil, err
	}
	resp, err := c.raw.AddTaskLinkWithBodyWithResponse(ctx, idOrKey, "application/json", bytes.NewReader(data))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的关联响应")
	}
	return resp.JSON200, nil
}

// RemoveTaskLink 移除任务之间的关联关系。
func (c *AtlasClient) RemoveTaskLink(ctx context.Context, idOrKey string, params *RemoveTaskLinkParams) error {
	resp, err := c.raw.RemoveTaskLinkWithResponse(ctx, idOrKey, params)
	if err != nil {
		return err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return parseAPIError(resp.StatusCode(), resp.Body)
	}
	return nil
}

// JqlValidationResult 统一封装 POST /api/jql/validate 的合法响应（200）与语法错误响应（400）。
type JqlValidationResult struct {
	Valid  bool     `json:"valid"`
	Error  string   `json:"error,omitempty"`
	Code   string   `json:"code,omitempty"`
	Line   int32    `json:"line,omitempty"`
	Column int32    `json:"column,omitempty"`
	Fields []string `json:"fields,omitempty"`
}

// ValidateJql 调用后端 POST /api/jql/validate 校验 JQL 语法。
// 200 返回 Valid=true；400 返回 Valid=false 及 Error/Line/Column；网络或 5xx 等异常返回 error。
func (c *AtlasClient) ValidateJql(ctx context.Context, jql string) (*JqlValidationResult, error) {
	q := jql
	resp, err := c.raw.ValidateJqlWithResponse(ctx, ValidateJqlRequest{Jql: &q})
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() == http.StatusOK {
		if resp.JSON200 != nil {
			return &JqlValidationResult{
				Valid:  resp.JSON200.Valid,
				Fields: resp.JSON200.Fields,
			}, nil
		}
		return &JqlValidationResult{Valid: true}, nil
	}
	if resp.StatusCode() == http.StatusBadRequest {
		if resp.JSON400 != nil {
			return &JqlValidationResult{
				Valid:  false,
				Error:  resp.JSON400.Error,
				Code:   resp.JSON400.Code,
				Line:   resp.JSON400.Line,
				Column: resp.JSON400.Column,
				Fields: resp.JSON400.Fields,
			}, nil
		}
		var parsed JqlValidationErrorResponse
		if len(resp.Body) > 0 && json.Unmarshal(resp.Body, &parsed) == nil && parsed.Error != "" {
			return &JqlValidationResult{
				Valid:  false,
				Error:  parsed.Error,
				Code:   parsed.Code,
				Line:   parsed.Line,
				Column: parsed.Column,
				Fields: parsed.Fields,
			}, nil
		}
		apiErr := parseAPIError(resp.StatusCode(), resp.Body)
		return &JqlValidationResult{
			Valid: false,
			Error: apiErr.Message,
			Code:  apiErr.Code,
		}, nil
	}
	return nil, parseAPIError(resp.StatusCode(), resp.Body)
}
