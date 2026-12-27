package api

import (
	"context"
	"encoding/json"
	"fmt"

	openapi_types "github.com/oapi-codegen/runtime/types"
)

// ListWorkflows 获取工作流模板定义列表。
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

// CreateWorkflow 创建工作区自定义工作流模板。
func (c *AtlasClient) CreateWorkflow(ctx context.Context, req CreateWorkflowRequest) (*WorkflowResponse, error) {
	resp, err := c.raw.CreateWorkflowWithResponse(ctx, req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON201 != nil {
		return resp.JSON201, nil
	}
	var created WorkflowResponse
	if err := json.Unmarshal(resp.Body, &created); err != nil {
		return nil, fmt.Errorf("解析创建工作流响应失败: %w", err)
	}
	return &created, nil
}

// CloneWorkflow 从系统或工作区已有工作流复制为新的工作区工作流模板。
func (c *AtlasClient) CloneWorkflow(ctx context.Context, id openapi_types.UUID, req CloneWorkflowRequest) (*WorkflowResponse, error) {
	var body CloneWorkflowJSONBody
	if err := body.FromCloneWorkflowRequest(req); err != nil {
		return nil, err
	}
	resp, err := c.raw.CloneWorkflowWithResponse(ctx, id, CloneWorkflowJSONRequestBody(body))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON201 != nil {
		return resp.JSON201, nil
	}
	var cloned WorkflowResponse
	if err := json.Unmarshal(resp.Body, &cloned); err != nil {
		return nil, fmt.Errorf("解析复制工作流响应失败: %w", err)
	}
	return &cloned, nil
}

// UpdateWorkflow 更新工作区工作流模板。
func (c *AtlasClient) UpdateWorkflow(ctx context.Context, id openapi_types.UUID, req UpdateWorkflowRequest) (*WorkflowResponse, error) {
	resp, err := c.raw.UpdateWorkflowWithResponse(ctx, id, req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 != nil {
		return resp.JSON200, nil
	}
	var updated WorkflowResponse
	if err := json.Unmarshal(resp.Body, &updated); err != nil {
		return nil, fmt.Errorf("解析更新工作流响应失败: %w", err)
	}
	return &updated, nil
}

// DeleteWorkflow 删除未被引用且非系统的工作流模板。
func (c *AtlasClient) DeleteWorkflow(ctx context.Context, id openapi_types.UUID) error {
	resp, err := c.raw.DeleteWorkflowWithResponse(ctx, id)
	if err != nil {
		return err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return parseAPIError(resp.StatusCode(), resp.Body)
	}
	return nil
}

// SetDefaultWorkflow 将指定工作流设为当前工作区默认工作流模板。
func (c *AtlasClient) SetDefaultWorkflow(ctx context.Context, id openapi_types.UUID) (*WorkflowResponse, error) {
	resp, err := c.raw.SetDefaultWorkflowWithResponse(ctx, id)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 != nil {
		return resp.JSON200, nil
	}
	var updated WorkflowResponse
	if err := json.Unmarshal(resp.Body, &updated); err != nil {
		return nil, fmt.Errorf("解析设为默认工作流响应失败: %w", err)
	}
	return &updated, nil
}
