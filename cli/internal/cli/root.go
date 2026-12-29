package cli

import (
	"fmt"
	"net/http"
	"os"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/auth"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/i18n"
)

// 构建时可通过 -ldflags 注入版本信息。
var (
	Version = "dev"
	Commit  = "unknown"
	Date    = "unknown"
)

// WriteHook 在任务写操作（create/edit/mv/assign/comment/patch）成功后调用，
// 预留给后续 Ticket 05 注册动态补全缓存失效回调。
type WriteHook func(profile string, resource string)

var writeHook WriteHook

// SetWriteHook 注册写操作成功后的回调钩子。
func SetWriteHook(h WriteHook) {
	writeHook = h
}

func notifyWrite(profile, resource string) {
	if cache := defaultCompletionCache(); cache != nil {
		_ = cache.InvalidateProfile(profile)
	}
	switch resource {
	case "projects", "workspace", "workflows", "labels":
		if dir, err := config.Dir(); err == nil && dir != "" {
			_ = config.NewContextCache(dir, 0).Invalidate(profile)
		}
	}
	if writeHook != nil {
		writeHook(profile, resource)
	}
}

// NewRootCmd 构造 atlas CLI 根命令树。
func NewRootCmd() *cobra.Command {
	return NewRootCmdWithArgs(os.Args[1:])
}

// NewRootCmdWithArgs 构造 atlas CLI 根命令树，并按参数/环境/配置预加载本地化文案。
func NewRootCmdWithArgs(rawArgs []string) *cobra.Command {
	var (
		profileFlag   string
		workspaceFlag string
		langFlag      string
		noImages      bool
	)

	cfgDir, _ := config.Dir()
	cfgLang := ""
	if cfgDir != "" {
		if cfg, err := config.Load(cfgDir); err == nil {
			cfgLang = cfg.Language
		}
	}
	initialLang := i18n.ResolveLang(i18n.ExtractLangFlag(rawArgs), cfgLang)
	bundle := i18n.Load(initialLang, i18n.DefaultOverrideDirs(cfgDir)...)

	rootCmd := &cobra.Command{
		Use:          "atlas",
		Short:        "NoaAtlas command-line interface",
		SilenceUsage: true,
		PersistentPreRun: func(cmd *cobra.Command, _ []string) {
			if langFlag != "" {
				resolved := i18n.ResolveLang(langFlag, cfgLang)
				if resolved != bundle.Lang() {
					bundle = i18n.Load(resolved, i18n.DefaultOverrideDirs(cfgDir)...)
					i18n.LocalizeCommandTree(cmd.Root(), bundle)
				}
			}
		},
		RunE: func(cmd *cobra.Command, _ []string) error {
			if isInteractiveTerminal(cmd.InOrStdin(), cmd.OutOrStdout()) {
				return runTUIProgram(cmd, profileFlag, noImages)
			}
			return cmd.Help()
		},
	}
	rootCmd.PersistentFlags().StringVar(&profileFlag, "profile", "", "CLI profile name (overrides ATLAS_PROFILE and current_profile)")
	rootCmd.PersistentFlags().StringVar(&workspaceFlag, "workspace", "", "Workspace UUID (overrides ATLAS_WORKSPACE and default_workspace)")
	rootCmd.PersistentFlags().StringVar(&langFlag, "lang", "", "CLI output language (e.g. en, zh-CN; overrides ATLAS_LANG and system locale)")
	rootCmd.PersistentFlags().String("co-author", "", "Attribute actions as co-authored by an AI agent (e.g. Antigravity; overrides ATLAS_CO_AUTHOR and profile default)")
	rootCmd.PersistentFlags().Bool("no-co-author", false, "Disable AI co-author attribution for this command")
	rootCmd.PersistentFlags().BoolVar(&noImages, "no-images", false, "Disable inline Kitty terminal image rendering")

	rootCmd.AddCommand(newVersionCmd(&profileFlag))
	rootCmd.AddCommand(newCompatCmd(&profileFlag))
	rootCmd.AddCommand(newTuiCmd(&profileFlag, &noImages))
	rootCmd.AddCommand(newAuthCmd(&profileFlag))
	rootCmd.AddCommand(newProfileCmd(&profileFlag))
	rootCmd.AddCommand(newWorkspaceCmd(&profileFlag))
	rootCmd.AddCommand(newProjectCmd(&profileFlag))
	rootCmd.AddCommand(newBindCmd())
	rootCmd.AddCommand(newContextCmd(&profileFlag))
	rootCmd.AddCommand(newGetCmd(&profileFlag))
	rootCmd.AddCommand(newDescribeCmd(&profileFlag))
	rootCmd.AddCommand(newViewCmd(&profileFlag))
	rootCmd.AddCommand(newExportCmd(&profileFlag))
	rootCmd.AddCommand(newEditCmd(&profileFlag))
	rootCmd.AddCommand(newCreateCmd(&profileFlag))
	rootCmd.AddCommand(newMvCmd(&profileFlag))
	rootCmd.AddCommand(newAssignCmd(&profileFlag))
	rootCmd.AddCommand(newCommentCmd(&profileFlag))
	rootCmd.AddCommand(newPatchCmd(&profileFlag))
	rootCmd.AddCommand(newLinkCmd(&profileFlag))
	rootCmd.AddCommand(newUnlinkCmd(&profileFlag))
	rootCmd.AddCommand(newUploadCmd(&profileFlag))
	rootCmd.AddCommand(newAttachmentsCmd(&profileFlag))
	rootCmd.AddCommand(newJqlCmd(&profileFlag))
	rootCmd.AddCommand(newQueryCmd(&profileFlag))
	rootCmd.AddCommand(newSearchCmd(&profileFlag))
	rootCmd.AddCommand(newGraphCmd(&profileFlag))
	rootCmd.AddCommand(newWorkflowCmd(&profileFlag))
	rootCmd.AddCommand(newLabelSetCmd(&profileFlag))
	rootCmd.AddCommand(newLabelCmd(&profileFlag))
	rootCmd.AddCommand(newCompletionCmd(&profileFlag))

	registerCompletions(rootCmd, &profileFlag)
	i18n.LocalizeCommandTree(rootCmd, bundle)

	return rootCmd
}

