package cli

import (
	"fmt"
	"io"
	"os"
	"regexp"
	"strings"
	"time"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/cli/render"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/output"
)

var jqlProjectFilterPattern = regexp.MustCompile(`(?i)\b(project|inSubtree)\b`)

// ContextReport 表示 atlas context 输出的结构化 Issue-Tracker 侧上下文视图。
type ContextReport struct {
	Bound                      bool                   `json:"bound" yaml:"bound"`
	MatchedPath                string                 `json:"matchedPath,omitempty" yaml:"matchedPath,omitempty"`
	RepoConfigPath             string                 `json:"repoConfigPath,omitempty" yaml:"repoConfigPath,omitempty"`
	ProjectSource              string                 `json:"projectSource,omitempty" yaml:"projectSource,omitempty"`
	Profile                    string                 `json:"profile" yaml:"profile"`
	Workspace                  string                 `json:"workspace,omitempty" yaml:"workspace,omitempty"`
	ProjectRef                 string                 `json:"projectRef,omitempty" yaml:"projectRef,omitempty"`
	Project                    *ContextProjectSummary `json:"project,omitempty" yaml:"project,omitempty"`
	RepoAlias                  string                 `json:"repoAlias,omitempty" yaml:"repoAlias,omitempty"`
	DefaultLabels              []string               `json:"defaultLabels,omitempty" yaml:"defaultLabels,omitempty"`
	ScratchPath                string                 `json:"scratchPath,omitempty" yaml:"scratchPath,omitempty"`
	EffectiveAgentInstructions string                 `json:"effectiveAgentInstructions,omitempty" yaml:"effectiveAgentInstructions,omitempty"`
	Note                       string                 `json:"note,omitempty" yaml:"note,omitempty"`
	LocalInstructions          string                 `json:"localInstructions,omitempty" yaml:"localInstructions,omitempty"`
	CacheHit                   bool                   `json:"cacheHit" yaml:"cacheHit"`
	CacheStale                 bool                   `json:"cacheStale,omitempty" yaml:"cacheStale,omitempty"`
}

// ContextProjectSummary 表示项目在 context 输出中的核心信息。
type ContextProjectSummary struct {
	ID              string `json:"id" yaml:"id"`
	Name            string `json:"name" yaml:"name"`
	KeyPrefix       string `json:"keyPrefix,omitempty" yaml:"keyPrefix,omitempty"`
	EffectivePrefix string `json:"effectivePrefix,omitempty" yaml:"effectivePrefix,omitempty"`
	Path            string `json:"path,omitempty" yaml:"path,omitempty"`
	ParentID        string `json:"parentId,omitempty" yaml:"parentId,omitempty"`
	ParentName      string `json:"parentName,omitempty" yaml:"parentName,omitempty"`
}

