package media

import (
	"bytes"
	"context"
	"encoding/base64"
	"fmt"
	"image"
	_ "image/gif"
	_ "image/jpeg"
	"image/png"
	"io"
	"net/http"
	"net/url"
	"os"
	"regexp"
	"strings"
	"time"
)

const (
	defaultTimeout  = 5 * time.Second
	defaultMaxBytes = 4 * 1024 * 1024
	kittyChunkSize  = 4096
)

var (
	pngMagic     = []byte{0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a}
	markdownImgR = regexp.MustCompile(`!\[([^\]]*)\]\(([^)\s]+)(?:\s+"[^"]*")?\)`)
)

// EncodeOptions 控制 Kitty Graphics Protocol 图像显示参数。
type EncodeOptions struct {
	Cols int
	Rows int
}

// Options 配置终端图片渲染器。
type Options struct {
	Enabled           bool
	HTTPClient        *http.Client
	APIBaseURL        string
	AuthHTTPClient    *http.Client
	AuthTokenProvider func(ctx context.Context) string
	Timeout           time.Duration
	MaxBytes          int64
	AvatarCols        int
	AvatarRows        int
}

// Renderer 负责将 Markdown 图片链接与头像 URL 渲染为 Kitty 内联图像或降级占位符。
type Renderer struct {
	enabled           bool
	httpClient        *http.Client
	apiBaseURL        string
	authHTTPClient    *http.Client
	authTokenProvider func(ctx context.Context) string
	timeout           time.Duration
	maxBytes          int64
	avatarCols        int
	avatarRows        int
}

// DetectKitty 根据环境变量、TTY 状态与 --no-images 标志探测 Kitty Graphics Protocol 能力。
func DetectKitty(getenv func(string) string, isTTY bool, noImages bool) bool {
	if noImages || !isTTY {
		return false
	}
	if getenv == nil {
		getenv = os.Getenv
	}
	if strings.TrimSpace(getenv("KITTY_WINDOW_ID")) != "" {
		return true
	}
	if strings.Contains(strings.ToLower(getenv("TERM")), "kitty") {
		return true
	}
	if strings.TrimSpace(getenv("GHOSTTY_RESOURCES_DIR")) != "" {
		return true
	}
	if strings.TrimSpace(getenv("WEZTERM_EXECUTABLE")) != "" || strings.TrimSpace(getenv("WEZTERM_PANE")) != "" {
		return true
	}
	switch strings.ToLower(strings.TrimSpace(getenv("TERM_PROGRAM"))) {
	case "kitty", "ghostty", "wezterm":
		return true
	}
	return false
}

// IsTerminal 判断输出 writer 是否指向交互式终端字符设备。
func IsTerminal(w io.Writer) bool {
	f, ok := w.(*os.File)
	if !ok {
		return false
	}
	info, err := f.Stat()
	if err != nil {
		return false
	}
	return (info.Mode() & os.ModeCharDevice) != 0
}

// NewDefaultRenderer 根据当前进程环境变量与输出目标 TTY 状态构建渲染器。
func NewDefaultRenderer(out io.Writer, noImages bool) *Renderer {
	return NewDefaultRendererWithAuth(out, noImages, "", nil, nil)
}

// NewDefaultRendererWithAuth 构建支持同源 Bearer 鉴权拉图的终端图片渲染器。
func NewDefaultRendererWithAuth(
	out io.Writer,
	noImages bool,
	apiBaseURL string,
	authHTTPClient *http.Client,
	tokenProvider func(ctx context.Context) string,
) *Renderer {
	return NewRenderer(Options{
		Enabled:           DetectKitty(os.Getenv, IsTerminal(out), noImages),
		APIBaseURL:        apiBaseURL,
		AuthHTTPClient:    authHTTPClient,
		AuthTokenProvider: tokenProvider,
		AvatarCols:        2,
		AvatarRows:        1,
	})
}

