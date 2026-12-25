package i18n_test

import (
	"os"
	"path/filepath"
	"regexp"
	"slices"
	"testing"

	"gopkg.in/yaml.v3"

	"noa-atlas/cli/internal/i18n"
)

var printfVerbRe = regexp.MustCompile(`%(?:\[\d+\])?[#0\- +]*(?:\d+|\*)?(?:\.(?:\d+|\*))?[vTtbcdoOqxXUeEfFgGspw]`)

func readLocaleMap(t *testing.T, name string) map[string]string {
	t.Helper()
	raw, err := os.ReadFile(filepath.Join("locales", name))
	if err != nil {
		t.Fatalf("read %s: %v", name, err)
	}
	m := make(map[string]string)
	if err := yaml.Unmarshal(raw, &m); err != nil {
		t.Fatalf("unmarshal %s: %v", name, err)
	}
	return m
}

func TestLocaleKeyAndPlaceholderParity(t *testing.T) {
	en := readLocaleMap(t, "en.yaml")
	zh := readLocaleMap(t, "zh-CN.yaml")

	if len(en) == 0 {
		t.Fatal("en.yaml must not be empty")
	}

	for k, enVal := range en {
		zhVal, ok := zh[k]
		if !ok {
			t.Errorf("zh-CN.yaml missing key %q", k)
			continue
		}
		enVerbs := printfVerbRe.FindAllString(enVal, -1)
		zhVerbs := printfVerbRe.FindAllString(zhVal, -1)
		if !slices.Equal(enVerbs, zhVerbs) {
			t.Errorf("placeholder mismatch for key %q: en=%v zh-CN=%v", k, enVerbs, zhVerbs)
		}
	}

	for k := range zh {
		if _, ok := en[k]; !ok {
			t.Errorf("zh-CN.yaml has extra orphan key %q not in en.yaml", k)
		}
	}
}

func TestNormalizeAndDetectSystemLang(t *testing.T) {
	cases := map[string]string{
		"zh_CN.UTF-8": "zh-CN",
		"zh_SG":       "zh-CN",
		"zh-Hans":     "zh-CN",
		"en_US.UTF-8": "en",
		"C":           "en",
		"POSIX":       "en",
		"ja_JP.UTF-8": "ja-JP",
	}
	for in, want := range cases {
		if got := i18n.NormalizeLang(in); got != want {
			t.Errorf("NormalizeLang(%q) = %q, want %q", in, got, want)
		}
	}

	t.Setenv("ATLAS_LANG", "")
	t.Setenv("LC_ALL", "")
	t.Setenv("LC_MESSAGES", "zh_CN.UTF-8")
	t.Setenv("LANG", "en_US.UTF-8")
	if got := i18n.ResolveLang("", ""); got != "zh-CN" {
		t.Fatalf("expected LC_MESSAGES zh-CN, got %q", got)
	}

	t.Setenv("ATLAS_LANG", "en")
	if got := i18n.ResolveLang("", "zh-CN"); got != "en" {
		t.Fatalf("expected ATLAS_LANG override en, got %q", got)
	}

	if got := i18n.ResolveLang("zh-CN", "en"); got != "zh-CN" {
		t.Fatalf("expected --lang override zh-CN, got %q", got)
	}
}

func TestLocalYAMLOverrideAndCommunityLocale(t *testing.T) {
	overrideDir := t.TempDir()
	// 部分覆盖 zh-CN 词条
	if err := os.WriteFile(filepath.Join(overrideDir, "zh-CN.yaml"), []byte("cmd.root.short: 自定义中文标题\n"), 0o600); err != nil {
		t.Fatalf("write zh-CN override: %v", err)
	}
	// 新增外部社区语言包 ja.yaml
	if err := os.WriteFile(filepath.Join(overrideDir, "ja.yaml"), []byte("cmd.root.short: NoaAtlas コマンドライン\n"), 0o600); err != nil {
		t.Fatalf("write ja locale: %v", err)
	}

	zhBundle := i18n.Load("zh-CN", overrideDir)
	if got := zhBundle.T("cmd.root.short"); got != "自定义中文标题" {
		t.Fatalf("expected overridden zh-CN string, got %q", got)
	}
	if got := zhBundle.T("cmd.graph.short"); got != "查看任务依赖 DAG（星图 Constellation）" {
		t.Fatalf("expected embedded zh-CN fallback, got %q", got)
	}

	jaBundle := i18n.Load("ja-JP", overrideDir)
	if got := jaBundle.T("cmd.root.short"); got != "NoaAtlas コマンドライン" {
		t.Fatalf("expected community ja.yaml string, got %q", got)
	}
	// 未翻译的词条自动回退到 en.yaml
	if got := jaBundle.T("cmd.graph.short"); got != "Inspect the task dependency DAG (StarMap constellation)" {
		t.Fatalf("expected en fallback for missing ja key, got %q", got)
	}
}
