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

// APIError 统一映射后端 ApiErrorResponse(code, error) 与 HTTP 状态码。
type APIError struct {
	StatusCode int
	Code       string
	Message    string
}

func (e *APIError) Error() string {
	if e.Code != "" && e.Message != "" {
		return fmt.Sprintf("HTTP %d (%s): %s", e.StatusCode, e.Code, e.Message)
	}
	if e.Message != "" {
		return fmt.Sprintf("HTTP %d: %s", e.StatusCode, e.Message)
	}
	return fmt.Sprintf("HTTP %d", e.StatusCode)
}

// AtlasClient 封装生成的 ClientWithResponses，统一处理 Bearer 认证头与错误映射。
type AtlasClient struct {
	raw *ClientWithResponses
}

// NewAtlasClient 创建指向指定 NoaAtlas API 基址的类型化客户端。
func NewAtlasClient(baseURL, token string, httpClient *http.Client) (*AtlasClient, error) {
	trimmedURL := strings.TrimRight(strings.TrimSpace(baseURL), "/")
	if trimmedURL == "" {
		return nil, fmt.Errorf("未指定 API 服务地址，请设置 ATLAS_API_URL 环境变量")
	}

	opts := []ClientOption{}
	if httpClient != nil {
		opts = append(opts, WithHTTPClient(httpClient))
	}
	if trimmedToken := strings.TrimSpace(token); trimmedToken != "" {
		opts = append(opts, WithRequestEditorFn(func(_ context.Context, req *http.Request) error {
			req.Header.Set("Authorization", "Bearer "+trimmedToken)
			return nil
		}))
	}

	raw, err := NewClientWithResponses(trimmedURL, opts...)
	if err != nil {
		return nil, err
	}

	return &AtlasClient{raw: raw}, nil
}

// Raw 返回底层 oapi-codegen 生成的 ClientWithResponses 供高级或后续命令复用。
func (c *AtlasClient) Raw() *ClientWithResponses {
	return c.raw
}

// GetMe 获取当前认证主体信息。
func (c *AtlasClient) GetMe(ctx context.Context) (*PrincipalContext, error) {
	resp, err := c.raw.GetMeWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的 /api/me 响应")
	}
	return resp.JSON200, nil
}

// ListProjects 获取当前主体可访问的项目列表。
func (c *AtlasClient) ListProjects(ctx context.Context) ([]ProjectResponse, error) {
	resp, err := c.raw.ListProjectsWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []ProjectResponse{}, nil
	}
	return *resp.JSON200, nil
}

// ListWorkflows 获取工作流定义列表。
func (c *AtlasClient) ListWorkflows(ctx context.Context) ([]WorkflowResponse, error) {
	resp, err := c.raw.ListWorkflowsWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []WorkflowResponse{}, nil
	}
	return *resp.JSON200, nil
}

// ListTasks 按筛选条件获取任务列表。
func (c *AtlasClient) ListTasks(ctx context.Context, params *ListTasksParams) ([]TaskListItemResponse, error) {
	resp, err := c.raw.ListTasksWithResponse(ctx, params)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []TaskListItemResponse{}, nil
	}
	return *resp.JSON200, nil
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
	ProjectID           *openapi_types.UUID `json:"projectId,omitempty"`
	ProjectKey          *string             `json:"projectKey,omitempty"`
	Title               string              `json:"title"`
	DescriptionMd       *string             `json:"descriptionMd,omitempty"`
	Emoji               *string             `json:"emoji,omitempty"`
	StateID             *openapi_types.UUID `json:"stateId,omitempty"`
	InitialCategory     *string             `json:"initialCategory,omitempty"`
	Priority            *string             `json:"priority,omitempty"`
	ParentTaskID        *openapi_types.UUID `json:"parentTaskId,omitempty"`
	AssigneePrincipalID *openapi_types.UUID `json:"assigneePrincipalId,omitempty"`
	CycleID             *openapi_types.UUID `json:"cycleId,omitempty"`
}

// CreateTask 创建新任务。
func (c *AtlasClient) CreateTask(ctx context.Context, payload CreateTaskPayload) (*TaskDetailResponse, error) {
	data, err := json.Marshal(payload)
	if err != nil {
		return nil, err
	}
	resp, err := c.raw.CreateTaskWithBodyWithResponse(ctx, "application/json", bytes.NewReader(data))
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
	resp, err := c.raw.AddTaskCommentWithResponse(ctx, idOrKey, body)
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

// ListPrincipals 获取可选的指派主体（用户/Agent/组）列表。
func (c *AtlasClient) ListPrincipals(ctx context.Context) ([]PrincipalItemResponse, error) {
	resp, err := c.raw.ListPrincipalsWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []PrincipalItemResponse{}, nil
	}
	return *resp.JSON200, nil
}

// UnionString 安全解析 oapi-codegen 可空枚举 union 字段为字符串。
func UnionString(v any) string {
	data, err := json.Marshal(v)
	if err != nil || len(data) == 0 || string(data) == "null" {
		return ""
	}
	var s string
	if err := json.Unmarshal(data, &s); err == nil {
		return s
	}
	return strings.Trim(string(data), `"`)
}

// CreateCliAuthRequest 创建轻量 CLI PKCE 授权请求。
func (c *AtlasClient) CreateCliAuthRequest(ctx context.Context, body CreateCliAuthRequestDto) (*CliAuthRequestCreatedDto, error) {
	resp, err := c.raw.CreateCliAuthRequestWithResponse(ctx, body)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON201 == nil {
		return nil, fmt.Errorf("服务端返回空的授权请求响应")
	}
	return resp.JSON201, nil
}

// ExchangeCliAuthCode 凭一次性 CLI Exchange Code 与 PKCE code_verifier 兑换双 Token。
func (c *AtlasClient) ExchangeCliAuthCode(ctx context.Context, body CliTokenExchangeRequestDto) (*AuthSessionResponse, error) {
	resp, err := c.raw.ExchangeCliAuthCodeWithResponse(ctx, body)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的令牌兑换响应")
	}
	return resp.JSON200, nil
}

// RefreshSession 使用 Refresh Token 轮转获取新的双 Token 会话。
func (c *AtlasClient) RefreshSession(ctx context.Context, refreshToken string) (*AuthSessionResponse, error) {
	resp, err := c.raw.RefreshSessionWithResponse(ctx, RefreshRequest{RefreshToken: refreshToken})
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的刷新响应")
	}
	return resp.JSON200, nil
}

// LogoutSession 撤销服务端指定的 Refresh Token Family。
func (c *AtlasClient) LogoutSession(ctx context.Context, refreshToken string) error {
	var body LogoutRequest
	if trimmed := strings.TrimSpace(refreshToken); trimmed != "" {
		body.RefreshToken = &trimmed
	}
	payload, err := json.Marshal(body)
	if err != nil {
		return err
	}
	resp, err := c.raw.LogoutSessionWithBodyWithResponse(ctx, "application/json", bytes.NewReader(payload))
	if err != nil {
		return err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return parseAPIError(resp.StatusCode(), resp.Body)
	}
	return nil
}

func parseAPIError(statusCode int, body []byte) *APIError {
	var parsed ApiErrorResponse
	if len(body) > 0 && json.Unmarshal(body, &parsed) == nil && (parsed.Code != "" || parsed.Error != "") {
		return &APIError{
			StatusCode: statusCode,
			Code:       parsed.Code,
			Message:    parsed.Error,
		}
	}

	msg := strings.TrimSpace(string(body))
	if msg == "" {
		msg = http.StatusText(statusCode)
	}
	return &APIError{
		StatusCode: statusCode,
		Message:    msg,
	}
}
