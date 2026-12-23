package auth

import (
	"bytes"
	"context"
	"errors"
	"fmt"
	"io"
	"net/http"
	"strings"
	"time"

	"noa-atlas/cli/internal/api"
)

const defaultRefreshLead = 60 * time.Second

// ErrTransient表示后端 5xx、超时或网络瞬断；遇到此类错误绝不能清除本地凭据。
var ErrTransient = errors.New("认证服务暂时不可用，已保留本地会话")

// SessionTransportOptions 配置带自动 Bearer 注入、主动续期与 flock 轮转的 HTTP Transport。
type SessionTransportOptions struct {
	BaseURL     string
	Profile     string
	Store       Store
	LockPath    string
	EnvToken    string
	Base        http.RoundTripper
	Now         func() time.Time
	RefreshLead time.Duration
}

// SessionTransport 实现 http.RoundTripper，统一负责认证与并发安全刷新。
type SessionTransport struct {
	baseURL     string
	profile     string
	store       Store
	lockPath    string
	envToken    string
	base        http.RoundTripper
	now         func() time.Time
	refreshLead time.Duration
}

func NewSessionTransport(opts SessionTransportOptions) *SessionTransport {
	base := opts.Base
	if base == nil {
		base = http.DefaultTransport
	}
	now := opts.Now
	if now == nil {
		now = time.Now
	}
	lead := opts.RefreshLead
	if lead <= 0 {
		lead = defaultRefreshLead
	}
	return &SessionTransport{
		baseURL:     strings.TrimRight(strings.TrimSpace(opts.BaseURL), "/"),
		profile:     opts.Profile,
		store:       opts.Store,
		lockPath:    opts.LockPath,
		envToken:    strings.TrimSpace(opts.EnvToken),
		base:        base,
		now:         now,
		refreshLead: lead,
	}
}

func isBypassPath(path string) bool {
	return strings.HasPrefix(path, "/api/auth/refresh") ||
		strings.HasPrefix(path, "/api/auth/logout") ||
		strings.HasPrefix(path, "/api/auth/login") ||
		strings.HasPrefix(path, "/api/auth/cli/authorize") ||
		strings.HasPrefix(path, "/api/auth/cli/token")
}

func (t *SessionTransport) RoundTrip(req *http.Request) (*http.Response, error) {
	// 环境变量 ATLAS_TOKEN 优先级最高，直接注入且不走刷新/存储逻辑。
	if t.envToken != "" {
		clone := req.Clone(req.Context())
		clone.Header.Set("Authorization", "Bearer "+t.envToken)
		return t.base.RoundTrip(clone)
	}

	if isBypassPath(req.URL.Path) || t.store == nil {
		return t.base.RoundTrip(req)
	}

	// 若请求体可重放，先缓存以便 401 后静默重试。
	var bodyBytes []byte
	if req.Body != nil && req.GetBody == nil {
		var err error
		bodyBytes, err = io.ReadAll(req.Body)
		_ = req.Body.Close()
		if err != nil {
			return nil, err
		}
		req.Body = io.NopCloser(bytes.NewReader(bodyBytes))
		req.GetBody = func() (io.ReadCloser, error) {
			return io.NopCloser(bytes.NewReader(bodyBytes)), nil
		}
	}

	creds, err := t.store.Get(t.profile)
	if err != nil || creds == nil {
		return t.base.RoundTrip(req)
	}

	if creds.AuthType == "pat" {
		clone := req.Clone(req.Context())
		clone.Header.Set("Authorization", "Bearer "+creds.PAT)
		return t.base.RoundTrip(clone)
	}

	// PKCE 会话：到期前主动续期。
	tokenBefore := creds.AccessToken
	if creds.RefreshToken != "" && (creds.AccessToken == "" || (!creds.AccessExpiresAt.IsZero() && creds.AccessExpiresAt.Sub(t.now()) <= t.refreshLead)) {
		refreshed, rErr := t.refreshUnderLock(req.Context(), tokenBefore)
		if rErr != nil {
			// 瞬断时保留本地凭据并直接返回瞬断错误，避免误登出。
			return nil, rErr
		}
		if refreshed != nil {
			creds = refreshed
		}
	}

	send := func(accessToken string) (*http.Response, error) {
		clone := req.Clone(req.Context())
		if req.GetBody != nil {
			rc, gErr := req.GetBody()
			if gErr != nil {
				return nil, gErr
			}
			clone.Body = rc
		}
		if accessToken != "" {
			clone.Header.Set("Authorization", "Bearer "+accessToken)
		}
		return t.base.RoundTrip(clone)
	}

	resp, err := send(creds.AccessToken)
	if err != nil || resp.StatusCode != http.StatusUnauthorized || creds.RefreshToken == "" {
		return resp, err
	}

	// 收到 401：释放原响应体，获取 flock 后静默刷新并重放一次。
	_, _ = io.Copy(io.Discard, resp.Body)
	_ = resp.Body.Close()

	refreshed, rErr := t.refreshUnderLock(req.Context(), creds.AccessToken)
	if rErr != nil {
		return nil, rErr
	}
	return send(refreshed.AccessToken)
}

func (t *SessionTransport) refreshUnderLock(ctx context.Context, knownAccessBefore string) (*Credentials, error) {
	var result *Credentials
	err := WithRefreshLock(t.lockPath, func() error {
		latest, err := t.store.Get(t.profile)
		if err != nil {
			return err
		}
		if latest == nil || latest.RefreshToken == "" {
			return fmt.Errorf("未找到有效 Refresh Token，请重新运行 atlas auth login")
		}

		// 双重检查：拿到锁后若发现其他进程/协程已完成轮转且 Access Token 仍新鲜，直接复用，避免重放吊销。
		if latest.AccessToken != "" &&
			latest.AccessToken != knownAccessBefore &&
			(latest.AccessExpiresAt.IsZero() || latest.AccessExpiresAt.Sub(t.now()) > 5*time.Second) {
			result = latest
			return nil
		}

		refreshClient := &http.Client{Transport: t.base}
		anonClient, err := api.NewAtlasClient(t.baseURL, "", refreshClient)
		if err != nil {
			return err
		}

		session, err := anonClient.RefreshSession(ctx, latest.RefreshToken)
		if err != nil {
			var apiErr *api.APIError
			if errors.As(err, &apiErr) {
				if apiErr.StatusCode == http.StatusUnauthorized || apiErr.StatusCode == http.StatusForbidden {
					// 仅明确的 401/403 认证失效才清理本地凭据。
					_ = t.store.Delete(t.profile)
					return fmt.Errorf("登录已失效，请重新运行 atlas auth login: %w", err)
				}
				if apiErr.StatusCode >= 500 || apiErr.StatusCode == http.StatusTooManyRequests || apiErr.StatusCode == http.StatusRequestTimeout {
					return fmt.Errorf("%w: %v", ErrTransient, err)
				}
			}
			// 网络错误 / 连接被拒 / 上下文超时：严格视为瞬断，绝不清本地凭据。
			return fmt.Errorf("%w: %v", ErrTransient, err)
		}

		next := &Credentials{
			AuthType:         "pkce",
			AccessToken:      session.AccessToken,
			AccessExpiresAt:  session.AccessExpiresAt,
			RefreshToken:     session.RefreshToken,
			RefreshExpiresAt: session.RefreshExpiresAt,
			Username:         session.User.Username,
			DisplayName:      session.User.DisplayName,
		}
		if err := t.store.Set(t.profile, next); err != nil {
			return err
		}
		result = next
		return nil
	})
	if err != nil {
		return nil, err
	}
	return result, nil
}
