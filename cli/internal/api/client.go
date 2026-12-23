package api

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"net/http"
	"strings"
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
