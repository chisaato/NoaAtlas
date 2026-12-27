package config

import "testing"

func TestResolveCoAuthorPriority(t *testing.T) {
	makeLookup := func(kv map[string]string) func(string) (string, bool) {
		return func(k string) (string, bool) {
			v, ok := kv[k]
			return v, ok
		}
	}

	// 1. --no-co-author 最高优先级，压过一切
	name, src := ResolveCoAuthor("Custom", true, "ProfileAI", makeLookup(map[string]string{
		"ATLAS_CO_AUTHOR": "EnvAI",
		"CLAUDECODE":      "1",
	}))
	if name != "" || src != "disabled" {
		t.Fatalf("expected disabled, got (%q, %q)", name, src)
	}

	// 2. --co-author 压过环境变量与 profile
	name, src = ResolveCoAuthor("FlagAI", false, "ProfileAI", makeLookup(map[string]string{
		"ATLAS_CO_AUTHOR": "EnvAI",
		"CLAUDECODE":      "1",
	}))
	if name != "FlagAI" || src != "flag" {
		t.Fatalf("expected FlagAI/flag, got (%q, %q)", name, src)
	}

	// 3. ATLAS_CO_AUTHOR 压过自动嗅探与 profile
	name, src = ResolveCoAuthor("", false, "ProfileAI", makeLookup(map[string]string{
		"ATLAS_CO_AUTHOR": "EnvAI",
		"CLAUDECODE":      "1",
	}))
	if name != "EnvAI" || src != "env" {
		t.Fatalf("expected EnvAI/env, got (%q, %q)", name, src)
	}

	// 4. ATLAS_CO_AUTHOR=off 显式关闭，压过自动嗅探与 profile
	name, src = ResolveCoAuthor("", false, "ProfileAI", makeLookup(map[string]string{
		"ATLAS_CO_AUTHOR": "off",
		"CLAUDECODE":      "1",
	}))
	if name != "" || src != "env-disabled" {
		t.Fatalf("expected env-disabled, got (%q, %q)", name, src)
	}

	// 5. ATLAS_CO_AUTHOR="" 空串也显式关闭，不穿透到自动嗅探
	name, src = ResolveCoAuthor("", false, "ProfileAI", makeLookup(map[string]string{
		"ATLAS_CO_AUTHOR": "",
		"CLAUDECODE":      "1",
	}))
	if name != "" || src != "env-disabled" {
		t.Fatalf("expected empty env env-disabled, got (%q, %q)", name, src)
	}

	// 6. 自动识别常见 Agent 环境
	name, src = ResolveCoAuthor("", false, "ProfileAI", makeLookup(map[string]string{
		"AGY_CONVERSATION_ID": "conv-123",
	}))
	if name != "Antigravity" || src != "auto-env" {
		t.Fatalf("expected Antigravity/auto-env, got (%q, %q)", name, src)
	}

	// 7. 回退到 Profile 默认值
	name, src = ResolveCoAuthor("", false, "ProfileAI", makeLookup(map[string]string{}))
	if name != "ProfileAI" || src != "profile" {
		t.Fatalf("expected ProfileAI/profile, got (%q, %q)", name, src)
	}

	// 8. 均未设置时为空（纯人类操作）
	name, src = ResolveCoAuthor("", false, "", makeLookup(map[string]string{}))
	if name != "" || src != "" {
		t.Fatalf("expected empty, got (%q, %q)", name, src)
	}
}
