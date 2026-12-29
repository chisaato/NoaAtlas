package api

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"time"

	openapi_types "github.com/oapi-codegen/runtime/types"
)

// CreateProjectPayload 封装创建项目的请求体，避免可空/默认字段零值污染 JSON。
type CreateProjectPayload struct {
	Name              string              `json:"name"`
	Description       *string             `json:"description,omitempty"`
	KeyPrefix         *string             `json:"keyPrefix,omitempty"`
	ParentID          *openapi_types.UUID `json:"parentId,omitempty"`
	Visibility        *ProjectVisibility  `json:"visibility,omitempty"`
	WorkflowID        *openapi_types.UUID `json:"workflowId,omitempty"`
	LabelSetID        *openapi_types.UUID `json:"labelSetId,omitempty"`
	AgentInstructions *string             `json:"agentInstructions,omitempty"`
	IsImplicit        *bool               `json:"isImplicit,omitempty"`
}

// UpdateProjectPayload 封装更新项目的增量字段，避免生成类型的 union 零值污染 JSON。
type UpdateProjectPayload struct {
	Name                   *string             `json:"name,omitempty"`
	Description            *string             `json:"description,omitempty"`
	KeyPrefix              *string             `json:"keyPrefix,omitempty"`
	ClearKeyPrefix         *bool               `json:"clearKeyPrefix,omitempty"`
	Visibility             *ProjectVisibility  `json:"visibility,omitempty"`
	WorkflowID             *openapi_types.UUID `json:"workflowId,omitempty"`
	ClearWorkflowID        *bool               `json:"clearWorkflowId,omitempty"`
	AgentInstructions      *string             `json:"agentInstructions,omitempty"`
	ClearAgentInstructions *bool               `json:"clearAgentInstructions,omitempty"`
	IsImplicit             *bool               `json:"isImplicit,omitempty"`
}

// ProjectAclItemResponse 表示单条项目 ACL 授权记录（对应 GET /api/projects/{id}/acl）。
type ProjectAclItemResponse struct {
	Id          openapi_types.UUID `json:"id"`
	PrincipalId openapi_types.UUID `json:"principalId"`
	DisplayName string             `json:"displayName"`
	Kind        *string            `json:"kind,omitempty"`
	Role        string             `json:"role"`
	CreatedAt   time.Time          `json:"createdAt"`
}

// UpsertProjectAclRequest 表示新增或更新项目 ACL 授权的请求体（对应 PUT /api/projects/{id}/acl）。
type UpsertProjectAclRequest struct {
	PrincipalId openapi_types.UUID `json:"principalId"`
	Role        string             `json:"role"`
}

// ProjectAclUpsertResponse 表示 PUT /api/projects/{id}/acl 的响应体。
type ProjectAclUpsertResponse struct {
	Id          openapi_types.UUID `json:"id"`
	PrincipalId openapi_types.UUID `json:"principalId"`
	ResourceId  openapi_types.UUID `json:"resourceId"`
	Role        string             `json:"role"`
}

// CreateProject 创建新项目。
func (c *AtlasClient) CreateProject(ctx context.Context, payload CreateProjectPayload) (*ProjectResponse, error) {
	data, err := json.Marshal(payload)
	if err != nil {
		return nil, err
	}
	resp, err := c.raw.CreateProjectWithBodyWithResponse(ctx, "application/json", bytes.NewReader(data))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON201 != nil {
		return resp.JSON201, nil
	}
	var created ProjectResponse
	if len(resp.Body) > 0 && json.Unmarshal(resp.Body, &created) == nil {
		return &created, nil
	}
	return nil, fmt.Errorf("服务端返回空的创建项目响应")
}

// UpdateProject 更新指定项目的元信息、可见性、前缀或 Agent 指令。
func (c *AtlasClient) UpdateProject(ctx context.Context, id openapi_types.UUID, payload UpdateProjectPayload) (*ProjectResponse, error) {
	data, err := json.Marshal(payload)
	if err != nil {
		return nil, err
	}
	resp, err := c.raw.UpdateProjectWithBodyWithResponse(ctx, id, "application/json", bytes.NewReader(data))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 != nil {
		return resp.JSON200, nil
	}
	var updated ProjectResponse
	if len(resp.Body) > 0 && json.Unmarshal(resp.Body, &updated) == nil {
		return &updated, nil
	}
	return nil, fmt.Errorf("服务端返回空的更新项目响应")
}

// PreviewProjectWorkflowMigration 预览切换项目工作流对现有任务的影响与建议映射。
func (c *AtlasClient) PreviewProjectWorkflowMigration(ctx context.Context, id openapi_types.UUID, targetWorkflowID *openapi_types.UUID) (*ProjectWorkflowMigrationPreviewResponse, error) {
	var params *PreviewProjectWorkflowMigrationParams
	if targetWorkflowID != nil {
		params = &PreviewProjectWorkflowMigrationParams{
			TargetWorkflowId: targetWorkflowID,
		}
	}
	resp, err := c.raw.PreviewProjectWorkflowMigrationWithResponse(ctx, id, params)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的工作流迁移预览响应")
	}
	return resp.JSON200, nil
}

