package api

import (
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
