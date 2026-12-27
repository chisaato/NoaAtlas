package auth

import (
	"bytes"
	"context"
	"crypto/sha256"
	"encoding/base64"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"github.com/google/uuid"
	"github.com/zalando/go-keyring"

	"noa-atlas/cli/internal/api"
)

type failingKeyring struct{}

func (failingKeyring) Get(string, string) (string, error)    { return "", errors.New("dbus unavailable") }
func (failingKeyring) Set(string, string, string) error      { return errors.New("dbus unavailable") }
func (failingKeyring) Delete(string, string) error           { return errors.New("dbus unavailable") }

func TestFallbackStore_Uses0600FileAndIsolatesProfiles(t *testing.T) {
	tmp := t.TempDir()
	credsPath := filepath.Join(tmp, "credentials.json")
	store := NewFallbackStore(failingKeyring{}, credsPath)

	if err := store.Set("work", &Credentials{AuthType: "pat", PAT: "pat-work"}); err != nil {
		t.Fatalf("Set work: %v", err)
	}
	if err := store.Set("personal", &Credentials{AuthType: "pat", PAT: "pat-personal"}); err != nil {
		t.Fatalf("Set personal: %v", err)
	}
	if store.Backend() != "file" {
		t.Fatalf("expected fallback backend 'file', got %q", store.Backend())
	}

	info, err := os.Stat(credsPath)
	if err != nil {
		t.Fatalf("stat credentials.json: %v", err)
	}
	if perm := info.Mode().Perm(); perm != 0o600 {
		t.Fatalf("expected credentials.json mode 0600, got %o", perm)
	}

	w, err := store.Get("work")
	if err != nil || w == nil || w.PAT != "pat-work" {
		t.Fatalf("unexpected work creds: %+v, err=%v", w, err)
	}
	p, err := store.Get("personal")
	if err != nil || p == nil || p.PAT != "pat-personal" {
		t.Fatalf("unexpected personal creds: %+v, err=%v", p, err)
	}

	if err := store.Delete("work"); err != nil {
		t.Fatalf("Delete work: %v", err)
	}
	if wAfter, _ := store.Get("work"); wAfter != nil {
		t.Fatalf("expected work creds deleted")
	}
	if pAfter, _ := store.Get("personal"); pAfter == nil || pAfter.PAT != "pat-personal" {
		t.Fatalf("expected personal creds untouched")
	}
}

func TestSessionTransport_ConcurrentRefreshSerializedByFlock(t *testing.T) {
	tmp := t.TempDir()
	store := NewFileStore(filepath.Join(tmp, "credentials.json"))
	lockPath := filepath.Join(tmp, "refresh.lock")

	var refreshCalls atomic.Int32
	var currentRefreshMu sync.Mutex
	validRefresh := "rt-v1"
	validAccess := "at-v1"

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/api/auth/refresh":
			n := refreshCalls.Add(1)
			time.Sleep(40 * time.Millisecond)
			var req api.RefreshRequest
			_ = json.NewDecoder(r.Body).Decode(&req)

			currentRefreshMu.Lock()
			defer currentRefreshMu.Unlock()
			if req.RefreshToken != validRefresh {
				w.Header().Set("Content-Type", "application/json")
				w.WriteHeader(http.StatusUnauthorized)
				_ = json.NewEncoder(w).Encode(api.ApiErrorResponse{Code: "refresh_token_reused", Error: "reused"})
				return
			}
			validRefresh = "rt-v2"
			validAccess = "at-v2"
			w.Header().Set("Content-Type", "application/json")
			_ = json.NewEncoder(w).Encode(api.AuthSessionResponse{
				AccessToken:      validAccess,
				AccessExpiresAt:  time.Now().Add(15 * time.Minute),
				RefreshToken:     validRefresh,
				RefreshExpiresAt: time.Now().Add(30 * 24 * time.Hour),
				User: api.AuthUserDto{
					PrincipalId: uuid.New(),
					Username:    "alice",
					DisplayName: "Alice",
					Kind:        api.Human,
				},
			})
			_ = n
		case "/api/me":
			if r.Header.Get("Authorization") != "Bearer at-v2" {
				w.WriteHeader(http.StatusUnauthorized)
				return
			}
			w.Header().Set("Content-Type", "application/json")
			_ = json.NewEncoder(w).Encode(api.PrincipalContext{
				PrincipalId: uuid.New(),
				DisplayName: "Alice",
			})
		default:
			w.WriteHeader(http.StatusNotFound)
		}
	}))
	defer srv.Close()

	if err := store.Set("default", &Credentials{
		AuthType:         "pkce",
		AccessToken:      validAccess,
		AccessExpiresAt:  time.Now().Add(-1 * time.Minute), // 已到期，触发并发主动续期
		RefreshToken:     validRefresh,
		RefreshExpiresAt: time.Now().Add(24 * time.Hour),
	}); err != nil {
		t.Fatalf("seed creds: %v", err)
	}

	httpClient := &http.Client{
		Transport: NewSessionTransport(SessionTransportOptions{
			BaseURL:  srv.URL,
			Profile:  "default",
			Store:    store,
			LockPath: lockPath,
		}),
	}
	client, err := api.NewAtlasClient(srv.URL, "", httpClient)
	if err != nil {
		t.Fatalf("NewAtlasClient: %v", err)
	}

	const workers = 8
	var wg sync.WaitGroup
	errs := make(chan error, workers)
	for i := 0; i < workers; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			me, err := client.GetMe(context.Background())
			if err != nil {
				errs <- err
				return
			}
			if me.DisplayName != "Alice" {
				errs <- errors.New("unexpected display name")
			}
		}()
	}
	wg.Wait()
	close(errs)
	for err := range errs {
		t.Fatalf("concurrent GetMe failed: %v", err)
	}

	if got := refreshCalls.Load(); got != 1 {
		t.Fatalf("expected exactly 1 refresh call under flock, got %d", got)
	}
}