// ApplyProjectWorkflow 应用项目工作流变更及状态映射（targetWorkflowId 为 nil 表示恢复继承）。
func (c *AtlasClient) ApplyProjectWorkflow(ctx context.Context, id openapi_types.UUID, req ApplyProjectWorkflowRequest) (*ProjectResponse, error) {
	resp, err := c.raw.ApplyProjectWorkflowWithResponse(ctx, id, req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 != nil {
		return resp.JSON200, nil
	}
	var updated ProjectResponse
	if len(resp.Body) > 0 && json.Unmarshal(resp.Body, &updated) == nil {
		return &updated, nil
	}
	return nil, fmt.Errorf("服务端返回空的应用工作流响应")
}

// PreviewProjectLabelSetMigration 预览切换项目标签集对现有任务的影响与建议映射。
func (c *AtlasClient) PreviewProjectLabelSetMigration(ctx context.Context, id openapi_types.UUID, targetLabelSetID *openapi_types.UUID) (*ProjectLabelSetMigrationPreviewResponse, error) {
	var params *PreviewProjectLabelSetMigrationParams
	if targetLabelSetID != nil {
		params = &PreviewProjectLabelSetMigrationParams{
			TargetLabelSetId: targetLabelSetID,
		}
	}
	resp, err := c.raw.PreviewProjectLabelSetMigrationWithResponse(ctx, id, params)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return nil, fmt.Errorf("服务端返回空的标签集迁移预览响应")
	}
	return resp.JSON200, nil
}

// ApplyProjectLabelSet 应用项目标签集变更及标签映射（targetLabelSetId 为 nil 表示恢复继承）。
func (c *AtlasClient) ApplyProjectLabelSet(ctx context.Context, id openapi_types.UUID, req ApplyProjectLabelSetRequest) (*ProjectResponse, error) {
	resp, err := c.raw.ApplyProjectLabelSetWithResponse(ctx, id, req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 != nil {
		return resp.JSON200, nil
	}
	var updated ProjectResponse
	if len(resp.Body) > 0 && json.Unmarshal(resp.Body, &updated) == nil {
		return &updated, nil
	}
	return nil, fmt.Errorf("服务端返回空的应用标签集响应")
}

// ListProjectAcl 获取指定项目的 ACL 成员权限列表（GET /api/projects/{id}/acl）。
func (c *AtlasClient) ListProjectAcl(ctx context.Context, projectID openapi_types.UUID) ([]ProjectAclItemResponse, error) {
	url := fmt.Sprintf("%s/api/projects/%s/acl", c.baseURL, projectID.String())
	body, status, err := c.doJSONRequest(ctx, http.MethodGet, url, nil)
	if err != nil {
		return nil, err
	}
	if status < 200 || status >= 300 {
		return nil, parseAPIError(status, body)
	}
	var items []ProjectAclItemResponse
	if len(body) == 0 {
		return []ProjectAclItemResponse{}, nil
	}
	if err := json.Unmarshal(body, &items); err != nil {
		return nil, fmt.Errorf("解析项目 ACL 列表响应失败: %w", err)
	}
	return items, nil
}

// UpsertProjectAcl 新增或更新指定项目的 ACL 授权（PUT /api/projects/{id}/acl）。
func (c *AtlasClient) UpsertProjectAcl(ctx context.Context, projectID openapi_types.UUID, req UpsertProjectAclRequest) (*ProjectAclUpsertResponse, error) {
	url := fmt.Sprintf("%s/api/projects/%s/acl", c.baseURL, projectID.String())
	body, status, err := c.doJSONRequest(ctx, http.MethodPut, url, req)
	if err != nil {
		return nil, err
	}
	if status < 200 || status >= 300 {
		return nil, parseAPIError(status, body)
	}
	var res ProjectAclUpsertResponse
	if err := json.Unmarshal(body, &res); err != nil {
		return nil, fmt.Errorf("解析更新项目 ACL 响应失败: %w", err)
	}
	return &res, nil
}

// DeleteProjectAcl 移除指定项目中某主体的 ACL 授权（DELETE /api/projects/{id}/acl/{principalId}）。
func (c *AtlasClient) DeleteProjectAcl(ctx context.Context, projectID, principalID openapi_types.UUID) error {
	url := fmt.Sprintf("%s/api/projects/%s/acl/%s", c.baseURL, projectID.String(), principalID.String())
	body, status, err := c.doJSONRequest(ctx, http.MethodDelete, url, nil)
	if err != nil {
		return err
	}
	if status < 200 || status >= 300 {
		return parseAPIError(status, body)
	}
	return nil
}

func (c *AtlasClient) doJSONRequest(ctx context.Context, method, url string, payload any) ([]byte, int, error) {
	var bodyReader io.Reader
	if payload != nil {
		encoded, err := json.Marshal(payload)
		if err != nil {
			return nil, 0, err
		}
		bodyReader = bytes.NewReader(encoded)
	}
	req, err := http.NewRequestWithContext(ctx, method, url, bodyReader)
	if err != nil {
		return nil, 0, err
	}
	if payload != nil {
		req.Header.Set("Content-Type", "application/json")
	}
	if c.token != "" {
		req.Header.Set("Authorization", "Bearer "+c.token)
	}
	if c.workspace != "" {
		req.Header.Set(WorkspaceHeaderName, c.workspace)
	}
	if c.coAuthor != "" {
		req.Header.Set(CoAuthorHeaderName, c.coAuthor)
		req.Header.Set(CoAuthorTypeHeaderName, "Agent")
	}
	if c.acceptLanguage != "" {
		req.Header.Set("Accept-Language", c.acceptLanguage)
	}
	resp, err := c.httpClient.Do(req)
	if err != nil {
		return nil, 0, err
	}
	defer resp.Body.Close()
	raw, err := io.ReadAll(resp.Body)
	if err != nil {
		return nil, resp.StatusCode, err
	}
	return raw, resp.StatusCode, nil
}
