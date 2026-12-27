package auth

import (
	"bufio"
	"context"
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/url"
	"os/exec"
	"runtime"
	"strings"

	"noa-atlas/cli/internal/api"
)

// GeneratePKCE 生成符合 RFC 7636 的 S256 code_verifier 与 code_challenge。
func GeneratePKCE() (verifier, challenge string, err error) {
	buf := make([]byte, 32)
	if _, err := rand.Read(buf); err != nil {
		return "", "", err
	}
	verifier = base64.RawURLEncoding.EncodeToString(buf)
	sum := sha256.Sum256([]byte(verifier))
	challenge = base64.RawURLEncoding.EncodeToString(sum[:])
	return verifier, challenge, nil
}

// GenerateState 生成防 CSRF 的随机 state 字符串。
func GenerateState() (string, error) {
	buf := make([]byte, 24)
	if _, err := rand.Read(buf); err != nil {
		return "", err
	}
	return base64.RawURLEncoding.EncodeToString(buf), nil
}

// OpenBrowser 尝试使用系统默认浏览器打开指定 URL。
func OpenBrowser(targetURL string) error {
	var cmd *exec.Cmd
	switch runtime.GOOS {
	case "darwin":
		cmd = exec.Command("open", targetURL)
	case "windows":
		cmd = exec.Command("rundll32", "url.dll,FileProtocolHandler", targetURL)
	default:
		cmd = exec.Command("xdg-open", targetURL)
	}
	return cmd.Start()
}

// PKCELoginOptions 描述一次浏览器 PKCE 登录的参数。
type PKCELoginOptions struct {
	APIURL       string
	FrontendURL  string
	ClientName   string
	CoAuthorName string
	NoBrowser    bool
	Headless     bool
	HTTPClient   *http.Client
	OpenURL      func(string) error
	In           io.Reader
	Out          io.Writer
}

// PKCELoginResult 保存 PKCE 登录后的凭据及浏览器授权页最终确认的 Co-Author 名称。
type PKCELoginResult struct {
	Credentials  *Credentials
	CoAuthorName string
}

// LoginPKCE 执行轻量浏览器 PKCE 授权码登录并兑换双 Token 凭据。
func LoginPKCE(ctx context.Context, opts PKCELoginOptions) (*Credentials, error) {
	res, err := LoginPKCEWithResult(ctx, opts)
	if err != nil {
		return nil, err
	}
	return res.Credentials, nil
}

