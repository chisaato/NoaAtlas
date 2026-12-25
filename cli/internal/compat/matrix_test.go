package compat_test

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"net/http/httptest"
	"sync/atomic"
	"testing"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/compat"
)

func TestProbe_ModernServerAndCache(t *testing.T) {
	var hits atomic.Int32
	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path != "/api/meta" {
			http.NotFound(w, r)
			return
		}
		hits.Add(1)
		w.Header().Set("Content-Type", "application/json")
		_ = json.NewEncoder(w).Encode(map[string]any{
			"service":       "Noa.Atlas",
			"version":       "0.2.0",
			"commit":        "abc1234",
			"apiVersion":    2,
			"minCliVersion": "0.1.0",
			"capabilities":  []string{compat.CapLinksExtensible, compat.CapStarMapConstellation},
		})
	}))
	t.Cleanup(srv.Close)

	client, err := api.NewAtlasClient(srv.URL, "", srv.Client())
	if err != nil {
		t.Fatalf("new client: %v", err)
	}
	cfgDir := t.TempDir()

	p1, err := compat.Probe(context.Background(), client, cfgDir, "default", false)
	if err != nil {
		t.Fatalf("probe 1: %v", err)
	}
	if p1.Legacy || p1.APIVersion != 2 || !p1.HasCapability(compat.CapLinksExtensible) {
		t.Fatalf("unexpected profile: %+v", p1)
	}

	// 第二次应命中缓存
	p2, err := compat.Probe(context.Background(), client, cfgDir, "default", false)
	if err != nil {
		t.Fatalf("probe 2: %v", err)
	}
	if hits.Load() != 1 {
		t.Fatalf("expected 1 HTTP hit with cache, got %d", hits.Load())
	}
	if p2.Version != "0.2.0" {
		t.Fatalf("unexpected cached profile: %+v", p2)
	}

	// forceRefresh 应绕过缓存
	if _, err := compat.Probe(context.Background(), client, cfgDir, "default", true); err != nil {
		t.Fatalf("probe 3: %v", err)
	}
	if hits.Load() != 2 {
		t.Fatalf("expected 2 HTTP hits after forceRefresh, got %d", hits.Load())
	}
}

func TestProbe_Legacy404_AndCheckPolicies(t *testing.T) {
	srv := httptest.NewServer(http.NotFoundHandler())
	t.Cleanup(srv.Close)

	client, err := api.NewAtlasClient(srv.URL, "", srv.Client())
	if err != nil {
		t.Fatalf("new client: %v", err)
	}

	profile, err := compat.Probe(context.Background(), client, t.TempDir(), "legacy", false)
	if err != nil {
		t.Fatalf("probe legacy: %v", err)
	}
	if !profile.Legacy || profile.APIVersion != 1 {
		t.Fatalf("expected legacy apiVersion=1, got %+v", profile)
	}

	_, _, err = compat.Check(profile, compat.Requirement{
		Capability:    compat.CapLinksExtensible,
		MinAPIVersion: 2,
		Policy:        compat.PolicyHardError,
		Command:       "atlas get link-types",
	})
	var unsup *compat.UnsupportedError
	if !errors.As(err, &unsup) {
		t.Fatalf("expected UnsupportedError, got %v", err)
	}
	if unsup.ExitCode() != compat.ExitUnsupported {
		t.Fatalf("expected exit code %d, got %d", compat.ExitUnsupported, unsup.ExitCode())
	}

	degraded, warn, err := compat.Check(profile, compat.Requirement{
		Capability:    compat.CapTasksParentKey,
		MinAPIVersion: 2,
		Policy:        compat.PolicyDegradeWithWarning,
		Command:       "atlas view",
	})
	if err != nil || !degraded || warn == "" {
		t.Fatalf("expected degrade warning, got degraded=%v warn=%q err=%v", degraded, warn, err)
	}
}