func newClientFromEffective(eff config.Effective, store auth.Store) (*api.AtlasClient, error) {
	if eff.APIURL == "" {
		return nil, fmt.Errorf("未指定 API 服务地址，请运行 atlas auth login 或设置 ATLAS_API_URL 环境变量")
	}

	httpClient := &http.Client{
		Transport: auth.NewSessionTransport(auth.SessionTransportOptions{
			BaseURL:  eff.APIURL,
			Profile:  eff.ProfileName,
			Store:    store,
			LockPath: config.LockFilePath(eff.ConfigDir, eff.ProfileName),
			EnvToken: eff.EnvToken,
		}),
	}
	client, err := api.NewAtlasClientWithWorkspace(eff.APIURL, "", eff.Workspace, httpClient)
	if err != nil {
		return nil, err
	}
	lang := i18n.ResolveLang("", eff.Language)
	client.SetAcceptLanguage(i18n.Load(lang).AcceptLanguage())
	if eff.CoAuthor != "" {
		client.SetCoAuthor(eff.CoAuthor)
	}
	return client, nil
}

func workspaceFlagFromCmd(cmd *cobra.Command) string {
	if cmd == nil {
		return ""
	}
	if v, err := cmd.Flags().GetString("workspace"); err == nil {
		return v
	}
	return ""
}

func coAuthorFlagsFromCmd(cmd *cobra.Command) (string, bool) {
	if cmd == nil {
		return "", false
	}
	name, _ := cmd.Flags().GetString("co-author")
	disabled, _ := cmd.Flags().GetBool("no-co-author")
	return name, disabled
}

func resolveEffectiveForCmd(cmd *cobra.Command, profileFlag string) (config.Effective, error) {
	eff, _, err := resolveEffectiveAndProjectContext(cmd, profileFlag, "")
	return eff, err
}

func newClientFromEffectiveWithDefaultStore(eff config.Effective) (*api.AtlasClient, error) {
	store := auth.NewDefaultStore(config.CredentialsPath(eff.ConfigDir))
	return newClientFromEffective(eff, store)
}

func resolveClient(cmd *cobra.Command, profileFlag string) (*api.AtlasClient, error) {
	eff, err := resolveEffectiveForCmd(cmd, profileFlag)
	if err != nil {
		return nil, err
	}
	return newClientFromEffectiveWithDefaultStore(eff)
}