func TestSessionTransport_Transient5xxPreservesCredentials_UnauthorizedClears(t *testing.T) {
	tmp := t.TempDir()
	store := NewFileStore(filepath.Join(tmp, "credentials.json"))
	lockPath := filepath.Join(tmp, "refresh.lock")

	var status atomic.Int32
	status.Store(http.StatusServiceUnavailable)

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path == "/api/auth/refresh" {
			w.WriteHeader(int(status.Load()))
			return
		}
		w.WriteHeader(http.StatusUnauthorized)
	}))
	defer srv.Close()

	_ = store.Set("default", &Credentials{
		AuthType:        "pkce",
		AccessToken:     "expired",
		AccessExpiresAt: time.Now().Add(-time.Minute),
		RefreshToken:    "rt-keep",
	})

	client, _ := api.NewAtlasClient(srv.URL, "", &http.Client{
		Transport: NewSessionTransport(SessionTransportOptions{
			BaseURL:  srv.URL,
			Profile:  "default",
			Store:    store,
			LockPath: lockPath,
		}),
	})

	// 503 瞬断：必须返回 ErrTransient 且保留本地凭据
	if _, err := client.GetMe(context.Background()); !errors.Is(err, ErrTransient) {
		t.Fatalf("expected ErrTransient on 503, got %v", err)
	}
	if creds, _ := store.Get("default"); creds == nil || creds.RefreshToken != "rt-keep" {
		t.Fatalf("expected credentials preserved after 503, got %+v", creds)
	}

	// 401 明确认证失效：必须清理本地凭据
	status.Store(http.StatusUnauthorized)
	if _, err := client.GetMe(context.Background()); err == nil {
		t.Fatalf("expected error on 401")
	}
	if creds, _ := store.Get("default"); creds != nil {
		t.Fatalf("expected credentials cleared after 401, got %+v", creds)
	}
}

