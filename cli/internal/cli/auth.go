package cli

import (
	"fmt"
	"os"
	"runtime"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/auth"
	"noa-atlas/cli/internal/config"
)

func newAuthCmd(profileFlag *string) *cobra.Command {
	authCmd := &cobra.Command{
		Use:   "auth",
		Short: "Manage authentication credentials",
	}

	authCmd.AddCommand(newAuthLoginCmd(profileFlag))
	authCmd.AddCommand(newAuthLogoutCmd(profileFlag))
	authCmd.AddCommand(newAuthStatusCmd(profileFlag))
	return authCmd
}

func newAuthLoginCmd(profileFlag *string) *cobra.Command {
	var (
		apiURL         string
		frontendURL    string
		token          string
		noBrowser      bool
		headless       bool
		defaultProject string
	)

	cmd := &cobra.Command{
		Use:   "login",
		Short: "Authenticate with a NoaAtlas instance",
		RunE: func(cmd *cobra.Command, _ []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			cfg, err := config.Load(eff.ConfigDir)
			if err != nil {
				return err
			}

			targetProfile := eff.ProfileName
			existing := cfg.Profiles[targetProfile]

			resolvedAPI := strings.TrimRight(strings.TrimSpace(apiURL), "/")
			if resolvedAPI == "" {
				resolvedAPI = eff.APIURL
			}
			if resolvedAPI == "" {
				return fmt.Errorf("未指定 API 服务地址，请使用 --api-url 或设置 ATLAS_API_URL")
			}

			store := auth.NewDefaultStore(config.CredentialsPath(eff.ConfigDir))
			var creds *auth.Credentials

			if trimmedPAT := strings.TrimSpace(token); trimmedPAT != "" {
				client, err := api.NewAtlasClient(resolvedAPI, trimmedPAT, nil)
				if err != nil {
					return err
				}
				me, err := client.GetMe(cmd.Context())
				if err != nil {
					return fmt.Errorf("PAT 校验失败: %w", err)
				}
				creds = &auth.Credentials{
					AuthType:    "pat",
					PAT:         trimmedPAT,
					DisplayName: me.DisplayName,
				}
			} else {
				resolvedFrontend := strings.TrimRight(strings.TrimSpace(frontendURL), "/")
				if resolvedFrontend == "" {
					resolvedFrontend = eff.FrontendURL
				}
				if resolvedFrontend == "" {
					return fmt.Errorf("未指定前端地址，请使用 --frontend-url 指定 Web 前端地址")
				}

				useNoBrowser := noBrowser
				useHeadless := headless
				if !useNoBrowser && !useHeadless {
					switch auth.DetectLoginEnvMode(cmd.InOrStdin(), cmd.OutOrStdout(), runtime.GOOS, os.Getenv) {
					case auth.LoginEnvHeadless:
						useHeadless = true
					case auth.LoginEnvRemoteManual:
						useNoBrowser = true
					}
				}

				creds, err = auth.LoginPKCE(cmd.Context(), auth.PKCELoginOptions{
					APIURL:      resolvedAPI,
					FrontendURL: resolvedFrontend,
					ClientName:  "atlas CLI",
					NoBrowser:   useNoBrowser,
					Headless:    useHeadless,
					In:          cmd.InOrStdin(),
					Out:         cmd.OutOrStdout(),
				})
				if err != nil {
					return err
				}
			}

			if err := store.Set(targetProfile, creds); err != nil {
				return fmt.Errorf("保存凭据失败: %w", err)
			}

			resolvedFrontend := strings.TrimRight(strings.TrimSpace(frontendURL), "/")
			if resolvedFrontend == "" {
				resolvedFrontend = eff.FrontendURL
			}
			if resolvedFrontend == "" {
				resolvedFrontend = existing.FrontendURL
			}
			resolvedProject := strings.TrimSpace(defaultProject)
			if resolvedProject == "" {
				resolvedProject = existing.DefaultProject
			}

			cfg.Profiles[targetProfile] = config.Profile{
				APIURL:         resolvedAPI,
				FrontendURL:    resolvedFrontend,
				AuthType:       creds.AuthType,
				DefaultProject: resolvedProject,
			}
			cfg.CurrentProfile = targetProfile
			if err := config.Save(eff.ConfigDir, cfg); err != nil {
				return err
			}

			label := creds.DisplayName
			if label == "" {
				label = creds.Username
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "已登录 profile %q（%s，凭据后端: %s）\n", targetProfile, label, store.Backend())
			return err
		},
	}

	cmd.Flags().StringVar(&apiURL, "api-url", "", "NoaAtlas API base URL")
	cmd.Flags().StringVar(&frontendURL, "frontend-url", "", "NoaAtlas Web frontend base URL for browser PKCE login")
	cmd.Flags().StringVar(&token, "token", "", "Authenticate using a Personal Access Token (PAT)")
	cmd.Flags().BoolVar(&noBrowser, "no-browser", false, "Print authorization URL and paste the one-time code manually")
	cmd.Flags().BoolVar(&headless, "headless", false, "Print authorization URL without launching a browser and wait for local callback (or set ATLAS_HEADLESS=1)")
	cmd.Flags().StringVar(&defaultProject, "default-project", "", "Default project key for this profile")
	return cmd
}

