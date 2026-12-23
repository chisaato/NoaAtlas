package cli

import (
	"fmt"
	"sort"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/config"
)

func newProfileCmd(profileFlag *string) *cobra.Command {
	profileCmd := &cobra.Command{
		Use:   "profile",
		Short: "Manage CLI configuration profiles",
	}

	profileCmd.AddCommand(newProfileListCmd(profileFlag))
	profileCmd.AddCommand(newProfileUseCmd())
	profileCmd.AddCommand(newProfileCurrentCmd(profileFlag))
	return profileCmd
}

func newProfileListCmd(profileFlag *string) *cobra.Command {
	return &cobra.Command{
		Use:   "list",
		Short: "List configured CLI profiles",
		RunE: func(cmd *cobra.Command, _ []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			cfg, err := config.Load(eff.ConfigDir)
			if err != nil {
				return err
			}
			if len(cfg.Profiles) == 0 {
				_, err = fmt.Fprintln(cmd.OutOrStdout(), "暂无已配置的 profile，请运行 atlas auth login。")
				return err
			}

			names := make([]string, 0, len(cfg.Profiles))
			for name := range cfg.Profiles {
				names = append(names, name)
			}
			sort.Strings(names)

			for _, name := range names {
				p := cfg.Profiles[name]
				marker := " "
				if name == eff.ProfileName {
					marker = "*"
				}
				authType := p.AuthType
				if authType == "" {
					authType = "-"
				}
				_, _ = fmt.Fprintf(cmd.OutOrStdout(), "%s %-16s %-32s %s\n", marker, name, p.APIURL, authType)
			}
			return nil
		},
	}
}

func newProfileUseCmd() *cobra.Command {
	return &cobra.Command{
		Use:   "use <name>",
		Short: "Switch the active CLI profile",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			target := strings.TrimSpace(args[0])
			dir, err := config.Dir()
			if err != nil {
				return err
			}
			cfg, err := config.Load(dir)
			if err != nil {
				return err
			}
			if _, ok := cfg.Profiles[target]; !ok {
				return fmt.Errorf("未找到 profile %q", target)
			}
			cfg.CurrentProfile = target
			if err := config.Save(dir, cfg); err != nil {
				return err
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "已切换当前 profile 为 %q。\n", target)
			return err
		},
	}
}

func newProfileCurrentCmd(profileFlag *string) *cobra.Command {
	return &cobra.Command{
		Use:   "current",
		Short: "Print the active CLI profile name",
		RunE: func(cmd *cobra.Command, _ []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			_, err = fmt.Fprintln(cmd.OutOrStdout(), eff.ProfileName)
			return err
		},
	}
}