func TestLoginPKCE_BrowserCallbackAndManualModes(t *testing.T) {
	var savedChallenge string
	var savedState string
	var savedRedirect string

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/api/auth/cli/authorize":
			var req api.CreateCliAuthRequestDto
			_ = json.NewDecoder(r.Body).Decode(&req)
			savedChallenge = req.CodeChallenge
			savedState = req.State
			if req.RedirectUri != nil {
				savedRedirect = *req.RedirectUri
			} else {
				savedRedirect = ""
			}
			mode := "manual"
			if savedRedirect != "" {
				mode = "callback"
			}
			w.Header().Set("Content-Type", "application/json")
			w.WriteHeader(http.StatusCreated)
			_ = json.NewEncoder(w).Encode(api.CliAuthRequestCreatedDto{
				RequestId:  uuid.New(),
				Mode:       mode,
				ClientName: "atlas CLI",
				ExpiresAt:  time.Now().Add(10 * time.Minute),
			})
		case "/api/auth/cli/token":
			var req api.CliTokenExchangeRequestDto
			_ = json.NewDecoder(r.Body).Decode(&req)
			sum := sha256.Sum256([]byte(req.CodeVerifier))
			gotChallenge := base64.RawURLEncoding.EncodeToString(sum[:])
			if req.Code != "one-time-code" || gotChallenge != savedChallenge {
				w.WriteHeader(http.StatusUnauthorized)
				return
			}
			w.Header().Set("Content-Type", "application/json")
			_ = json.NewEncoder(w).Encode(api.AuthSessionResponse{
				AccessToken:      "at-pkce",
				AccessExpiresAt:  time.Now().Add(15 * time.Minute),
				RefreshToken:     "rt-pkce",
				RefreshExpiresAt: time.Now().Add(30 * 24 * time.Hour),
				User: api.AuthUserDto{
					PrincipalId: uuid.New(),
					Username:    "bob",
					DisplayName: "Bob",
					Kind:        api.Human,
				},
			})
		default:
			w.WriteHeader(http.StatusNotFound)
		}
	}))
	defer srv.Close()

	// 1. 浏览器回调模式
	var out bytes.Buffer
	creds, err := LoginPKCE(context.Background(), PKCELoginOptions{
		APIURL:      srv.URL,
		FrontendURL: "https://app.noa.test",
		Out:         &out,
		OpenURL: func(authURL string) error {
			if !strings.HasPrefix(authURL, "https://app.noa.test/cli/authorize?request_id=") {
				return errors.New("unexpected authorize URL: " + authURL)
			}
			go func() {
				_, _ = http.Get(savedRedirect + "?code=one-time-code&state=" + savedState)
			}()
			return nil
		},
	})
	if err != nil {
		t.Fatalf("browser PKCE login failed: %v", err)
	}
	if creds.AccessToken != "at-pkce" || creds.Username != "bob" {
		t.Fatalf("unexpected creds: %+v", creds)
	}

	// 2. --no-browser 手动模式
	out.Reset()
	manualCreds, err := LoginPKCE(context.Background(), PKCELoginOptions{
		APIURL:      srv.URL,
		FrontendURL: "https://app.noa.test",
		NoBrowser:   true,
		In:          strings.NewReader("one-time-code\n"),
		Out:         &out,
	})
	if err != nil {
		t.Fatalf("manual PKCE login failed: %v", err)
	}
	if manualCreds.RefreshToken != "rt-pkce" {
		t.Fatalf("unexpected manual creds: %+v", manualCreds)
	}
	if !strings.Contains(out.String(), "https://app.noa.test/cli/authorize?request_id=") {
		t.Fatalf("expected authorize URL printed in output, got: %s", out.String())
	}
}

func TestSessionTransport_IsBypassPathExactMatch(t *testing.T) {
	if !isBypassPath("/api/auth/cli/authorize") {
		t.Fatal("expected /api/auth/cli/authorize to bypass auth")
	}
	for _, p := range []string{
		"/api/auth/cli/authorize/01900000-0000-7000-8000-000000000001",
		"/api/auth/cli/authorize/01900000-0000-7000-8000-000000000001/approve",
		"/api/auth/cli/authorize/01900000-0000-7000-8000-000000000001/deny",
	} {
		if isBypassPath(p) {
			t.Fatalf("expected %s NOT to bypass auth", p)
		}
	}

	tmp := t.TempDir()
	store := NewFileStore(filepath.Join(tmp, "credentials.json"))
	_ = store.Set("default", &Credentials{
		AuthType:        "pkce",
		AccessToken:     "at-live",
		AccessExpiresAt: time.Now().Add(10 * time.Minute),
	})

	var gotAuth map[string]string
	mu := sync.Mutex{}
	gotAuth = map[string]string{}
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		mu.Lock()
		gotAuth[r.URL.Path] = r.Header.Get("Authorization")
		mu.Unlock()
		w.WriteHeader(http.StatusOK)
	}))
	defer srv.Close()

	httpClient := &http.Client{
		Transport: NewSessionTransport(SessionTransportOptions{
			BaseURL: srv.URL,
			Profile: "default",
			Store:   store,
		}),
	}
	for _, p := range []string{"/api/auth/cli/authorize", "/api/auth/cli/authorize/req-1"} {
		resp, err := httpClient.Get(srv.URL + p)
		if err != nil {
			t.Fatalf("GET %s: %v", p, err)
		}
		_ = resp.Body.Close()
	}

	if gotAuth["/api/auth/cli/authorize"] != "" {
		t.Fatalf("expected no Authorization header on /api/auth/cli/authorize, got %q", gotAuth["/api/auth/cli/authorize"])
	}
	if gotAuth["/api/auth/cli/authorize/req-1"] != "Bearer at-live" {
		t.Fatalf("expected Bearer header on /api/auth/cli/authorize/req-1, got %q", gotAuth["/api/auth/cli/authorize/req-1"])
	}
}