// NewRenderer 构建可配置的终端图片渲染器（便于单元测试与 Ticket 07 TUI 复用）。
func NewRenderer(opts Options) *Renderer {
	client := opts.HTTPClient
	if client == nil {
		client = &http.Client{}
	}
	timeout := opts.Timeout
	if timeout <= 0 {
		timeout = defaultTimeout
	}
	maxBytes := opts.MaxBytes
	if maxBytes <= 0 {
		maxBytes = defaultMaxBytes
	}
	return &Renderer{
		enabled:           opts.Enabled,
		httpClient:        client,
		apiBaseURL:        strings.TrimSpace(opts.APIBaseURL),
		authHTTPClient:    opts.AuthHTTPClient,
		authTokenProvider: opts.AuthTokenProvider,
		timeout:           timeout,
		maxBytes:          maxBytes,
		avatarCols:        opts.AvatarCols,
		avatarRows:        opts.AvatarRows,
	}
}

// IsSameOrigin 判断目标图片 URL 与受信任 API 基址是否同源（scheme + host + 规范化端口一致）。
func IsSameOrigin(rawURL, apiBaseURL string) bool {
	if strings.TrimSpace(apiBaseURL) == "" || strings.TrimSpace(rawURL) == "" {
		return false
	}
	target, err := url.Parse(rawURL)
	if err != nil {
		return false
	}
	base, err := url.Parse(apiBaseURL)
	if err != nil {
		return false
	}
	targetScheme := strings.ToLower(target.Scheme)
	baseScheme := strings.ToLower(base.Scheme)
	if (targetScheme != "http" && targetScheme != "https") || targetScheme != baseScheme {
		return false
	}
	targetHost := strings.ToLower(target.Hostname())
	baseHost := strings.ToLower(base.Hostname())
	if targetHost == "" || targetHost != baseHost {
		return false
	}
	return normalizedPort(targetScheme, target.Port()) == normalizedPort(baseScheme, base.Port())
}

func normalizedPort(scheme, port string) string {
	if port != "" {
		return port
	}
	if scheme == "https" {
		return "443"
	}
	if scheme == "http" {
		return "80"
	}
	return ""
}

// Enabled 返回当前渲染器是否启用了 Kitty 内联图片输出。
func (r *Renderer) Enabled() bool {
	return r != nil && r.enabled
}

// RenderMarkdown 替换文本中的 Markdown 图片外链为 Kitty 转义序列或降级占位符。
func (r *Renderer) RenderMarkdown(ctx context.Context, markdown string) string {
	if markdown == "" {
		return ""
	}
	return markdownImgR.ReplaceAllStringFunc(markdown, func(match string) string {
		parts := markdownImgR.FindStringSubmatch(match)
		if len(parts) < 3 {
			return match
		}
		alt := strings.TrimSpace(parts[1])
		rawURL := strings.TrimSpace(parts[2])
		return r.renderImage(ctx, rawURL, alt, EncodeOptions{})
	})
}

// RenderAvatar 渲染用户头像 URL；失败或降级时返回 [Image: label](url)。
func (r *Renderer) RenderAvatar(ctx context.Context, avatarURL, label string) string {
	rawURL := strings.TrimSpace(avatarURL)
	if rawURL == "" {
		return ""
	}
	return r.renderImage(ctx, rawURL, strings.TrimSpace(label), EncodeOptions{
		Cols: r.avatarCols,
		Rows: r.avatarRows,
	})
}

// Placeholder 生成统一的纯文本降级占位符（不含任何控制转义序列）。
func Placeholder(alt, rawURL string) string {
	label := strings.TrimSpace(alt)
	if label == "" {
		label = "image"
	}
	return fmt.Sprintf("[Image: %s](%s)", label, rawURL)
}

func (r *Renderer) renderImage(ctx context.Context, rawURL, alt string, opts EncodeOptions) string {
	fallback := Placeholder(alt, rawURL)
	if !r.Enabled() {
		return fallback
	}
	pngBytes, err := r.fetchPNG(ctx, rawURL)
	if err != nil {
		return fallback
	}
	return EncodeKittyAPC(pngBytes, opts)
}

