package cli

import (
	"fmt"
	"net/http"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/auth"
	"noa-atlas/cli/internal/config"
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
	if writeHook != nil {
		writeHook(profile, resource)
	}
}

// NewRootCmd 构造 atlas CLI 根命令树。
func NewRootCmd() *cobra.Command {
	var (
		profileFlag   string
		workspaceFlag string
		noImages      bool
	)

	rootCmd := &cobra.Command{
		Use:   "atlas",
		Short: "NoaAtlas command-line interface",
		RunE: func(cmd *cobra.Command, _ []string) error {
			if isInteractiveTerminal(cmd.InOrStdin(), cmd.OutOrStdout()) {
				return runTUIProgram(profileFlag, noImages)
			}
			return cmd.Help()
		},
	}
	rootCmd.PersistentFlags().StringVar(&profileFlag, "profile", "", "CLI profile name (overrides ATLAS_PROFILE and current_profile)")
	rootCmd.PersistentFlags().StringVar(&workspaceFlag, "workspace", "", "Workspace ID or slug (overrides ATLAS_WORKSPACE and default_workspace)")
	rootCmd.PersistentFlags().BoolVar(&noImages, "no-images", false, "Disable inline Kitty terminal image rendering")

	rootCmd.AddCommand(newVersionCmd())
	rootCmd.AddCommand(newTuiCmd(&profileFlag, &noImages))
	rootCmd.AddCommand(newAuthCmd(&profileFlag))
	rootCmd.AddCommand(newProfileCmd(&profileFlag))
	rootCmd.AddCommand(newWorkspaceCmd(&profileFlag))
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
	rootCmd.AddCommand(newJqlCmd(&profileFlag))
	rootCmd.AddCommand(newQueryCmd(&profileFlag))
	rootCmd.AddCommand(newCompletionCmd(&profileFlag))

	registerCompletions(rootCmd, &profileFlag)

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
	return api.NewAtlasClientWithWorkspace(eff.APIURL, "", eff.Workspace, httpClient)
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

func resolveClient(cmd *cobra.Command, profileFlag string) (*api.AtlasClient, error) {
	eff, err := config.ResolveEffectiveWithWorkspace(profileFlag, workspaceFlagFromCmd(cmd))
	if err != nil {
		return nil, err
	}
	store := auth.NewDefaultStore(config.CredentialsPath(eff.ConfigDir))
	return newClientFromEffective(eff, store)
}

func newVersionCmd() *cobra.Command {
	return &cobra.Command{
		Use:   "version",
		Short: "Print atlas CLI version information",
		RunE: func(cmd *cobra.Command, _ []string) error {
			_, err := fmt.Fprintf(cmd.OutOrStdout(), "atlas %s (%s, %s)\n", Version, Commit, Date)
			return err
		},
	}
}