type syncBuffer struct {
	mu  sync.Mutex
	buf bytes.Buffer
}

func (b *syncBuffer) Write(p []byte) (int, error) {
	b.mu.Lock()
	defer b.mu.Unlock()
	return b.buf.Write(p)
}

func (b *syncBuffer) String() string {
	b.mu.Lock()
	defer b.mu.Unlock()
	return b.buf.String()
}

func TestLoginPKCE_HeadlessModePrintsURLWithoutOpeningBrowser(t *testing.T) {
	var mu sync.Mutex
	var savedChallenge string
	var savedState string
	var savedRedirect string

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/api/auth/cli/authorize":
			var req api.CreateCliAuthRequestDto
			_ = json.NewDecoder(r.Body).Decode(&req)
			mu.Lock()
			savedChallenge = req.CodeChallenge
			savedState = req.State
			if req.RedirectUri != nil {
				savedRedirect = *req.RedirectUri
			}
			mu.Unlock()
			w.Header().Set("Content-Type", "application/json")
			w.WriteHeader(http.StatusCreated)
			_ = json.NewEncoder(w).Encode(api.CliAuthRequestCreatedDto{
				RequestId:  uuid.New(),
				Mode:       "callback",
				ClientName: "atlas CLI",
				ExpiresAt:  time.Now().Add(10 * time.Minute),
			})
		case "/api/auth/cli/token":
			var req api.CliTokenExchangeRequestDto
			_ = json.NewDecoder(r.Body).Decode(&req)
			sum := sha256.Sum256([]byte(req.CodeVerifier))
			gotChallenge := base64.RawURLEncoding.EncodeToString(sum[:])
			mu.Lock()
			expectedChallenge := savedChallenge
			mu.Unlock()
			if req.Code != "one-time-code" || gotChallenge != expectedChallenge {
				w.WriteHeader(http.StatusUnauthorized)
				return
			}
			w.Header().Set("Content-Type", "application/json")
			_ = json.NewEncoder(w).Encode(api.AuthSessionResponse{
				AccessToken:      "at-headless",
				AccessExpiresAt:  time.Now().Add(15 * time.Minute),
				RefreshToken:     "rt-headless",
				RefreshExpiresAt: time.Now().Add(30 * 24 * time.Hour),
				User: api.AuthUserDto{
					PrincipalId: uuid.New(),
					Username:    "carol",
					DisplayName: "Carol",
					Kind:        api.Human,
				},
			})
		default:
			w.WriteHeader(http.StatusNotFound)
		}
	}))
	defer srv.Close()

	var out syncBuffer
	var openCalled atomic.Bool
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()

	type result struct {
		creds *Credentials
		err   error
	}
	resCh := make(chan result, 1)
	go func() {
		creds, err := LoginPKCE(ctx, PKCELoginOptions{
			APIURL:      srv.URL,
			FrontendURL: "https://app.noa.test",
			Headless:    true,
			Out:         &out,
			OpenURL: func(string) error {
				openCalled.Store(true)
				return errors.New("OpenURL should not be called in headless mode")
			},
		})
		resCh <- result{creds: creds, err: err}
	}()

	deadline := time.Now().Add(3 * time.Second)
	var authLine, redirectURL, stateVal string
	for time.Now().Before(deadline) {
		lines := strings.Split(out.String(), "\n")
		for _, line := range lines {
			if strings.HasPrefix(line, "https://app.noa.test/cli/authorize?request_id=") {
				authLine = line
				break
			}
		}
		mu.Lock()
		redirectURL = savedRedirect
		stateVal = savedState
		mu.Unlock()
		if authLine != "" && redirectURL != "" {
			break
		}
		time.Sleep(10 * time.Millisecond)
	}
	if authLine == "" {
		t.Fatalf("expected standalone authorize URL line in output, got: %q", out.String())
	}

	resp, err := http.Get(redirectURL + "?code=one-time-code&state=" + stateVal)
	if err != nil {
		t.Fatalf("simulated callback failed: %v", err)
	}
	_ = resp.Body.Close()

	res := <-resCh
	if res.err != nil {
		t.Fatalf("headless PKCE login failed: %v", res.err)
	}
	if openCalled.Load() {
		t.Fatal("expected OpenURL NOT to be called in headless mode")
	}
	if res.creds.AccessToken != "at-headless" || res.creds.Username != "carol" {
		t.Fatalf("unexpected creds: %+v", res.creds)
	}
}

