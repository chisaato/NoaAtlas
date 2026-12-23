package media_test

import (
	"bytes"
	"context"
	"encoding/base64"
	"image"
	"image/color"
	"image/png"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"noa-atlas/cli/internal/media"
)

func makePNGBytes(t *testing.T, w, h int) []byte {
	t.Helper()
	img := image.NewRGBA(image.Rect(0, 0, w, h))
	for y := range h {
		for x := range w {
			img.Set(x, y, color.RGBA{R: uint8(x % 256), G: uint8(y % 256), B: 180, A: 255})
		}
	}
	var buf bytes.Buffer
	if err := png.Encode(&buf, img); err != nil {
		t.Fatalf("encode png: %v", err)
	}
	return buf.Bytes()
}

func mapGetenv(m map[string]string) func(string) string {
	return func(k string) string {
		return m[k]
	}
}

func TestDetectKitty(t *testing.T) {
	cases := []struct {
		name     string
		env      map[string]string
		isTTY    bool
		noImages bool
		want     bool
	}{
		{"kitty window id on tty", map[string]string{"KITTY_WINDOW_ID": "1"}, true, false, true},
		{"term xterm-kitty on tty", map[string]string{"TERM": "xterm-kitty"}, true, false, true},
		{"ghostty resources dir on tty", map[string]string{"GHOSTTY_RESOURCES_DIR": "/usr/share/ghostty"}, true, false, true},
		{"term program ghostty on tty", map[string]string{"TERM_PROGRAM": "ghostty"}, true, false, true},
		{"wezterm executable on tty", map[string]string{"WEZTERM_EXECUTABLE": "/usr/bin/wezterm-gui"}, true, false, true},
		{"term program wezterm on tty", map[string]string{"TERM_PROGRAM": "WezTerm"}, true, false, true},
		{"unsupported terminal on tty", map[string]string{"TERM": "xterm-256color"}, true, false, false},
		{"non tty pipe disables kitty", map[string]string{"KITTY_WINDOW_ID": "1"}, false, false, false},
		{"no-images flag disables kitty", map[string]string{"KITTY_WINDOW_ID": "1"}, true, true, false},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got := media.DetectKitty(mapGetenv(tc.env), tc.isTTY, tc.noImages)
			if got != tc.want {
				t.Fatalf("DetectKitty() = %v, want %v", got, tc.want)
			}
		})
	}
}

func TestEncodeKittyAPC_SingleAndChunked(t *testing.T) {
	t.Run("single chunk", func(t *testing.T) {
		small := makePNGBytes(t, 2, 2)
		seq := media.EncodeKittyAPC(small, media.EncodeOptions{})
		if !strings.HasPrefix(seq, "\x1b_Ga=T,f=100,t=d,m=0;") || !strings.HasSuffix(seq, "\x1b\\") {
			t.Fatalf("unexpected single chunk APC sequence: %q", seq)
		}
		payload := strings.TrimSuffix(strings.TrimPrefix(seq, "\x1b_Ga=T,f=100,t=d,m=0;"), "\x1b\\")
		decoded, err := base64.StdEncoding.DecodeString(payload)
		if err != nil {
			t.Fatalf("payload is not valid base64: %v", err)
		}
		if !bytes.Equal(decoded, small) {
			t.Fatalf("decoded bytes mismatch")
		}
	})

	t.Run("multiple chunks", func(t *testing.T) {
		// Create a large enough payload that exceeds 4096 base64 chars.
		large := make([]byte, 4000)
		for i := range large {
			large[i] = byte(i % 251)
		}
		seq := media.EncodeKittyAPC(large, media.EncodeOptions{Cols: 20, Rows: 10})
		frames := strings.Split(seq, "\x1b\\")
		// Last element after final terminator is empty.
		if frames[len(frames)-1] != "" {
			t.Fatalf("expected sequence to end with ST terminator")
		}
		frames = frames[:len(frames)-1]
		if len(frames) < 2 {
			t.Fatalf("expected multiple chunks, got %d", len(frames))
		}
		if !strings.HasPrefix(frames[0], "\x1b_Ga=T,f=100,t=d,c=20,r=10,m=1;") {
			t.Fatalf("unexpected first frame header: %q", frames[0][:min(60, len(frames[0]))])
		}
		last := frames[len(frames)-1]
		if !strings.HasPrefix(last, "\x1b_Gm=0;") {
			t.Fatalf("unexpected last frame header: %q", last[:min(30, len(last))])
		}

		var b64 strings.Builder
		for _, f := range frames {
			_, payload, ok := strings.Cut(f, ";")
			if !ok {
				t.Fatalf("frame missing semicolon separator: %q", f)
			}
			b64.WriteString(payload)
		}
		decoded, err := base64.StdEncoding.DecodeString(b64.String())
		if err != nil {
			t.Fatalf("reassembled base64 invalid: %v", err)
		}
		if !bytes.Equal(decoded, large) {
			t.Fatalf("reassembled bytes mismatch")
		}
	})
}

