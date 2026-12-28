package api

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"mime"
	"mime/multipart"
	"net/http"
	"os"
	"path/filepath"

	openapi_types "github.com/oapi-codegen/runtime/types"
)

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

// DownloadAttachment 以当前认证身份下载附件内容，返回响应体与服务端声明的文件名（可能为空）。
// 调用方负责关闭返回的 io.ReadCloser。
func (c *AtlasClient) DownloadAttachment(ctx context.Context, id openapi_types.UUID) (io.ReadCloser, string, error) {
	req, err := http.NewRequestWithContext(ctx, http.MethodGet, c.baseURL+"/api/attachments/"+id.String(), nil)
	if err != nil {
		return nil, "", err
	}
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
		return nil, "", err
	}
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		defer func() { _ = resp.Body.Close() }()
		respBytes, _ := io.ReadAll(resp.Body)
		return nil, "", parseAPIError(resp.StatusCode, respBytes)
	}
	fileName := ""
	if _, params, err := mime.ParseMediaType(resp.Header.Get("Content-Disposition")); err == nil {
		fileName = params["filename"]
	}
	return resp.Body, fileName, nil
}