func newContextCmd(profileFlag *string) *cobra.Command {
	var (
		refresh      bool
		noCache      bool
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "context",
		Short: "Show effective issue-tracker binding, labels, scratch path, and agent instructions",
		Args:  cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			format := strings.ToLower(strings.TrimSpace(outputFormat))
			if format == "" {
				format = "table"
			}
			switch format {
			case "table", "text", "md", "json", "yaml":
			default:
				return fmt.Errorf("不支持的输出格式 %q，可选值: table|md|json|yaml", outputFormat)
			}

			eff, projCtx, err := resolveEffectiveAndProjectContext(cmd, *profileFlag, "")
			if err != nil {
				return err
			}

			localInst := readLocalInstructions(eff.ConfigDir)
			scratchPath := formatScratchPath(projCtx.ScratchPrefix)

			report := ContextReport{
				Bound:             projCtx.Bound,
				MatchedPath:       projCtx.MatchedPath,
				RepoConfigPath:    projCtx.RepoConfigPath,
				ProjectSource:     projCtx.ProjectSource,
				Profile:           eff.ProfileName,
				Workspace:         eff.Workspace,
				ProjectRef:        projCtx.Project,
				RepoAlias:         projCtx.RepoAlias,
				DefaultLabels:     projCtx.DefaultLabels,
				ScratchPath:       scratchPath,
				Note:              projCtx.Note,
				LocalInstructions: localInst,
			}

			// 未绑定且未解析出任何默认项目时，清晰输出 Bound: false（退出码 0，不阻塞）
			if !projCtx.Bound && projCtx.Project == "" {
				return renderContextReport(cmd.OutOrStdout(), format, report)
			}

			// 若已解析出项目，优先走本地 TTL 缓存，支持 --refresh/--no-cache 及离线降级
			if projCtx.Project != "" {
				cache := config.NewContextCache(eff.ConfigDir, config.DefaultContextCacheTTL)
				bypass := refresh || noCache
				entry, exists, fresh := cache.Get(eff.ProfileName, eff.Workspace)

				var projects []api.ProjectResponse
				if exists && fresh && !bypass {
					projects = entry.Projects
					report.CacheHit = true
				} else {
					fetched, fetchErr := fetchProjectsForContext(cmd, eff)
					if fetchErr == nil {
						projects = fetched
						if !noCache {
							_ = cache.Set(eff.ProfileName, eff.Workspace, fetched)
						}
					} else if exists {
						// 离线/服务端不可达时优雅降级输出旧缓存
						projects = entry.Projects
						report.CacheHit = true
						report.CacheStale = true
						_, _ = fmt.Fprintf(cmd.ErrOrStderr(), "Warning: server unreachable (%v); using stale local context cache (fetched %s).\n", fetchErr, entry.FetchedAt.Format(time.RFC3339))
					} else {
						return fetchErr
					}
				}

				if matched, matchErr := matchProjectInList(projects, projCtx.Project); matchErr == nil {
					summary := &ContextProjectSummary{
						ID:              matched.Id.String(),
						Name:            matched.Name,
						KeyPrefix:       render.DerefOr(matched.KeyPrefix, ""),
						EffectivePrefix: render.ProjectPrefix(*matched),
						Path:            matched.Path,
					}
					if matched.ParentId != nil {
						summary.ParentID = matched.ParentId.String()
						for _, p := range projects {
							if p.Id == *matched.ParentId {
								summary.ParentName = p.Name
								break
							}
						}
					}
					report.Project = summary
					if matched.EffectiveAgentInstructions != nil {
						report.EffectiveAgentInstructions = strings.TrimSpace(*matched.EffectiveAgentInstructions)
					}
				}
			}

			return renderContextReport(cmd.OutOrStdout(), format, report)
		},
	}

	cmd.Flags().BoolVar(&refresh, "refresh", false, "Force refresh local context cache from server")
	cmd.Flags().BoolVar(&noCache, "no-cache", false, "Bypass reading and writing local context cache")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|md|json|yaml")
	return cmd
}

func fetchProjectsForContext(cmd *cobra.Command, eff config.Effective) ([]api.ProjectResponse, error) {
	client, err := newClientFromEffectiveWithDefaultStore(eff)
	if err != nil {
		return nil, err
	}
	return client.ListProjects(cmd.Context())
}

func readLocalInstructions(configDir string) string {
	data, err := os.ReadFile(config.LocalInstructionsPath(configDir))
	if err != nil {
		return ""
	}
	return strings.TrimSpace(string(data))
}

func formatScratchPath(prefix string) string {
	trimmed := strings.TrimSpace(prefix)
	if trimmed == "" {
		return ".scratch/<slug>/"
	}
	if !strings.HasSuffix(trimmed, "/") {
		trimmed += "/"
	}
	return trimmed + ".scratch/<slug>/"
}

