package api

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"strings"
)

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