func TestDetectLoginEnvMode(t *testing.T) {
	makeEnv := func(kv map[string]string) func(string) string {
		return func(key string) string { return kv[key] }
	}

	nonTTYIn := strings.NewReader("")
	var nonTTYOut bytes.Buffer

	cases := []struct {
		name string
		goos string
		env  map[string]string
		want LoginEnvMode
	}{
		{
			name: "ATLAS_HEADLESS=1 forces headless",
			goos: "darwin",
			env:  map[string]string{"ATLAS_HEADLESS": "1"},
			want: LoginEnvHeadless,
		},
		{
			name: "ATLAS_HEADLESS=0 forces browser even in CI non-TTY",
			goos: "linux",
			env:  map[string]string{"ATLAS_HEADLESS": "0", "CI": "true"},
			want: LoginEnvBrowser,
		},
		{
			name: "non-TTY input defaults to headless",
			goos: "linux",
			env:  map[string]string{"DISPLAY": ":0"},
			want: LoginEnvHeadless,
		},
		{
			name: "CI=true defaults to headless",
			goos: "darwin",
			env:  map[string]string{"CI": "true"},
			want: LoginEnvHeadless,
		},
		{
			name: "invalid ATLAS_HEADLESS falls back to detection",
			goos: "linux",
			env:  map[string]string{"ATLAS_HEADLESS": "maybe", "DISPLAY": ":0"},
			want: LoginEnvHeadless,
		},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			got := DetectLoginEnvMode(nonTTYIn, &nonTTYOut, tc.goos, makeEnv(tc.env))
			if got != tc.want {
				t.Fatalf("DetectLoginEnvMode() = %v, want %v", got, tc.want)
			}
		})
	}
}

func TestNewDefaultStore_RespectsAtlasNoKeyringEnv(t *testing.T) {
	t.Setenv("ATLAS_NO_KEYRING", "1")
	credsPath := filepath.Join(t.TempDir(), "credentials.json")
	store := NewDefaultStore(credsPath)

	if store.Backend() != "file" {
		t.Fatalf("expected initial backend 'file' when ATLAS_NO_KEYRING=1, got %q", store.Backend())
	}
	if err := store.Set("isolated", &Credentials{AuthType: "pat", PAT: "pat-isolated"}); err != nil {
		t.Fatalf("Set isolated: %v", err)
	}
	if store.Backend() != "file" {
		t.Fatalf("expected backend 'file' after Set, got %q", store.Backend())
	}
	if _, err := os.Stat(credsPath); err != nil {
		t.Fatalf("expected credentials file to be written at %s: %v", credsPath, err)
	}
	got, err := store.Get("isolated")
	if err != nil || got == nil || got.PAT != "pat-isolated" {
		t.Fatalf("unexpected creds: %+v, err=%v", got, err)
	}
}

type memoryKeyring struct {
	mu      sync.Mutex
	entries map[string]map[string]string
}

func newMemoryKeyring() *memoryKeyring {
	return &memoryKeyring{entries: map[string]map[string]string{}}
}

func (m *memoryKeyring) Get(service, user string) (string, error) {
	m.mu.Lock()
	defer m.mu.Unlock()
	if svc, ok := m.entries[service]; ok {
		if val, ok := svc[user]; ok {
			return val, nil
		}
	}
	return "", keyring.ErrNotFound
}

func (m *memoryKeyring) Set(service, user, password string) error {
	m.mu.Lock()
	defer m.mu.Unlock()
	if m.entries[service] == nil {
		m.entries[service] = map[string]string{}
	}
	m.entries[service][user] = password
	return nil
}

func (m *memoryKeyring) Delete(service, user string) error {
	m.mu.Lock()
	defer m.mu.Unlock()
	if svc, ok := m.entries[service]; ok {
		if _, exists := svc[user]; exists {
			delete(svc, user)
			return nil
		}
	}
	return keyring.ErrNotFound
}