func renderContextReport(out io.Writer, format string, r ContextReport) error {
	switch format {
	case "json":
		return output.WriteJSON(out, r)
	case "yaml":
		return output.WriteYAML(out, r)
	case "md":
		var b strings.Builder
		b.WriteString("# NoaAtlas Issue-Tracker Context\n\n")
		fmt.Fprintf(&b, "- **Bound**: %t\n", r.Bound)
		fmt.Fprintf(&b, "- **Profile**: `%s`\n", r.Profile)
		if r.Workspace != "" {
			fmt.Fprintf(&b, "- **Workspace**: `%s`\n", r.Workspace)
		}
		if r.MatchedPath != "" {
			fmt.Fprintf(&b, "- **MatchedPath**: `%s`\n", r.MatchedPath)
		}
		if r.Project != nil {
			fmt.Fprintf(&b, "- **Project**: %s (`%s`, id: `%s`, path: `%s`)\n", r.Project.Name, r.Project.EffectivePrefix, r.Project.ID, r.Project.Path)
			if r.Project.ParentID != "" {
				fmt.Fprintf(&b, "- **Parent**: %s (`%s`)\n", orDash(r.Project.ParentName), r.Project.ParentID)
			}
		} else if r.ProjectRef != "" {
			fmt.Fprintf(&b, "- **Project**: `%s`\n", r.ProjectRef)
		}
		if r.RepoAlias != "" {
			fmt.Fprintf(&b, "- **RepoAlias**: `%s`\n", r.RepoAlias)
		}
		if len(r.DefaultLabels) > 0 {
			fmt.Fprintf(&b, "- **DefaultLabels**: %s\n", strings.Join(r.DefaultLabels, ", "))
		}
		if r.Bound || r.ProjectRef != "" {
			fmt.Fprintf(&b, "- **ScratchPath**: `%s`\n", r.ScratchPath)
		}
		if r.Note != "" {
			fmt.Fprintf(&b, "- **Note**: %s\n", r.Note)
		}
		if r.EffectiveAgentInstructions != "" {
			fmt.Fprintf(&b, "\n## Project Agent Instructions\n\n%s\n", r.EffectiveAgentInstructions)
		}
		if r.LocalInstructions != "" {
			fmt.Fprintf(&b, "\n## Local Instructions\n\n%s\n", r.LocalInstructions)
		}
		_, err := io.WriteString(out, b.String())
		return err
	default:
		var b strings.Builder
		fmt.Fprintf(&b, "Bound: %t\n", r.Bound)
		fmt.Fprintf(&b, "Profile: %s\n", r.Profile)
		if r.Workspace != "" {
			fmt.Fprintf(&b, "Workspace: %s\n", r.Workspace)
		}
		if r.MatchedPath != "" {
			fmt.Fprintf(&b, "MatchedPath: %s\n", r.MatchedPath)
		}
		if r.ProjectSource != "" {
			fmt.Fprintf(&b, "Source: %s\n", r.ProjectSource)
		}
		if r.Project != nil {
			prefixInfo := r.Project.EffectivePrefix
			if r.Project.KeyPrefix == "" && prefixInfo != "" {
				prefixInfo += " (inherited)"
			}
			fmt.Fprintf(&b, "Project: %s (prefix: %s, id: %s)\n", r.Project.Name, orDash(prefixInfo), r.Project.ID)
			if r.Project.Path != "" {
				fmt.Fprintf(&b, "ProjectPath: %s\n", r.Project.Path)
			}
			if r.Project.ParentID != "" {
				if r.Project.ParentName != "" {
					fmt.Fprintf(&b, "ParentProject: %s (%s)\n", r.Project.ParentName, r.Project.ParentID)
				} else {
					fmt.Fprintf(&b, "ParentProject: %s\n", r.Project.ParentID)
				}
			}
		} else if r.ProjectRef != "" {
			fmt.Fprintf(&b, "Project: %s\n", r.ProjectRef)
		}
		if r.Bound || r.ProjectRef != "" {
			if r.RepoAlias != "" {
				fmt.Fprintf(&b, "RepoAlias: %s\n", r.RepoAlias)
			}
			if len(r.DefaultLabels) > 0 {
				fmt.Fprintf(&b, "DefaultLabels: %s\n", strings.Join(r.DefaultLabels, ", "))
			}
			fmt.Fprintf(&b, "ScratchPath: %s\n", r.ScratchPath)
		}
		if r.Note != "" {
			fmt.Fprintf(&b, "Note: %s\n", r.Note)
		}
		if r.EffectiveAgentInstructions != "" {
			fmt.Fprintf(&b, "\n--- EffectiveAgentInstructions ---\n%s\n", r.EffectiveAgentInstructions)
		}
		if r.LocalInstructions != "" {
			fmt.Fprintf(&b, "\n--- LocalInstructions ---\n%s\n", r.LocalInstructions)
		}
		_, err := io.WriteString(out, b.String())
		return err
	}
}

