package api

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"mime/multipart"
	"net/http"
	"os"
	"path/filepath"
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

// WorkspaceHeaderName 是向后端传递当前工作区上下文（UUID）的 HTTP 请求头名。
const WorkspaceHeaderName = "X-Workspace-Id"

// CoAuthorHeaderName 是向后端传递 AI 协同执行者名称的 HTTP 请求头名（借鉴 Git Co-Authored-By）。
const CoAuthorHeaderName = "X-Atlas-Co-Author"

// CoAuthorTypeHeaderName 是向后端传递协同执行者类型的 HTTP 请求头名（默认 Agent）。
const CoAuthorTypeHeaderName = "X-Atlas-Co-Author-Type"

// AtlasClient 封装生成的 ClientWithResponses，统一处理 Bearer 认证头、工作区头、Co-Author 头与错误映射。
type AtlasClient struct {
	raw            *ClientWithResponses
	baseURL        string
	token          string
	workspace      string
	coAuthor       string
	acceptLanguage string
	httpClient     *http.Client
}

// NewAtlasClient 创建指向指定 NoaAtlas API 基址的类型化客户端。
func NewAtlasClient(baseURL, token string, httpClient *http.Client) (*AtlasClient, error) {
	return NewAtlasClientWithWorkspace(baseURL, token, "", httpClient)
}

// NewAtlasClientWithWorkspace 创建指向指定 NoaAtlas API 基址并绑定可选工作区上下文的类型化客户端。
func NewAtlasClientWithWorkspace(baseURL, token, workspace string, httpClient *http.Client) (*AtlasClient, error) {
	trimmedURL := strings.TrimRight(strings.TrimSpace(baseURL), "/")
	if trimmedURL == "" {
		return nil, fmt.Errorf("未指定 API 服务地址，请设置 ATLAS_API_URL 环境变量")
	}

	effectiveClient := httpClient
	if effectiveClient == nil {
		effectiveClient = &http.Client{}
	}

	trimmedToken := strings.TrimSpace(token)
	trimmedWorkspace := strings.TrimSpace(workspace)
	client := &AtlasClient{
		baseURL:    trimmedURL,
		token:      trimmedToken,
		workspace:  trimmedWorkspace,
		httpClient: effectiveClient,
	}

	opts := []ClientOption{
		WithHTTPClient(effectiveClient),
		WithRequestEditorFn(func(_ context.Context, req *http.Request) error {
			if trimmedToken != "" {
				req.Header.Set("Authorization", "Bearer "+trimmedToken)
			}
			if trimmedWorkspace != "" {
				req.Header.Set(WorkspaceHeaderName, trimmedWorkspace)
			}
			if client.coAuthor != "" {
				req.Header.Set(CoAuthorHeaderName, client.coAuthor)
				req.Header.Set(CoAuthorTypeHeaderName, "Agent")
			}
			if client.acceptLanguage != "" {
				req.Header.Set("Accept-Language", client.acceptLanguage)
			}
			return nil
		}),
	}

	raw, err := NewClientWithResponses(trimmedURL, opts...)
	if err != nil {
		return nil, err
	}
	client.raw = raw
	return client, nil
}

// SetAcceptLanguage 设置发往后端的 Accept-Language 请求头。
func (c *AtlasClient) SetAcceptLanguage(lang string) {
	if c == nil {
		return
	}
	c.acceptLanguage = strings.TrimSpace(lang)
}

// SetCoAuthor 设置发往后端的 X-Atlas-Co-Author 协同执行者请求头（空字符串表示不发送）。
func (c *AtlasClient) SetCoAuthor(name string) {
	if c == nil {
		return
	}
	c.coAuthor = strings.TrimSpace(name)
}

// BaseURL 返回客户端绑定的规范化 API 基址。
func (c *AtlasClient) BaseURL() string {
	return c.baseURL
}

// HTTPClient 返回客户端底层 HTTP 客户端（包含认证 Transport）。
func (c *AtlasClient) HTTPClient() *http.Client {
	return c.httpClient
}

// BearerToken 返回构造客户端时显式传入的静态 Bearer Token（若有）。
func (c *AtlasClient) BearerToken() string {
	return c.token
}

// Workspace 返回客户端绑定的工作区上下文（UUID，若有）。
func (c *AtlasClient) Workspace() string {
	return c.workspace
}

// Raw 返回底层 oapi-codegen 生成的 ClientWithResponses 供高级或后续命令复用。
func (c *AtlasClient) Raw() *ClientWithResponses {
	return c.raw
}

// GetMeta 获取服务端版本、API 版本与能力清单（匿名端点）。
func (c *AtlasClient) GetMeta(ctx context.Context) (*ServerMetaResponse, error) {
	resp, err := c.raw.GetServerMetaWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的 /api/meta 响应")
	}
	return resp.JSON200, nil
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

// ListWorkspaces 获取当前认证主体所属的工作区列表。
func (c *AtlasClient) ListWorkspaces(ctx context.Context) ([]WorkspaceResponse, error) {
	resp, err := c.raw.ListWorkspacesWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []WorkspaceResponse{}, nil
	}
	return *resp.JSON200, nil
}

// GetWorkspace 按 UUID 获取工作区详情。
func (c *AtlasClient) GetWorkspace(ctx context.Context, id openapi_types.UUID) (*WorkspaceResponse, error) {
	resp, err := c.raw.GetWorkspaceWithResponse(ctx, id)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的工作区响应")
	}
	return resp.JSON200, nil
}

// SetDefaultWorkspace 将指定工作区设为当前用户的个人默认工作区。
func (c *AtlasClient) SetDefaultWorkspace(ctx context.Context, id openapi_types.UUID) (*WorkspaceResponse, error) {
	resp, err := c.raw.SetDefaultWorkspaceWithResponse(ctx, id)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的工作区响应")
	}
	return resp.JSON200, nil
}

