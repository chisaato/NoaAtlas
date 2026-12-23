package cli

import (
	"fmt"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/auth"
	"noa-atlas/cli/internal/completion"
	"noa-atlas/cli/internal/config"
)

func newCompletionCmd() *cobra.Command {
	return &cobra.Command{
		Use:       "completion <bash|zsh|fish|powershell>",
		Short:     "Generate shell completion script for bash, zsh, fish, or powershell",
		Args:      cobra.MatchAll(cobra.ExactArgs(1), cobra.OnlyValidArgs),
		ValidArgs: []string{"bash", "zsh", "fish", "powershell"},
		RunE: func(cmd *cobra.Command, args []string) error {
			out := cmd.OutOrStdout()
			root := cmd.Root()
			switch args[0] {
			case "bash":
				return root.GenBashCompletionV2(out, true)
			case "zsh":
				return root.GenZshCompletion(out)
			case "fish":
				return root.GenFishCompletion(out, true)
			case "powershell":
				return root.GenPowerShellCompletionWithDesc(out)
			default:
				return fmt.Errorf("不支持的 shell: %s（可选: bash, zsh, fish, powershell）", args[0])
			}
		},
	}
}

func defaultCompletionCache() *completion.Cache {
	dir, err := completion.Dir()
	if err != nil {
		return nil
	}
	return completion.NewCache(dir, completion.DefaultTTL)
}

func newCompletionService() *completion.Service {
	return &completion.Service{
		Cache:      defaultCompletionCache(),
		Timeout:    completion.DefaultTimeout,
		MaxResults: completion.DefaultMaxResults,
		ResolveClient: func(profileFlag string) (string, *api.AtlasClient, error) {
			eff, err := config.ResolveEffective(profileFlag)
			if err != nil {
				return "", nil, err
			}
			store := auth.NewDefaultStore(config.CredentialsPath(eff.ConfigDir))
			client, err := newClientFromEffective(eff, store)
			if err != nil {
				return eff.ProfileName, nil, err
			}
			return eff.ProfileName, client, nil
		},
	}
}

func registerCompletions(rootCmd *cobra.Command, profileFlag *string) {
	completeTasks := func(cmd *cobra.Command, args []string, toComplete string) ([]string, cobra.ShellCompDirective) {
		if len(args) > 0 {
			return nil, cobra.ShellCompDirectiveNoFileComp
		}
		entries := newCompletionService().CompleteTasks(cmd.Context(), *profileFlag, toComplete)
		return completion.FormatCandidates(entries), cobra.ShellCompDirectiveNoFileComp
	}

	completeProjects := func(cmd *cobra.Command, _ []string, toComplete string) ([]string, cobra.ShellCompDirective) {
		entries := newCompletionService().CompleteProjects(cmd.Context(), *profileFlag, toComplete)
		return completion.FormatCandidates(entries), cobra.ShellCompDirectiveNoFileComp
	}

	completeViews := func(cmd *cobra.Command, args []string, toComplete string) ([]string, cobra.ShellCompDirective) {
		if len(args) > 0 {
			return nil, cobra.ShellCompDirectiveNoFileComp
		}
		entries := newCompletionService().CompleteViews(cmd.Context(), *profileFlag, toComplete)
		return completion.FormatCandidates(entries), cobra.ShellCompDirectiveNoFileComp
	}

	completeCycles := func(cmd *cobra.Command, _ []string, toComplete string) ([]string, cobra.ShellCompDirective) {
		entries := newCompletionService().CompleteCycles(cmd.Context(), *profileFlag, toComplete)
		return completion.FormatCandidates(entries), cobra.ShellCompDirectiveNoFileComp
	}

	completeStates := func(cmd *cobra.Command, args []string, toComplete string) ([]string, cobra.ShellCompDirective) {
		taskKey := ""
		if len(args) > 0 {
			taskKey = args[0]
		}
		entries := newCompletionService().CompleteStates(cmd.Context(), *profileFlag, taskKey, toComplete)
		return completion.FormatCandidates(entries), cobra.ShellCompDirectiveNoFileComp
	}

	completeAssignees := func(cmd *cobra.Command, _ []string, toComplete string) ([]string, cobra.ShellCompDirective) {
		entries := newCompletionService().CompleteAssignees(cmd.Context(), *profileFlag, toComplete)
		return completion.FormatCandidates(entries), cobra.ShellCompDirectiveNoFileComp
	}

	if c, _, err := rootCmd.Find([]string{"get", "tasks"}); err == nil && c != nil {
		c.ValidArgsFunction = completeTasks
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
		_ = c.RegisterFlagCompletionFunc("cycle", completeCycles)
	}
	if c, _, err := rootCmd.Find([]string{"get", "views"}); err == nil && c != nil {
		c.ValidArgsFunction = completeViews
	}
	if c, _, err := rootCmd.Find([]string{"get", "cycles"}); err == nil && c != nil {
		c.ValidArgsFunction = func(cmd *cobra.Command, args []string, toComplete string) ([]string, cobra.ShellCompDirective) {
			if len(args) > 0 {
				return nil, cobra.ShellCompDirectiveNoFileComp
			}
			return completeCycles(cmd, args, toComplete)
		}
	}
	if c, _, err := rootCmd.Find([]string{"describe", "task"}); err == nil && c != nil {
		c.ValidArgsFunction = completeTasks
	}
	for _, name := range []string{"view", "edit", "comment", "patch"} {
		if c, _, err := rootCmd.Find([]string{name}); err == nil && c != nil {
			c.ValidArgsFunction = completeTasks
		}
	}
	if c, _, err := rootCmd.Find([]string{"mv"}); err == nil && c != nil {
		c.ValidArgsFunction = func(cmd *cobra.Command, args []string, toComplete string) ([]string, cobra.ShellCompDirective) {
			if len(args) == 0 {
				return completeTasks(cmd, args, toComplete)
			}
			if len(args) == 1 {
				return completeStates(cmd, args, toComplete)
			}
			return nil, cobra.ShellCompDirectiveNoFileComp
		}
	}
	if c, _, err := rootCmd.Find([]string{"assign"}); err == nil && c != nil {
		c.ValidArgsFunction = func(cmd *cobra.Command, args []string, toComplete string) ([]string, cobra.ShellCompDirective) {
			if len(args) == 0 {
				return completeTasks(cmd, args, toComplete)
			}
			if len(args) == 1 {
				return completeAssignees(cmd, args, toComplete)
			}
			return nil, cobra.ShellCompDirectiveNoFileComp
		}
	}
	if c, _, err := rootCmd.Find([]string{"create"}); err == nil && c != nil {
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
		_ = c.RegisterFlagCompletionFunc("cycle", completeCycles)
		_ = c.RegisterFlagCompletionFunc("state", completeStates)
		_ = c.RegisterFlagCompletionFunc("assignee", completeAssignees)
	}
}
