package i18n

import (
	"embed"
	"fmt"
	"os"
	"path/filepath"
	"strings"

	"github.com/spf13/cobra"
	"github.com/spf13/pflag"
	"gopkg.in/yaml.v3"
)

//go:embed locales/*.yaml
var embeddedLocales embed.FS

// Bundle 保存当前语言与英文回退词条表。
type Bundle struct {
	lang     string
	primary  map[string]string
	fallback map[string]string
}

// NormalizeLang 将系统或用户输入的语言标签归一化为标准形式（如 zh_CN.UTF-8 -> zh-CN, en_US.UTF-8 -> en）。
func NormalizeLang(raw string) string {
	s := strings.TrimSpace(raw)
	if s == "" {
		return ""
	}
	// 去除编码后缀（.UTF-8）与变体修饰符（@euro）
	if idx := strings.IndexAny(s, ".@"); idx >= 0 {
		s = s[:idx]
	}
	s = strings.ReplaceAll(s, "_", "-")
	lower := strings.ToLower(s)
	if lower == "c" || lower == "posix" {
		return "en"
	}
	if lower == "zh" || strings.HasPrefix(lower, "zh-cn") || strings.HasPrefix(lower, "zh-sg") || strings.HasPrefix(lower, "zh-hans") {
		return "zh-CN"
	}
	if strings.HasPrefix(lower, "en") {
		return "en"
	}
	parts := strings.Split(s, "-")
	if len(parts) == 1 {
		return strings.ToLower(parts[0])
	}
	return strings.ToLower(parts[0]) + "-" + strings.ToUpper(parts[1])
}

// DetectSystemLang 从常见环境变量检测当前系统语言（LC_ALL > LC_MESSAGES > LANG）。
func DetectSystemLang() string {
	for _, envKey := range []string{"LC_ALL", "LC_MESSAGES", "LANG"} {
		if v := NormalizeLang(os.Getenv(envKey)); v != "" {
			return v
		}
	}
	return "en"
}

// ResolveLang 按优先级解析生效语言：--lang > ATLAS_LANG > config.yaml > 系统语言 > en。
func ResolveLang(flagLang, configLang string) string {
	for _, candidate := range []string{
		flagLang,
		os.Getenv("ATLAS_LANG"),
		configLang,
		DetectSystemLang(),
	} {
		if norm := NormalizeLang(candidate); norm != "" {
			return norm
		}
	}
	return "en"
}

// ExtractLangFlag 在 Cobra 解析前从参数列表中预提取 --lang 值，确保 --help 也能按目标语言渲染。
func ExtractLangFlag(args []string) string {
	for i := 0; i < len(args); i++ {
		arg := args[i]
		if arg == "--" {
			break
		}
		if arg == "--lang" && i+1 < len(args) {
			return strings.TrimSpace(args[i+1])
		}
		if strings.HasPrefix(arg, "--lang=") {
			return strings.TrimSpace(strings.TrimPrefix(arg, "--lang="))
		}
	}
	return ""
}

// DefaultOverrideDirs 返回运行时本地 YAML 覆盖目录列表（按加载顺序，后者覆盖前者）。
func DefaultOverrideDirs(configDir string) []string {
	var dirs []string
	if strings.TrimSpace(configDir) != "" {
		dirs = append(dirs, filepath.Join(configDir, "locales"))
	}
	if envDir := strings.TrimSpace(os.Getenv("ATLAS_LOCALE_DIR")); envDir != "" {
		dirs = append(dirs, envDir)
	}
	return dirs
}

func loadEmbeddedYAML(lang string) map[string]string {
	if lang == "" {
		return nil
	}
	data, err := embeddedLocales.ReadFile("locales/" + lang + ".yaml")
	if err != nil {
		return nil
	}
	out := make(map[string]string)
	if err := yaml.Unmarshal(data, &out); err != nil {
		return nil
	}
	return out
}

func overlayFileYAML(dst map[string]string, path string) {
	data, err := os.ReadFile(path)
	if err != nil {
		return
	}
	overlay := make(map[string]string)
	if err := yaml.Unmarshal(data, &overlay); err != nil {
		_, _ = fmt.Fprintf(os.Stderr, "warning: failed to parse locale override %s: %v\n", path, err)
		return
	}
	for k, v := range overlay {
		dst[k] = v
	}
}

// Load 加载指定语言的内置词条并叠加本地 YAML 覆盖目录。
func Load(lang string, overrideDirs ...string) *Bundle {
	norm := NormalizeLang(lang)
	if norm == "" {
		norm = "en"
	}

	fallback := loadEmbeddedYAML("en")
	if fallback == nil {
		fallback = make(map[string]string)
	}

	primary := make(map[string]string)
	if norm == "en" {
		for k, v := range fallback {
			primary[k] = v
		}
	} else {
		if emb := loadEmbeddedYAML(norm); emb != nil {
			for k, v := range emb {
				primary[k] = v
			}
		} else if idx := strings.IndexByte(norm, '-'); idx > 0 {
			if baseEmb := loadEmbeddedYAML(norm[:idx]); baseEmb != nil {
				for k, v := range baseEmb {
					primary[k] = v
				}
			}
		}
	}

	// 按顺序叠加本地覆盖文件（支持部分词条覆盖或投放社区语言包）
	for _, dir := range overrideDirs {
		if strings.TrimSpace(dir) == "" {
			continue
		}
		overlayFileYAML(fallback, filepath.Join(dir, "en.yaml"))
		if norm == "en" {
			overlayFileYAML(primary, filepath.Join(dir, "en.yaml"))
			continue
		}
		if idx := strings.IndexByte(norm, '-'); idx > 0 {
			overlayFileYAML(primary, filepath.Join(dir, norm[:idx]+".yaml"))
		}
		overlayFileYAML(primary, filepath.Join(dir, norm+".yaml"))
	}

	return &Bundle{
		lang:     norm,
		primary:  primary,
		fallback: fallback,
	}
}

