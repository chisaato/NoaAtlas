package api

import (
	"context"
	"encoding/json"
	"fmt"

	openapi_types "github.com/oapi-codegen/runtime/types"
)

// ListLabels 获取当前工作区默认标签集或指定项目生效标签集的标签列表。
func (c *AtlasClient) ListLabels(ctx context.Context, projectID *openapi_types.UUID) ([]TaskLabelResponse, error) {
	return c.ListLabelsFiltered(ctx, projectID, nil)
}

// ListLabelsFiltered 按可选项目或标签集筛选获取标签列表。
func (c *AtlasClient) ListLabelsFiltered(ctx context.Context, projectID, labelSetID *openapi_types.UUID) ([]TaskLabelResponse, error) {
	var params *ListLabelsParams
	if projectID != nil || labelSetID != nil {
		params = &ListLabelsParams{
			ProjectId:  projectID,
			LabelSetId: labelSetID,
		}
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

// CreateLabel 在指定标签集（或工作区默认标签集）中创建标签。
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

// ListLabelSets 获取当前工作区的标签集模板列表。
func (c *AtlasClient) ListLabelSets(ctx context.Context) ([]LabelSetResponse, error) {
	resp, err := c.raw.ListLabelSetsWithResponse(ctx)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 == nil {
		return []LabelSetResponse{}, nil
	}
	return *resp.JSON200, nil
}

// CreateLabelSet 创建新的标签集模板。
func (c *AtlasClient) CreateLabelSet(ctx context.Context, req CreateLabelSetRequest) (*LabelSetResponse, error) {
	resp, err := c.raw.CreateLabelSetWithResponse(ctx, req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON201 != nil {
		return resp.JSON201, nil
	}
	var created LabelSetResponse
	if err := json.Unmarshal(resp.Body, &created); err != nil {
		return nil, fmt.Errorf("解析创建标签集响应失败: %w", err)
	}
	return &created, nil
}

// CloneLabelSet 复制已有标签集为新的标签集模板。
func (c *AtlasClient) CloneLabelSet(ctx context.Context, id openapi_types.UUID, req CloneLabelSetRequest) (*LabelSetResponse, error) {
	var body CloneLabelSetJSONBody
	if err := body.FromCloneLabelSetRequest(req); err != nil {
		return nil, err
	}
	resp, err := c.raw.CloneLabelSetWithResponse(ctx, id, CloneLabelSetJSONRequestBody(body))
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON201 != nil {
		return resp.JSON201, nil
	}
	var cloned LabelSetResponse
	if err := json.Unmarshal(resp.Body, &cloned); err != nil {
		return nil, fmt.Errorf("解析复制标签集响应失败: %w", err)
	}
	return &cloned, nil
}

// UpdateLabelSet 更新标签集的名称或说明。
func (c *AtlasClient) UpdateLabelSet(ctx context.Context, id openapi_types.UUID, req UpdateLabelSetRequest) (*LabelSetResponse, error) {
	resp, err := c.raw.UpdateLabelSetWithResponse(ctx, id, req)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 != nil {
		return resp.JSON200, nil
	}
	var updated LabelSetResponse
	if err := json.Unmarshal(resp.Body, &updated); err != nil {
		return nil, fmt.Errorf("解析更新标签集响应失败: %w", err)
	}
	return &updated, nil
}

// DeleteLabelSet 删除未被引用且非默认的标签集模板。
func (c *AtlasClient) DeleteLabelSet(ctx context.Context, id openapi_types.UUID) error {
	resp, err := c.raw.DeleteLabelSetWithResponse(ctx, id)
	if err != nil {
		return err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return parseAPIError(resp.StatusCode(), resp.Body)
	}
	return nil
}

// SetDefaultLabelSet 将指定标签集设为工作区默认标签集。
func (c *AtlasClient) SetDefaultLabelSet(ctx context.Context, id openapi_types.UUID) (*LabelSetResponse, error) {
	resp, err := c.raw.SetDefaultLabelSetWithResponse(ctx, id)
	if err != nil {
		return nil, err
	}
	if resp.StatusCode() < 200 || resp.StatusCode() >= 300 {
		return nil, parseAPIError(resp.StatusCode(), resp.Body)
	}
	if resp.JSON200 != nil {
		return resp.JSON200, nil
	}
	var updated LabelSetResponse
	if err := json.Unmarshal(resp.Body, &updated); err != nil {
		return nil, fmt.Errorf("解析设为默认标签集响应失败: %w", err)
	}
	return &updated, nil
}
