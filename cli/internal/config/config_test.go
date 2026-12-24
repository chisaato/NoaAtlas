package config

import (
	"os"
	"testing"
)

func TestSaveLoadAndEnvOverrides(t *testing.T) {
	tmp := t.TempDir()
	t.Setenv("XDG_CONFIG_HOME", tmp)
	t.Setenv("ATLAS_PROFILE", "")
	t.Setenv("ATLAS_API_URL", "")
	t.Setenv("ATLAS_TOKEN", "")

	dir, err := Dir()
	if err != nil {
		t.Fatalf("Dir() error: %v", err)
	}

	cfg := &Config{
		CurrentProfile: "work",
		Profiles: map[string]Profile{
			"work": {
				APIURL:         "https://work.api.test/",
				FrontendURL:    "https://work.app.test/",
				AuthType:       "pkce",
				DefaultProject: "OPS",
			},
			"staging": {
				APIURL:   "https://staging.api.test",
				AuthType: "pat",
			},
		},
	}
	if err := Save(dir, cfg); err != nil {
		t.Fatalf("Save() error: %v", err)
	}

	info, err := os.Stat(FilePath(dir))
	if err != nil {
		t.Fatalf("Stat config.yaml: %v", err)
	}
	if perm := info.Mode().Perm(); perm != 0o600 {
		t.Fatalf("expected config.yaml perm 0600, got %o", perm)
	}

	eff, err := ResolveEffective("")
	if err != nil {
		t.Fatalf("ResolveEffective() error: %v", err)
	}
	if eff.ProfileName != "work" || eff.APIURL != "https://work.api.test" {
		t.Fatalf("unexpected effective config: %+v", eff)
	}

	t.Setenv("ATLAS_PROFILE", "staging")
	t.Setenv("ATLAS_API_URL", "https://override.api.test/")
	t.Setenv("ATLAS_TOKEN", "pat-env-123")

	effEnv, err := ResolveEffective("")
	if err != nil {
		t.Fatalf("ResolveEffective() with env error: %v", err)
	}
	if effEnv.ProfileName != "staging" {
		t.Fatalf("expected staging profile, got %s", effEnv.ProfileName)
	}
	if effEnv.APIURL != "https://override.api.test" {
		t.Fatalf("expected env API URL override, got %s", effEnv.APIURL)
	}
	if effEnv.EnvToken != "pat-env-123" {
		t.Fatalf("expected env token, got %s", effEnv.EnvToken)
	}

	// flag 优先级高于 ATLAS_PROFILE
	effFlag, err := ResolveEffective("work")
	if err != nil {
		t.Fatalf("ResolveEffective(work) error: %v", err)
	}
	if effFlag.ProfileName != "work" {
		t.Fatalf("expected flag override work, got %s", effFlag.ProfileName)
	}
}

func TestWorkspaceResolutionPriority(t *testing.T) {
	tmp := t.TempDir()
	t.Setenv("XDG_CONFIG_HOME", tmp)
	t.Setenv("ATLAS_PROFILE", "")
	t.Setenv("ATLAS_API_URL", "")
	t.Setenv("ATLAS_TOKEN", "")
	t.Setenv("ATLAS_WORKSPACE", "")

	dir, err := Dir()
	if err != nil {
		t.Fatalf("Dir() error: %v", err)
	}

	cfg := &Config{
		CurrentProfile: "work",
		Profiles: map[string]Profile{
			"work": {
				APIURL:           "https://work.api.test",
				DefaultWorkspace: "ws-from-profile",
			},
		},
	}
	if err := Save(dir, cfg); err != nil {
		t.Fatalf("Save() error: %v", err)
	}

	// 1. 仅配置 profile.DefaultWorkspace 时生效
	effProfile, err := ResolveEffectiveWithWorkspace("", "")
	if err != nil {
		t.Fatalf("ResolveEffectiveWithWorkspace() error: %v", err)
	}
	if effProfile.Workspace != "ws-from-profile" {
		t.Fatalf("expected profile default_workspace ws-from-profile, got %q", effProfile.Workspace)
	}
	if effProfile.Profile.DefaultWorkspace != "ws-from-profile" {
		t.Fatalf("expected loaded profile DefaultWorkspace ws-from-profile, got %q", effProfile.Profile.DefaultWorkspace)
	}

	// 2. ATLAS_WORKSPACE 覆盖 profile.DefaultWorkspace
	t.Setenv("ATLAS_WORKSPACE", "ws-from-env")
	effEnv, err := ResolveEffectiveWithWorkspace("", "")
	if err != nil {
		t.Fatalf("ResolveEffectiveWithWorkspace() with env error: %v", err)
	}
	if effEnv.Workspace != "ws-from-env" {
		t.Fatalf("expected env ATLAS_WORKSPACE ws-from-env, got %q", effEnv.Workspace)
	}

	// 3. --workspace flag 覆盖 ATLAS_WORKSPACE 与 profile.DefaultWorkspace
	effFlag, err := ResolveEffectiveWithWorkspace("", "ws-from-flag")
	if err != nil {
		t.Fatalf("ResolveEffectiveWithWorkspace() with flag error: %v", err)
	}
	if effFlag.Workspace != "ws-from-flag" {
		t.Fatalf("expected flag workspace ws-from-flag, got %q", effFlag.Workspace)
	}
}