func (r *Renderer) fetchPNG(ctx context.Context, rawURL string) ([]byte, error) {
	parsed, err := url.Parse(rawURL)
	if err != nil || (parsed.Scheme != "http" && parsed.Scheme != "https") || parsed.Host == "" {
		return nil, fmt.Errorf("不支持的图片 URL: %s", rawURL)
	}

	reqCtx, cancel := context.WithTimeout(ctx, r.timeout)
	defer cancel()

	req, err := http.NewRequestWithContext(reqCtx, http.MethodGet, rawURL, nil)
	if err != nil {
		return nil, err
	}

	// 严格仅对与当前 Profile apiBaseURL 同源的请求附带认证信息；第三方外链绝不发送 Authorization。
	sameOrigin := IsSameOrigin(rawURL, r.apiBaseURL)
	client := r.buildRequestClient(sameOrigin)
	if sameOrigin && r.authTokenProvider != nil {
		if token := strings.TrimSpace(r.authTokenProvider(reqCtx)); token != "" {
			req.Header.Set("Authorization", "Bearer "+token)
		}
	}

	resp, err := client.Do(req)
	if err != nil {
		return nil, err
	}
	defer func() { _ = resp.Body.Close() }()

	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		return nil, fmt.Errorf("图片响应异常状态码: %d", resp.StatusCode)
	}

	limited := io.LimitReader(resp.Body, r.maxBytes+1)
	data, err := io.ReadAll(limited)
	if err != nil {
		return nil, err
	}
	if int64(len(data)) > r.maxBytes {
		return nil, fmt.Errorf("图片大小超过上限 %d 字节", r.maxBytes)
	}
	if len(data) == 0 {
		return nil, fmt.Errorf("图片响应为空")
	}

	if bytes.HasPrefix(data, pngMagic) {
		return data, nil
	}

	// 将 JPEG/GIF 等兼容图片重编码为 PNG，以统一使用 Kitty f=100 协议传输。
	img, _, err := image.Decode(bytes.NewReader(data))
	if err != nil {
		return nil, err
	}
	var buf bytes.Buffer
	if err := png.Encode(&buf, img); err != nil {
		return nil, err
	}
	return buf.Bytes(), nil
}

func (r *Renderer) buildRequestClient(sameOrigin bool) *http.Client {
	if !sameOrigin {
		base := *r.httpClient
		base.CheckRedirect = func(req *http.Request, via []*http.Request) error {
			if len(via) >= 10 {
				return fmt.Errorf("too many redirects")
			}
			req.Header.Del("Authorization")
			return nil
		}
		return &base
	}

	src := r.httpClient
	if r.authHTTPClient != nil {
		src = r.authHTTPClient
	}
	// 复制客户端外壳，防止跨源重定向泄露 Authorization 且不污染调用方客户端。
	clone := *src
	apiBase := r.apiBaseURL
	origCheckRedirect := src.CheckRedirect
	clone.CheckRedirect = func(req *http.Request, via []*http.Request) error {
		if len(via) >= 10 {
			return fmt.Errorf("too many redirects")
		}
		if !IsSameOrigin(req.URL.String(), apiBase) {
			req.Header.Del("Authorization")
			// 跨源重定向时拒绝沿用带 SessionTransport 注入的客户端，直接中止以避免泄漏令牌。
			if r.authHTTPClient != nil {
				return fmt.Errorf("拒绝跨源重定向以保护认证凭据")
			}
		}
		if origCheckRedirect != nil {
			return origCheckRedirect(req, via)
		}
		return nil
	}
	return &clone
}

// EncodeKittyAPC 将 PNG 字节编码为标准的 Kitty Graphics Protocol APC 转义序列。
// 分块大小上限为 4096 字节，首块带传输控制参数，后续分块使用 m=1/m=0 标识。
func EncodeKittyAPC(pngData []byte, opts EncodeOptions) string {
	encoded := base64.StdEncoding.EncodeToString(pngData)
	if len(encoded) == 0 {
		return ""
	}

	var header strings.Builder
	header.WriteString("a=T,f=100,t=d")
	if opts.Cols > 0 {
		fmt.Fprintf(&header, ",c=%d", opts.Cols)
	}
	if opts.Rows > 0 {
		fmt.Fprintf(&header, ",r=%d", opts.Rows)
	}

	var out strings.Builder
	for offset := 0; offset < len(encoded); offset += kittyChunkSize {
		end := min(offset+kittyChunkSize, len(encoded))
		isFirst := offset == 0
		isLast := end == len(encoded)
		more := "1"
		if isLast {
			more = "0"
		}

		out.WriteString("\x1b_G")
		if isFirst {
			out.WriteString(header.String())
			out.WriteString(",m=")
			out.WriteString(more)
		} else {
			out.WriteString("m=")
			out.WriteString(more)
		}
		out.WriteByte(';')
		out.WriteString(encoded[offset:end])
		out.WriteString("\x1b\\")
	}
	return out.String()
}
