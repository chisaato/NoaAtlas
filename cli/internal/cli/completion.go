package cli

import (
	"fmt"
	"os"
	"strings"
	"time"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/auth"
	"noa-atlas/cli/internal/cli/render"
	"noa-atlas/cli/internal/completion"
	"noa-atlas/cli/internal/config"
)

func newCompletionCmd(profileFlag *string) *cobra.Command {
	cmd := &cobra.Command{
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

	var clearAll bool
	clearCmd := &cobra.Command{
		Use:   "clear-cache",
		Short: "Clear local dynamic completion cache",
		Args:  cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			dir, err := completion.Dir()
			if err != nil {
				return err
			}
			cache := completion.NewCache(dir, completion.DefaultTTL)
			if clearAll {
				if err := cache.ClearAll(); err != nil {
					return err
				}
				_, err = fmt.Fprintln(cmd.OutOrStdout(), "Cleared all completion caches.")
				return err
			}
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			if err := cache.InvalidateProfile(eff.ProfileName); err != nil {
				return err
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Cleared completion cache for profile %q.\n", eff.ProfileName)
			return err
		},
	}
	clearCmd.Flags().BoolVar(&clearAll, "all", false, "Clear completion cache for all profiles")
	cmd.AddCommand(clearCmd)

	return cmd
}

func resolveCompletionCacheTTL() (time.Duration, bool) {
	raw := strings.TrimSpace(os.Getenv("ATLAS_COMPLETION_CACHE_TTL"))
	if raw == "" {
		return completion.DefaultTTL, true
	}
	d, err := time.ParseDuration(raw)
	if err != nil {
		return completion.DefaultTTL, true
	}
	if d <= 0 {
		return 0, false
	}
	return d, true
}

func defaultCompletionCache() *completion.Cache {
	ttl, enabled := resolveCompletionCacheTTL()
	if !enabled {
		return nil
	}
	dir, err := completion.Dir()
	if err != nil {
		return nil
	}
	return completion.NewCache(dir, ttl)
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

	completeTaskFields := func(_ *cobra.Command, _ []string, toComplete string) ([]string, cobra.ShellCompDirective) {
		prefix := ""
		current := toComplete
		used := make(map[string]struct{})
		if idx := strings.LastIndex(toComplete, ","); idx >= 0 {
			prefix = toComplete[:idx+1]
			current = toComplete[idx+1:]
			for _, part := range strings.Split(toComplete[:idx], ",") {
				if name := strings.ToLower(strings.TrimSpace(part)); name != "" {
					used[name] = struct{}{}
				}
			}
		}
		needle := strings.ToLower(strings.TrimSpace(current))
		candidates := make([]string, 0, len(render.TaskFieldSpecs))
		for _, spec := range render.TaskFieldSpecs {
			if _, ok := used[spec.Name]; ok {
				continue
			}
			if needle != "" && !strings.HasPrefix(spec.Name, needle) {
				continue
			}
			candidates = append(candidates, fmt.Sprintf("%s%s\t%s", prefix, spec.Name, spec.Description))
		}
		return candidates, cobra.ShellCompDirectiveNoFileComp | cobra.ShellCompDirectiveNoSpace
	}

	if c, _, err := rootCmd.Find([]string{"get", "tasks"}); err == nil && c != nil {
		c.ValidArgsFunction = completeTasks
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
		_ = c.RegisterFlagCompletionFunc("cycle", completeCycles)
		_ = c.RegisterFlagCompletionFunc("fields", completeTaskFields)
	}
	if c, _, err := rootCmd.Find([]string{"query"}); err == nil && c != nil {
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
		_ = c.RegisterFlagCompletionFunc("cycle", completeCycles)
		_ = c.RegisterFlagCompletionFunc("fields", completeTaskFields)
	}
	if c, _, err := rootCmd.Find([]string{"search"}); err == nil && c != nil {
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
		_ = c.RegisterFlagCompletionFunc("cycle", completeCycles)
		_ = c.RegisterFlagCompletionFunc("fields", completeTaskFields)
	}
	if c, _, err := rootCmd.Find([]string{"graph"}); err == nil && c != nil {
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
		_ = c.RegisterFlagCompletionFunc("cycle", completeCycles)
		_ = c.RegisterFlagCompletionFunc("root", completeTasks)
		_ = c.RegisterFlagCompletionFunc("why", completeTasks)
		_ = c.RegisterFlagCompletionFunc("blast", completeTasks)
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
	if c, _, err := rootCmd.Find([]string{"export"}); err == nil && c != nil {
		c.ValidArgsFunction = completeTasks
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
		_ = c.RegisterFlagCompletionFunc("view", completeViews)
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
	if c, _, err := rootCmd.Find([]string{"upload"}); err == nil && c != nil {
		_ = c.RegisterFlagCompletionFunc("task", completeTasks)
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
	}
	if c, _, err := rootCmd.Find([]string{"attachments", "ls"}); err == nil && c != nil {
		c.ValidArgsFunction = completeTasks
		_ = c.RegisterFlagCompletionFunc("task", completeTasks)
		_ = c.RegisterFlagCompletionFunc("project", completeProjects)
	}
}