func TestRenderer_MarkdownAndAvatar(t *testing.T) {
	pngData := makePNGBytes(t, 4, 4)
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/ok.png":
			w.Header().Set("Content-Type", "image/png")
			_, _ = w.Write(pngData)
		case "/avatar.png":
			w.Header().Set("Content-Type", "image/png")
			_, _ = w.Write(pngData)
		case "/big.png":
			w.Header().Set("Content-Type", "image/png")
			_, _ = w.Write(make([]byte, 1024))
		case "/404.png":
			w.WriteHeader(http.StatusNotFound)
		default:
			w.Header().Set("Content-Type", "text/plain")
			_, _ = w.Write([]byte("not an image"))
		}
	}))
	t.Cleanup(srv.Close)

	t.Run("kitty enabled renders APC sequences", func(t *testing.T) {
		r := media.NewRenderer(media.Options{
			Enabled:     true,
			HTTPClient:  srv.Client(),
			Timeout:     2 * time.Second,
			MaxBytes:    512,
			AvatarCols:  2,
			AvatarRows:  1,
		})
		md := "See screenshot: ![UI](" + srv.URL + "/ok.png)"
		out := r.RenderMarkdown(context.Background(), md)
		if !strings.Contains(out, "\x1b_Ga=T,f=100,t=d,m=0;") || !strings.Contains(out, "\x1b\\") {
			t.Fatalf("expected Kitty APC sequence in output, got: %q", out)
		}

		av := r.RenderAvatar(context.Background(), srv.URL+"/avatar.png", "alice")
		if !strings.Contains(av, "\x1b_Ga=T,f=100,t=d,c=2,r=1,m=0;") {
			t.Fatalf("expected Kitty APC avatar sequence, got: %q", av)
		}
	})

	t.Run("disabled degrades cleanly with zero escape sequences", func(t *testing.T) {
		r := media.NewRenderer(media.Options{Enabled: false})
		md := "Before ![arch diagram](" + srv.URL + "/ok.png) and ![](" + srv.URL + "/avatar.png)"
		out := r.RenderMarkdown(context.Background(), md)
		if strings.Contains(out, "\x1b") {
			t.Fatalf("fallback output leaked escape sequence: %q", out)
		}
		if !strings.Contains(out, "[Image: arch diagram]("+srv.URL+"/ok.png)") {
			t.Fatalf("expected readable placeholder, got: %s", out)
		}
		if !strings.Contains(out, "[Image: image]("+srv.URL+"/avatar.png)") {
			t.Fatalf("expected default alt placeholder, got: %s", out)
		}

		av := r.RenderAvatar(context.Background(), srv.URL+"/avatar.png", "alice")
		if strings.Contains(av, "\x1b") {
			t.Fatalf("avatar fallback leaked escape sequence: %q", av)
		}
		if av != "[Image: alice]("+srv.URL+"/avatar.png)" {
			t.Fatalf("unexpected avatar fallback: %q", av)
		}
	})

	t.Run("fetch failure oversized or invalid bytes fall back without escapes", func(t *testing.T) {
		r := media.NewRenderer(media.Options{
			Enabled:    true,
			HTTPClient: srv.Client(),
			Timeout:    2 * time.Second,
			MaxBytes:   256,
		})
		md := strings.Join([]string{
			"![missing](" + srv.URL + "/404.png)",
			"![huge](" + srv.URL + "/big.png)",
			"![bad](" + srv.URL + "/text.txt)",
			"![ftp](ftp://example.com/a.png)",
		}, "\n")
		out := r.RenderMarkdown(context.Background(), md)
		if strings.Contains(out, "\x1b") {
			t.Fatalf("error fallback leaked escape sequence: %q", out)
		}
		for _, want := range []string{
			"[Image: missing](" + srv.URL + "/404.png)",
			"[Image: huge](" + srv.URL + "/big.png)",
			"[Image: bad](" + srv.URL + "/text.txt)",
			"[Image: ftp](ftp://example.com/a.png)",
		} {
			if !strings.Contains(out, want) {
				t.Errorf("expected fallback %q in:\n%s", want, out)
			}
		}
	})
}

