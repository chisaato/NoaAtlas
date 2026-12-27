package api

import (
	"context"
	"encoding/json"
	"fmt"

	openapi_types "github.com/oapi-codegen/runtime/types"
)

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