// resolveEffectiveAndProjectContext 合并解析 Effective 与统一项目解析链（并让绑定中的 profile/workspace 在未显式覆盖时生效）。
func resolveEffectiveAndProjectContext(cmd *cobra.Command, profileFlag, cliProjectFlag string) (config.Effective, config.ResolvedProjectContext, error) {
	dir, err := config.Dir()
	if err != nil {
		return config.Effective{}, config.ResolvedProjectContext{}, err
	}
	cwd, err := os.Getwd()
	if err != nil {
		return config.Effective{}, config.ResolvedProjectContext{}, fmt.Errorf("获取当前工作目录失败: %w", err)
	}

	// 先读取绑定以便在未显式指定 --profile / --workspace 时注入目录绑定上下文
	preCtx, err := config.ResolveProjectContext(config.ProjectResolveOptions{
		ConfigDir:      dir,
		Cwd:            cwd,
		CLIFlagProject: cliProjectFlag,
	})
	if err != nil {
		return config.Effective{}, config.ResolvedProjectContext{}, err
	}

	effectiveProfileFlag := strings.TrimSpace(profileFlag)
	if effectiveProfileFlag == "" && strings.TrimSpace(os.Getenv("ATLAS_PROFILE")) == "" && preCtx.Profile != "" {
		effectiveProfileFlag = preCtx.Profile
	}
	effectiveWorkspaceFlag := strings.TrimSpace(workspaceFlagFromCmd(cmd))
	if effectiveWorkspaceFlag == "" && strings.TrimSpace(os.Getenv("ATLAS_WORKSPACE")) == "" && preCtx.Workspace != "" {
		effectiveWorkspaceFlag = preCtx.Workspace
	}

	overrideCoAuthor, disableCoAuthor := coAuthorFlagsFromCmd(cmd)
	eff, err := config.ResolveEffectiveWithOptions(config.ResolveOptions{
		Profile:       effectiveProfileFlag,
		Workspace:     effectiveWorkspaceFlag,
		CoAuthor:      overrideCoAuthor,
		DisableAuthor: disableCoAuthor,
	})
	if err != nil {
		return config.Effective{}, config.ResolvedProjectContext{}, err
	}

	// 若 1~4 级都未命中项目，则回退到第 5 级 profile.default_project
	if preCtx.Project == "" && strings.TrimSpace(eff.Profile.DefaultProject) != "" {
		preCtx.Project = strings.TrimSpace(eff.Profile.DefaultProject)
		preCtx.ProjectSource = "profile"
	}

	return eff, preCtx, nil
}

// jqlHasExplicitProjectFilter 检查 JQL 中是否已经包含显式的 project 或 inSubtree 过滤条件。
func jqlHasExplicitProjectFilter(jql string) bool {
	return jqlProjectFilterPattern.MatchString(jql)
}