// LoginPKCEWithResult 执行浏览器 PKCE 授权码登录并返回授权页确认的完整结果。
func LoginPKCEWithResult(ctx context.Context, opts PKCELoginOptions) (*PKCELoginResult, error) {
	apiURL := strings.TrimRight(strings.TrimSpace(opts.APIURL), "/")
	frontendURL := strings.TrimRight(strings.TrimSpace(opts.FrontendURL), "/")
	if apiURL == "" {
		return nil, fmt.Errorf("未指定 API 服务地址（--api-url 或 ATLAS_API_URL）")
	}
	if frontendURL == "" {
		return nil, fmt.Errorf("未指定前端地址（--frontend-url）")
	}
	clientName := strings.TrimSpace(opts.ClientName)
	if clientName == "" {
		clientName = "atlas CLI"
	}

	verifier, challenge, err := GeneratePKCE()
	if err != nil {
		return nil, err
	}
	state, err := GenerateState()
	if err != nil {
		return nil, err
	}

	anonClient, err := api.NewAtlasClient(apiURL, "", opts.HTTPClient)
	if err != nil {
		return nil, err
	}

	var listener net.Listener
	var redirectURI *string
	if !opts.NoBrowser {
		listener, err = net.Listen("tcp", "127.0.0.1:0")
		if err != nil {
			return nil, fmt.Errorf("无法监听本地回调端口: %w", err)
		}
		defer listener.Close()
		addr := listener.Addr().(*net.TCPAddr)
		u := fmt.Sprintf("http://127.0.0.1:%d/callback", addr.Port)
		redirectURI = &u
	}

	var coAuthorPtr *string
	if trimmed := strings.TrimSpace(opts.CoAuthorName); trimmed != "" {
		coAuthorPtr = &trimmed
	}

	created, err := anonClient.CreateCliAuthRequest(ctx, api.CreateCliAuthRequestDto{
		CodeChallenge:       challenge,
		CodeChallengeMethod: "S256",
		State:               state,
		RedirectUri:         redirectURI,
		ClientName:          &clientName,
		CoAuthorName:        coAuthorPtr,
	})
	if err != nil {
		return nil, fmt.Errorf("创建 CLI 授权请求失败: %w", err)
	}

	authURL := fmt.Sprintf("%s/cli/authorize?request_id=%s", frontendURL, url.QueryEscape(created.RequestId.String()))
	out := opts.Out
	if out == nil {
		out = io.Discard
	}

	var code string
	if opts.NoBrowser {
		_, _ = fmt.Fprintf(out, "请在浏览器中打开以下地址完成授权:\n  %s\n\n", authURL)
		_, _ = fmt.Fprint(out, "粘贴页面显示的一次性授权码: ")
		reader := bufio.NewReader(opts.In)
		line, rErr := reader.ReadString('\n')
		if rErr != nil && rErr != io.EOF {
			return nil, fmt.Errorf("读取授权码失败: %w", rErr)
		}
		code = strings.TrimSpace(line)
		if code == "" {
			return nil, fmt.Errorf("未输入授权码")
		}
	} else {
		codeCh := make(chan string, 1)
		errCh := make(chan error, 1)

		mux := http.NewServeMux()
		mux.HandleFunc("/callback", func(w http.ResponseWriter, r *http.Request) {
			q := r.URL.Query()
			if errCode := q.Get("error"); errCode != "" {
				http.Error(w, "授权未完成: "+errCode, http.StatusBadRequest)
				select {
				case errCh <- fmt.Errorf("授权被拒绝或失败: %s", errCode):
				default:
				}
				return
			}
			if q.Get("state") != state {
				http.Error(w, "state 校验失败", http.StatusBadRequest)
				select {
				case errCh <- fmt.Errorf("回调 state 校验失败"):
				default:
				}
				return
			}
			c := strings.TrimSpace(q.Get("code"))
			if c == "" {
				http.Error(w, "缺少授权码", http.StatusBadRequest)
				select {
				case errCh <- fmt.Errorf("回调缺少 code 参数"):
				default:
				}
				return
			}
			w.Header().Set("Content-Type", "text/html; charset=utf-8")
			_, _ = w.Write([]byte("<!doctype html><meta charset=\"utf-8\"><title>Noa.Atlas CLI</title><p>授权成功，你可以关闭此页面并返回终端。</p>"))
			select {
			case codeCh <- c:
			default:
			}
		})

		srv := &http.Server{Handler: mux}
		go func() {
			if sErr := srv.Serve(listener); sErr != nil && sErr != http.ErrServerClosed {
				select {
				case errCh <- sErr:
				default:
				}
			}
		}()
		defer func() {
			_ = srv.Shutdown(context.Background())
		}()

		if opts.Headless {
			_, _ = fmt.Fprintf(out, "Headless 模式：请在浏览器中打开以下地址完成登录与授权:\n%s\n等待授权回调...\n", authURL)
		} else {
			_, _ = fmt.Fprintf(out, "正在打开浏览器进行授权...\n如果浏览器未自动打开，请手动访问:\n  %s\n", authURL)
			opener := opts.OpenURL
			if opener == nil {
				opener = OpenBrowser
			}
			_ = opener(authURL)
		}

		select {
		case code = <-codeCh:
		case err = <-errCh:
			return nil, err
		case <-ctx.Done():
			return nil, fmt.Errorf("等待浏览器授权超时或已取消: %w", ctx.Err())
		}
	}

	session, err := anonClient.ExchangeCliAuthCode(ctx, api.CliTokenExchangeRequestDto{
		Code:         code,
		CodeVerifier: verifier,
	})
	if err != nil {
		return nil, fmt.Errorf("兑换 CLI 令牌失败: %w", err)
	}

	coAuthorName := ""
	if session.CoAuthorName != nil {
		coAuthorName = strings.TrimSpace(*session.CoAuthorName)
	}

	return &PKCELoginResult{
		Credentials: &Credentials{
			AuthType:         "pkce",
			AccessToken:      session.AccessToken,
			AccessExpiresAt:  session.AccessExpiresAt,
			RefreshToken:     session.RefreshToken,
			RefreshExpiresAt: session.RefreshExpiresAt,
			Username:         session.User.Username,
			DisplayName:      session.User.DisplayName,
		},
		CoAuthorName: coAuthorName,
	}, nil
}
