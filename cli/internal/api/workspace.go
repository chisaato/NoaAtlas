package api

import (
	"context"
	"encoding/json"
	"fmt"

	openapi_types "github.com/oapi-codegen/runtime/types"
)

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
