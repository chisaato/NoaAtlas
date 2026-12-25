package cli

import (
	"errors"
	"fmt"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/compat"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/output"
)

func requireCapability(cmd *cobra.Command, profileFlag string, client *api.AtlasClient, req compat.Requirement) error {
	eff, err := config.ResolveEffective(profileFlag)
	if err != nil {
		return nil
	}
	profile, err := compat.Probe(cmd.Context(), client, eff.ConfigDir, eff.ProfileName, false)
	if err != nil {
		// 探测本身发生网络故障时交由后续业务请求报错，避免掩盖真实网络异常。
		return nil
	}
	degraded, warn, checkErr := compat.Check(profile, req)
	if degraded && warn != "" {
		_, _ = fmt.Fprintln(cmd.ErrOrStderr(), warn)
	}
	if checkErr != nil {
		var unsup *compat.UnsupportedError
		if errors.As(checkErr, &unsup) && isJSONOutput(cmd) {
			_ = output.WriteJSON(cmd.ErrOrStderr(), map[string]any{
				"code":  "unsupported_server_capability",
				"error": unsup.Error(),
				"meta":  unsup,
			})
		}
		return checkErr
	}
	return nil
}

func isJSONOutput(cmd *cobra.Command) bool {
	if cmd == nil {
		return false
	}
	v, err := cmd.Flags().GetString("output")
	if err != nil {
		return false
	}
	return strings.EqualFold(strings.TrimSpace(v), "json")
}

func newVersionCmd(profileFlag *string) *cobra.Command {
	var (
		includeServer bool
		outputFormat  string
	)
	cmd := &cobra.Command{
		Use:   "version",
		Short: "Print atlas CLI and optional server version information",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format := strings.ToLower(strings.TrimSpace(outputFormat))
			if format == "" {
				format = "text"
			}
			var serverProfile *compat.ServerProfile
			var serverErr string
			if includeServer {
				eff, err := config.ResolveEffective(*profileFlag)
				if err != nil {
					serverErr = err.Error()
				} else if eff.APIURL != "" {
					if client, err := resolveClient(cmd, *profileFlag); err == nil {
						if p, perr := compat.Probe(cmd.Context(), client, eff.ConfigDir, eff.ProfileName, true); perr == nil {
							serverProfile = p
						} else {
							serverErr = perr.Error()
						}
					} else {
						serverErr = err.Error()
					}
				} else {
					serverErr = "未配置 API 服务地址"
				}
			}

			switch format {
			case "json":
				return output.WriteJSON(cmd.OutOrStdout(), map[string]any{
					"cli": map[string]any{
						"version":             Version,
						"commit":              Commit,
						"date":                Date,
						"supportedApiVersion": compat.CurrentCLISupportedAPIVersion,
					},
					"server":      serverProfile,
					"serverError": serverErr,
				})
			case "yaml":
				return output.WriteYAML(cmd.OutOrStdout(), map[string]any{
					"cli": map[string]any{
						"version":             Version,
						"commit":              Commit,
						"date":                Date,
						"supportedApiVersion": compat.CurrentCLISupportedAPIVersion,
					},
					"server":      serverProfile,
					"serverError": serverErr,
				})
			default:
				if _, err := fmt.Fprintf(cmd.OutOrStdout(), "atlas %s (%s, %s)\n", Version, Commit, Date); err != nil {
					return err
				}
				if includeServer {
					if serverProfile != nil {
						if _, err := fmt.Fprintf(
							cmd.OutOrStdout(),
							"server %s (%s, apiVersion=%d, minCli=%s, legacy=%t)\n",
							serverProfile.Version,
							serverProfile.Commit,
							serverProfile.APIVersion,
							serverProfile.MinCLIVersion,
							serverProfile.Legacy,
						); err != nil {
							return err
						}
					} else if serverErr != "" {
						if _, err := fmt.Fprintf(cmd.OutOrStdout(), "server: unavailable (%s)\n", serverErr); err != nil {
							return err
						}
					}
				}
				return nil
			}
		},
	}
	cmd.Flags().BoolVarP(&includeServer, "server", "s", false, "Also probe the configured server via /api/meta")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "text", "Output format: text|json|yaml")
	return cmd
}

func newCompatCmd(profileFlag *string) *cobra.Command {
	var outputFormat string
	cmd := &cobra.Command{
		Use:   "compat",
		Short: "Check CLI and server version/capability compatibility matrix",
		RunE: func(cmd *cobra.Command, _ []string) error {
			format := strings.ToLower(strings.TrimSpace(outputFormat))
			if format == "" {
				format = "table"
			}
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			profile, err := compat.Probe(cmd.Context(), client, eff.ConfigDir, eff.ProfileName, true)
			if err != nil {
				return err
			}
			matrix := compat.KnownCapabilities(profile)

			switch format {
			case "json":
				return output.WriteJSON(cmd.OutOrStdout(), map[string]any{
					"cliVersion":          Version,
					"supportedApiVersion": compat.CurrentCLISupportedAPIVersion,
					"server":              profile,
					"matrix":              matrix,
				})
			case "yaml":
				return output.WriteYAML(cmd.OutOrStdout(), map[string]any{
					"cliVersion":          Version,
					"supportedApiVersion": compat.CurrentCLISupportedAPIVersion,
					"server":              profile,
					"matrix":              matrix,
				})
			default:
				if _, err := fmt.Fprintf(
					cmd.OutOrStdout(),
					"CLI: %s (apiVersion<=%d) | Server: %s (apiVersion=%d, minCli=%s, legacy=%t) | URL: %s\n",
					Version,
					compat.CurrentCLISupportedAPIVersion,
					profile.Version,
					profile.APIVersion,
					profile.MinCLIVersion,
					profile.Legacy,
					profile.APIURL,
				); err != nil {
					return err
				}
				headers := []string{"CAPABILITY", "MIN_API", "STATUS", "COMMANDS"}
				rows := make([][]string, 0, len(matrix))
				for _, entry := range matrix {
					status := "unsupported"
					if entry.Supported {
						status = "supported"
					}
					rows = append(rows, []string{
						entry.Capability,
						fmt.Sprintf("%d", entry.MinAPIVersion),
						status,
						strings.Join(entry.Commands, ", "),
					})
				}
				return output.WriteTable(cmd.OutOrStdout(), headers, rows)
			}
		},
	}
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|json|yaml")
	return cmd
}