func newAuthLogoutCmd(profileFlag *string) *cobra.Command {
	return &cobra.Command{
		Use:   "logout",
		Short: "Revoke the active CLI session and remove stored credentials",
		RunE: func(cmd *cobra.Command, _ []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			store := auth.NewDefaultStore(config.CredentialsPath(eff.ConfigDir))
			creds, _ := store.Get(eff.ProfileName)

			if creds != nil && creds.AuthType == "pkce" && creds.RefreshToken != "" && eff.APIURL != "" {
				if client, cErr := api.NewAtlasClient(eff.APIURL, "", nil); cErr == nil {
					if lErr := client.LogoutSession(cmd.Context(), creds.RefreshToken); lErr != nil {
						_, _ = fmt.Fprintf(cmd.ErrOrStderr(), "警告: 吊销服务端会话失败（仍将清除本地凭据）: %v\n", lErr)
					}
				}
			}

			if err := store.Delete(eff.ProfileName); err != nil {
				return err
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "已登出 profile %q 并清除本地凭据。\n", eff.ProfileName)
			return err
		},
	}
}

func newAuthStatusCmd(profileFlag *string) *cobra.Command {
	return &cobra.Command{
		Use:   "status",
		Short: "Display authentication status for the active profile",
		RunE: func(cmd *cobra.Command, _ []string) error {
			eff, err := config.ResolveEffectiveWithWorkspace(*profileFlag, workspaceFlagFromCmd(cmd))
			if err != nil {
				return err
			}
			store := auth.NewDefaultStore(config.CredentialsPath(eff.ConfigDir))
			creds, _ := store.Get(eff.ProfileName)

			out := cmd.OutOrStdout()
			_, _ = fmt.Fprintf(out, "Profile: %s\n", eff.ProfileName)
			if eff.APIURL != "" {
				_, _ = fmt.Fprintf(out, "API URL: %s\n", eff.APIURL)
			}

			source := "none"
			switch {
			case eff.EnvToken != "":
				source = "env (ATLAS_TOKEN)"
			case creds != nil:
				source = fmt.Sprintf("%s (%s)", creds.AuthType, store.Backend())
			}
			_, _ = fmt.Fprintf(out, "Auth:    %s\n", source)

			if eff.APIURL == "" || source == "none" {
				return fmt.Errorf("未登录或未配置 API 地址，请运行 atlas auth login")
			}

			client, err := newClientFromEffective(eff, store)
			if err != nil {
				return err
			}
			me, err := client.GetMe(cmd.Context())
			if err != nil {
				return err
			}
			_, err = fmt.Fprintf(out, "User:    %s (%s)\n", me.DisplayName, me.PrincipalId.String())
			return err
		},
	}
}