// CreateWorkspace 创建新工作区。
func (c *AtlasClient) CreateWorkspace(ctx context.Context, body CreateWorkspaceRequest) (*WorkspaceResponse, error) {
	resp, err := c.raw.CreateWorkspaceWithResponse(ctx, body)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON201 != nil {
		return resp.JSON201, nil
	}
	if len(resp.Body) > 0 {
		var parsed WorkspaceResponse
		if err := json.Unmarshal(resp.Body, &parsed); err == nil {
			return &parsed, nil
		}
	}
	return nil, fmt.Errorf("服务端返回空的创建工作区响应")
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

// UploadAttachment 通过 multipart/form-data 上传本地文件至 /api/attachments。
// 由于 oapi-codegen 对 IFormFile multipart 契约支持受限，此处复用生成的 AttachmentResponse 模型手动构造请求。
func (c *AtlasClient) UploadAttachment(ctx context.Context, filePath string, projectID, taskID *openapi_types.UUID) (*AttachmentResponse, error) {
	f, err := os.Open(filePath)
	if err != nil {
		return nil, err
	}
	defer func() { _ = f.Close() }()

	var body bytes.Buffer
	writer := multipart.NewWriter(&body)

	part, err := writer.CreateFormFile("file", filepath.Base(filePath))
	if err != nil {
		return nil, err
	}
	if _, err := io.Copy(part, f); err != nil {
		return nil, err
	}
	if projectID != nil {
		if err := writer.WriteField("projectId", projectID.String()); err != nil {
			return nil, err
		}
	}
	if taskID != nil {
		if err := writer.WriteField("taskId", taskID.String()); err != nil {
			return nil, err
		}
	}
	if err := writer.Close(); err != nil {
		return nil, err
	}

	reqBody := body.Bytes()
	req, err := http.NewRequestWithContext(ctx, http.MethodPost, c.baseURL+"/api/attachments", bytes.NewReader(reqBody))
	if err != nil {
		return nil, err
	}
	req.GetBody = func() (io.ReadCloser, error) {
		return io.NopCloser(bytes.NewReader(reqBody)), nil
	}
	req.ContentLength = int64(len(reqBody))
	req.Header.Set("Content-Type", writer.FormDataContentType())
	if c.token != "" {
		req.Header.Set("Authorization", "Bearer "+c.token)
	}
	if c.workspace != "" {
		req.Header.Set(WorkspaceHeaderName, c.workspace)
	}

	httpClient := c.httpClient
	if httpClient == nil {
		httpClient = &http.Client{}
	}
	resp, err := httpClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer func() { _ = resp.Body.Close() }()

	respBytes, err := io.ReadAll(resp.Body)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		return nil, parseAPIError(resp.StatusCode, respBytes)
	}

	var parsed AttachmentResponse
	if err := json.Unmarshal(respBytes, &parsed); err != nil {
		return nil, fmt.Errorf("解析上传附件响应失败: %w", err)
	}
	return &parsed, nil
}

// ListAttachments 按可选项目/任务筛选获取附件元信息列表。
func (c *AtlasClient) ListAttachments(ctx context.Context, params *ListAttachmentsParams) ([]AttachmentResponse, error) {
	resp, err := c.raw.ListAttachmentsWithResponse(ctx, params)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []AttachmentResponse{}, nil
	}
	return *resp.JSON200, nil
}

// DeleteAttachment 删除指定附件。
func (c *AtlasClient) DeleteAttachment(ctx context.Context, id openapi_types.UUID) error {
	resp, err := c.raw.DeleteAttachmentWithResponse(ctx, id)
	if err != nil {
		return err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return parseAPIError(resp.StatusCode(), resp.Body)
	}
	return nil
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

// ListLabels 获取当前工作区共享标签及可选项目专属标签。
func (c *AtlasClient) ListLabels(ctx context.Context, projectID *openapi_types.UUID) ([]TaskLabelResponse, error) {
	var params *ListLabelsParams
	if projectID != nil {
		params = &ListLabelsParams{ProjectId: projectID}
	}
	resp, err := c.raw.ListLabelsWithResponse(ctx, params)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []TaskLabelResponse{}, nil
	}
	return *resp.JSON200, nil
}

// CreateLabel 创建工作区级或项目级标签。
func (c *AtlasClient) CreateLabel(ctx context.Context, req CreateLabelRequest) (*TaskLabelResponse, error) {
	resp, err := c.raw.CreateLabelWithResponse(ctx, req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON201 != nil {
		return resp.JSON201, nil
	}
	var created TaskLabelResponse
	if err := json.Unmarshal(resp.Body, &created); err != nil {
		return nil, fmt.Errorf("解析创建标签响应失败: %w", err)
	}
	return &created, nil
}

// UpdateLabel 更新指定标签的名称、颜色、描述或互斥组配置。
func (c *AtlasClient) UpdateLabel(ctx context.Context, id openapi_types.UUID, req UpdateLabelRequest) (*TaskLabelResponse, error) {
	resp, err := c.raw.UpdateLabelWithResponse(ctx, id, req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 != nil {
		return resp.JSON200, nil
	}
	var updated TaskLabelResponse
	if err := json.Unmarshal(resp.Body, &updated); err != nil {
		return nil, fmt.Errorf("解析更新标签响应失败: %w", err)
	}
	return &updated, nil
}

// DeleteLabel 删除指定标签。
func (c *AtlasClient) DeleteLabel(ctx context.Context, id openapi_types.UUID) error {
	resp, err := c.raw.DeleteLabelWithResponse(ctx, id)
	if err != nil {
		return err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return parseAPIError(resp.StatusCode(), resp.Body)
	}
	return nil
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