// maybePrintContextHint 在 AI 协同环境下的非结构化输出命令中，零网络开销地检查本地缓存并输出 1 行 stderr 发现提示。
func maybePrintContextHint(cmd *cobra.Command, profileFlag string, format string, projectHint string) {
	switch strings.ToLower(strings.TrimSpace(format)) {
	case "json", "yaml", "dot":
		return
	}
	eff, projCtx, err := resolveEffectiveAndProjectContext(cmd, profileFlag, projectHint)
	if err != nil || strings.TrimSpace(eff.CoAuthor) == "" {
		return
	}
	targetProj := strings.TrimSpace(projCtx.Project)
	if targetProj == "" {
		return
	}

	cache := config.NewContextCache(eff.ConfigDir, config.DefaultContextCacheTTL)
	entry, exists, _ := cache.Get(eff.ProfileName, eff.Workspace)
	if !exists || len(entry.Projects) == 0 {
		return
	}
	matched, err := matchProjectInList(entry.Projects, targetProj)
	if err != nil || matched.EffectiveAgentInstructions == nil || strings.TrimSpace(*matched.EffectiveAgentInstructions) == "" {
		return
	}

	label := matched.Name
	if pfx := render.ProjectPrefix(*matched); pfx != "" && pfx != "-" {
		label = pfx
		if matched.KeyPrefix == nil || strings.TrimSpace(*matched.KeyPrefix) == "" {
			label = fmt.Sprintf("%s/%s", pfx, matched.Name)
		}
	}
	_, _ = fmt.Fprintf(cmd.ErrOrStderr(), "Hint: project %s defines issue-tracker instructions; run 'atlas context' to read.\n", label)
}

// mergeDefaultLabels 合并用户显式 --label 与绑定配置中的 default_labels（大小写不敏感去重，用户显式优先）。
func mergeDefaultLabels(explicit, defaults []string) []string {
	if len(explicit) == 0 && len(defaults) == 0 {
		return nil
	}
	out := make([]string, 0, len(explicit)+len(defaults))
	seen := make(map[string]struct{}, len(explicit)+len(defaults))
	add := func(items []string) {
		for _, raw := range items {
			trimmed := strings.TrimSpace(raw)
			if trimmed == "" {
				continue
			}
			key := strings.ToLower(trimmed)
			if _, ok := seen[key]; ok {
				continue
			}
			seen[key] = struct{}{}
			out = append(out, trimmed)
		}
	}
	add(explicit)
	add(defaults)
	return out
}

func parseUUIDString(raw string) (openapi_types.UUID, error) {
	parsed, err := uuid.Parse(strings.TrimSpace(raw))
	if err != nil {
		return openapi_types.UUID{}, err
	}
	return openapi_types.UUID(parsed), nil
}

// applyCreateProjectTarget 解析创建任务的目标项目：
// - UUID -> 直接填 ProjectID
// - 无独立前缀子项目（KeyPrefix 为空）-> 填 ProjectID
// - 有独立前缀项目 -> 按 KeyPrefix 填 ProjectKey（保持与历史契约完全一致）
func applyCreateProjectTarget(cmd *cobra.Command, client *api.AtlasClient, rawProject string, payload *api.CreateTaskPayload) (*api.ProjectResponse, error) {
	trimmed := strings.TrimSpace(rawProject)
	if trimmed == "" {
		return nil, nil
	}
	if parsed, err := parseUUIDString(trimmed); err == nil {
		payload.ProjectID = &parsed
		return nil, nil
	}
	if proj, err := resolveProjectByKeyOrID(cmd.Context(), client, trimmed); err == nil && proj != nil {
		if proj.KeyPrefix == nil || strings.TrimSpace(*proj.KeyPrefix) == "" {
			id := proj.Id
			payload.ProjectID = &id
			return proj, nil
		}
		pk := strings.ToUpper(strings.TrimSpace(*proj.KeyPrefix))
		payload.ProjectKey = &pk
		return proj, nil
	}
	pk := strings.ToUpper(trimmed)
	payload.ProjectKey = &pk
	return nil, nil
}