func TestIsSameOrigin(t *testing.T) {
	cases := []struct {
		target string
		base   string
		want   bool
	}{
		{"https://api.noa.test/api/attachments/1", "https://api.noa.test", true},
		{"https://api.noa.test:443/api/attachments/1", "https://api.noa.test", true},
		{"http://api.noa.test:80/api/attachments/1", "http://api.noa.test", true},
		{"HTTPS://API.NOA.TEST/api/attachments/1", "https://api.noa.test:443", true},
		{"http://api.noa.test/api/attachments/1", "https://api.noa.test", false},
		{"https://api.noa.test:8443/api/attachments/1", "https://api.noa.test", false},
		{"https://cdn.evil.test/api/attachments/1", "https://api.noa.test", false},
		{"https://api.noa.test/api/attachments/1", "", false},
	}

	for _, tc := range cases {
		if got := media.IsSameOrigin(tc.target, tc.base); got != tc.want {
			t.Errorf("IsSameOrigin(%q, %q) = %v, want %v", tc.target, tc.base, got, tc.want)
		}
	}
}

func TestRenderer_SameOriginBearerAuth(t *testing.T) {
	pngData := makePNGBytes(t, 3, 3)

	var (
		apiAuthHeader        string
		thirdPartyAuthHeader string
		diffPortAuthHeader   string
		redirectTargetAuth   string
	)

	thirdPartySrv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		thirdPartyAuthHeader = r.Header.Get("Authorization")
		redirectTargetAuth = r.Header.Get("Authorization")
		w.Header().Set("Content-Type", "image/png")
		_, _ = w.Write(pngData)
	}))
	t.Cleanup(thirdPartySrv.Close)

	diffPortSrv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		diffPortAuthHeader = r.Header.Get("Authorization")
		w.Header().Set("Content-Type", "image/png")
		_, _ = w.Write(pngData)
	}))
	t.Cleanup(diffPortSrv.Close)

	apiSrv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/api/attachments/1":
			apiAuthHeader = r.Header.Get("Authorization")
			if apiAuthHeader != "Bearer secret-token" {
				w.WriteHeader(http.StatusUnauthorized)
				return
			}
			w.Header().Set("Content-Type", "image/png")
			_, _ = w.Write(pngData)
		case "/api/attachments/redirect":
			http.Redirect(w, r, thirdPartySrv.URL+"/leaked.png", http.StatusFound)
		default:
			w.WriteHeader(http.StatusNotFound)
		}
	}))
	t.Cleanup(apiSrv.Close)

	r := media.NewRenderer(media.Options{
		Enabled:    true,
		HTTPClient: &http.Client{},
		APIBaseURL: apiSrv.URL,
		AuthTokenProvider: func(context.Context) string {
			return "secret-token"
		},
		Timeout: 2 * time.Second,
	})

	// 1. 同源 URL 携带 Authorization 并成功渲染 Kitty APC
	sameOriginOut := r.RenderMarkdown(context.Background(), "![shot]("+apiSrv.URL+"/api/attachments/1)")
	if !strings.Contains(sameOriginOut, "\x1b_Ga=T,f=100,t=d,m=0;") {
		t.Fatalf("expected same-origin image to render APC, got: %q", sameOriginOut)
	}
	if apiAuthHeader != "Bearer secret-token" {
		t.Fatalf("expected Bearer header on same-origin request, got %q", apiAuthHeader)
	}

	// 2. 第三方外链绝不携带 Authorization
	thirdPartyOut := r.RenderMarkdown(context.Background(), "![ext]("+thirdPartySrv.URL+"/ext.png)")
	if !strings.Contains(thirdPartyOut, "\x1b_Ga=T,f=100,t=d,m=0;") {
		t.Fatalf("expected third-party image to render APC, got: %q", thirdPartyOut)
	}
	if thirdPartyAuthHeader != "" {
		t.Fatalf("leaked Authorization header to third-party host: %q", thirdPartyAuthHeader)
	}

	// 3. 同主机不同端口（diffPortSrv 与 apiSrv 同为 127.0.0.1 但端口不同）绝不携带 Authorization
	_ = r.RenderMarkdown(context.Background(), "![port]("+diffPortSrv.URL+"/p.png)")
	if diffPortAuthHeader != "" {
		t.Fatalf("leaked Authorization header to different port: %q", diffPortAuthHeader)
	}

	// 4. 同源 302 重定向到第三方时绝不携带 Authorization
	redirectTargetAuth = "sentinel"
	_ = r.RenderMarkdown(context.Background(), "![redir]("+apiSrv.URL+"/api/attachments/redirect)")
	if redirectTargetAuth != "" && redirectTargetAuth != "sentinel" {
		t.Fatalf("leaked Authorization header across redirect: %q", redirectTargetAuth)
	}
}