// Lang 返回当前生效的规范化语言代码。
func (b *Bundle) Lang() string {
	if b == nil || b.lang == "" {
		return "en"
	}
	return b.lang
}

// AcceptLanguage 返回适合 HTTP Accept-Language 请求头的值。
func (b *Bundle) AcceptLanguage() string {
	lang := b.Lang()
	if lang == "en" {
		return "en"
	}
	return lang + ", en;q=0.5"
}

// Has 判断词条是否存在于当前语言或英文回退词典中。
func (b *Bundle) Has(key string) bool {
	if b == nil {
		return false
	}
	if _, ok := b.primary[key]; ok {
		return true
	}
	_, ok := b.fallback[key]
	return ok
}

// T 获取指定 key 的本地化文案；带参数时使用 fmt.Sprintf 格式化。
func (b *Bundle) T(key string, args ...any) string {
	msg := key
	if b != nil {
		if v, ok := b.primary[key]; ok && v != "" {
			msg = v
		} else if v, ok := b.fallback[key]; ok && v != "" {
			msg = v
		}
	}
	if len(args) > 0 {
		return fmt.Sprintf(msg, args...)
	}
	return msg
}

// LocalizeCommandTree 递归绑定 Cobra 命令树中的命令说明、Flag 说明与 Usage 模板。
func LocalizeCommandTree(root *cobra.Command, b *Bundle) {
	if root == nil || b == nil {
		return
	}
	root.InitDefaultHelpCmd()
	usageTpl := buildUsageTemplate(b)

	var walk func(cmd *cobra.Command, path []string)
	walk = func(cmd *cobra.Command, path []string) {
		var prefix string
		if len(path) == 0 {
			prefix = "cmd.root"
		} else {
			prefix = "cmd." + strings.Join(path, ".")
		}

		if b.Has(prefix + ".short") {
			cmd.Short = b.T(prefix + ".short")
		}
		if b.Has(prefix + ".long") {
			cmd.Long = b.T(prefix + ".long")
		}
		if b.Has(prefix + ".example") {
			cmd.Example = b.T(prefix + ".example")
		}

		localizeFlags := func(fs *pflag.FlagSet) {
			fs.VisitAll(func(f *pflag.Flag) {
				cmdSpecificKey := "flag." + strings.TrimPrefix(prefix, "cmd.") + "." + f.Name
				globalKey := "flag.global." + f.Name
				if b.Has(cmdSpecificKey) {
					f.Usage = b.T(cmdSpecificKey)
				} else if b.Has(globalKey) {
					f.Usage = b.T(globalKey)
				}
			})
		}
		localizeFlags(cmd.Flags())
		localizeFlags(cmd.PersistentFlags())

		cmd.SetUsageTemplate(usageTpl)

		for _, child := range cmd.Commands() {
			if child.Name() == "help" {
				if b.Has("cmd.help.short") {
					child.Short = b.T("cmd.help.short")
				}
				child.SetUsageTemplate(usageTpl)
				continue
			}
			childPath := append(append([]string{}, path...), child.Name())
			walk(child, childPath)
		}
	}

	walk(root, nil)
}

func buildUsageTemplate(b *Bundle) string {
	return fmt.Sprintf(`%s:{{if .Runnable}}
  {{.UseLine}}{{end}}{{if .HasAvailableSubCommands}}
  {{.CommandPath}} [command]{{end}}{{if gt (len .Aliases) 0}}

%s:
  {{.NameAndAliases}}{{end}}{{if .HasExample}}

%s:
{{.Example}}{{end}}{{if .HasAvailableSubCommands}}{{$cmds := .Commands}}{{if eq (len .Groups) 0}}

%s:{{range $cmds}}{{if (or .IsAvailableCommand (eq .Name "help"))}}
  {{rpad .Name .NamePadding }} {{.Short}}{{end}}{{end}}{{else}}{{range $group := .Groups}}

{{.Title}}{{range $cmds}}{{if (and (eq .GroupID $group.ID) (or .IsAvailableCommand (eq .Name "help")))}}
  {{rpad .Name .NamePadding }} {{.Short}}{{end}}{{end}}{{end}}{{if not .AllChildCommandsHaveGroup}}

%s:{{range $cmds}}{{if (and (eq .GroupID "") (or .IsAvailableCommand (eq .Name "help")))}}
  {{rpad .Name .NamePadding }} {{.Short}}{{end}}{{end}}{{end}}{{end}}{{end}}{{if .HasAvailableLocalFlags}}

%s:
{{.LocalFlags.FlagUsages | trimTrailingWhitespaces}}{{end}}{{if .HasAvailableInheritedFlags}}

%s:
{{.InheritedFlags.FlagUsages | trimTrailingWhitespaces}}{{end}}{{if .HasHelpSubCommands}}

%s:{{range .Commands}}{{if .IsAdditionalHelpTopicCommand}}
  {{rpad .CommandPath .CommandPathPadding}} {{.Short}}{{end}}{{end}}{{end}}{{if .HasAvailableSubCommands}}

%s
{{end}}`,
		b.T("usage.heading.usage"),
		b.T("usage.heading.aliases"),
		b.T("usage.heading.examples"),
		b.T("usage.heading.commands"),
		b.T("usage.heading.additional_commands"),
		b.T("usage.heading.flags"),
		b.T("usage.heading.global_flags"),
		b.T("usage.heading.help_topics"),
		b.T("usage.footer.more_info"),
	)
}