func TestResolveKeyringService_DefaultAndOverride(t *testing.T) {
	makeEnv := func(val string) func(string) string {
		return func(key string) string {
			if key == "ATLAS_KEYRING_SERVICE" {
				return val
			}
			return ""
		}
	}

	if got := ResolveKeyringService(nil); got != defaultKeyringServiceName {
		t.Fatalf("ResolveKeyringService(nil) = %q, want %q", got, defaultKeyringServiceName)
	}
	if got := ResolveKeyringService(makeEnv("")); got != defaultKeyringServiceName {
		t.Fatalf("ResolveKeyringService(empty) = %q, want %q", got, defaultKeyringServiceName)
	}
	if got := ResolveKeyringService(makeEnv("   \t  ")); got != defaultKeyringServiceName {
		t.Fatalf("ResolveKeyringService(whitespace) = %q, want %q", got, defaultKeyringServiceName)
	}
	if got := ResolveKeyringService(makeEnv("  noa-atlas-cli-test-123  ")); got != "noa-atlas-cli-test-123" {
		t.Fatalf("ResolveKeyringService(custom) = %q, want %q", got, "noa-atlas-cli-test-123")
	}
}

func TestFallbackStore_KeyringServiceIsolation(t *testing.T) {
	kr := newMemoryKeyring()
	defaultPath := filepath.Join(t.TempDir(), "default-creds.json")
	isolatedPath := filepath.Join(t.TempDir(), "isolated-creds.json")

	// 默认 service 先写入宿主机凭据
	t.Setenv("ATLAS_KEYRING_SERVICE", "")
	defaultStore := NewFallbackStore(kr, defaultPath)
	if defaultStore.ServiceName() != defaultKeyringServiceName {
		t.Fatalf("expected default service %q, got %q", defaultKeyringServiceName, defaultStore.ServiceName())
	}
	if err := defaultStore.Set("default", &Credentials{AuthType: "pat", PAT: "pat-host"}); err != nil {
		t.Fatalf("defaultStore.Set: %v", err)
	}

	// 自定义 ATLAS_KEYRING_SERVICE 写入、读取、删除均不污染默认 service
	t.Setenv("ATLAS_KEYRING_SERVICE", "noa-atlas-cli-test-iso")
	isolatedStore := NewFallbackStore(kr, isolatedPath)
	if isolatedStore.ServiceName() != "noa-atlas-cli-test-iso" {
		t.Fatalf("expected isolated service %q, got %q", "noa-atlas-cli-test-iso", isolatedStore.ServiceName())
	}

	// 写入前隔离 service 不应读取到默认 service 的凭据
	if got, err := isolatedStore.Get("default"); err != nil || got != nil {
		t.Fatalf("expected nil creds before Set on isolated service, got %+v, err=%v", got, err)
	}

	if err := isolatedStore.Set("default", &Credentials{AuthType: "pat", PAT: "pat-test"}); err != nil {
		t.Fatalf("isolatedStore.Set: %v", err)
	}
	if isolatedStore.Backend() != "keyring" {
		t.Fatalf("expected keyring backend, got %q", isolatedStore.Backend())
	}

	gotIso, err := isolatedStore.Get("default")
	if err != nil || gotIso == nil || gotIso.PAT != "pat-test" {
		t.Fatalf("expected isolated PAT, got %+v, err=%v", gotIso, err)
	}

	// 宿主机默认 service 凭据完全不受影响
	gotHost, err := defaultStore.Get("default")
	if err != nil || gotHost == nil || gotHost.PAT != "pat-host" {
		t.Fatalf("expected host PAT untouched, got %+v, err=%v", gotHost, err)
	}

	// 删除隔离 service 的 default profile 不影响宿主机默认 service
	if err := isolatedStore.Delete("default"); err != nil {
		t.Fatalf("isolatedStore.Delete: %v", err)
	}
	if afterIso, _ := isolatedStore.Get("default"); afterIso != nil {
		t.Fatalf("expected isolated creds deleted, got %+v", afterIso)
	}
	if afterHost, err := defaultStore.Get("default"); err != nil || afterHost == nil || afterHost.PAT != "pat-host" {
		t.Fatalf("expected host PAT still intact after isolated delete, got %+v, err=%v", afterHost, err)
	}
}
