package completion

import (
	"context"
	"strings"
	"time"

	"noa-atlas/cli/internal/api"
)

// ClientResolver 解析指定 profile 名称对应的规范化 profile 名与 API 客户端。
type ClientResolver func(profileFlag string) (profileName string, client *api.AtlasClient, err error)

// Service 提供带本地缓存、前缀过滤、硬超时与静默降级的远端动态补全服务。
type Service struct {
	Cache         *Cache
	Timeout       time.Duration
	MaxResults    int
	ResolveClient ClientResolver
}

func (s *Service) timeout() time.Duration {
	if s == nil || s.Timeout <= 0 {
		return DefaultTimeout
	}
	return s.Timeout
}

func (s *Service) maxResults() int {
	if s == nil || s.MaxResults <= 0 {
		return DefaultMaxResults
	}
	return s.MaxResults
}

func (s *Service) fetchWithCache(
	ctx context.Context,
	profileFlag string,
	cacheKey string,
	toComplete string,
	fetch func(ctx context.Context, client *api.AtlasClient) ([]Entry, error),
) []Entry {
	if s == nil || s.ResolveClient == nil {
		return nil
	}
	profileName, client, err := s.ResolveClient(profileFlag)
	if err != nil || client == nil {
		return nil
	}

	if s.Cache != nil {
		if cached, ok := s.Cache.Get(profileName, cacheKey); ok {
			return FilterPrefix(cached, toComplete, s.maxResults())
		}
	}

	tctx, cancel := context.WithTimeout(ctx, s.timeout())
	defer cancel()

	entries, err := fetch(tctx, client)
	if err != nil || len(entries) == 0 {
		return nil
	}
	if s.Cache != nil {
		_ = s.Cache.Set(profileName, cacheKey, entries)
	}
	return FilterPrefix(entries, toComplete, s.maxResults())
}

// CompleteTasks 按前缀增量查询任务并附带简短标题摘要。
func (s *Service) CompleteTasks(ctx context.Context, profileFlag, toComplete string) []Entry {
	trimmed := strings.TrimSpace(toComplete)
	cacheKey := "tasks:" + strings.ToLower(trimmed)
	return s.fetchWithCache(ctx, profileFlag, cacheKey, trimmed, func(tctx context.Context, client *api.AtlasClient) ([]Entry, error) {
		params := &api.ListTasksParams{}
		if trimmed != "" {
			q := trimmed
			params.Q = &q
		}
		tasks, err := client.ListTasks(tctx, params)
		if err != nil {
			return nil, err
		}
		entries := make([]Entry, 0, len(tasks))
		for _, t := range tasks {
			entries = append(entries, Entry{
				Value:       t.DisplayKey,
				Description: t.Title,
			})
		}
		return entries, nil
	})
}

// CompleteProjects 补全项目 Key 前缀及项目名称。
func (s *Service) CompleteProjects(ctx context.Context, profileFlag, toComplete string) []Entry {
	return s.fetchWithCache(ctx, profileFlag, "projects", toComplete, func(tctx context.Context, client *api.AtlasClient) ([]Entry, error) {
		projects, err := client.ListProjects(tctx)
		if err != nil {
			return nil, err
		}
		entries := make([]Entry, 0, len(projects))
		for _, p := range projects {
			prefix := ""
			if p.EffectivePrefix != nil && *p.EffectivePrefix != "" {
				prefix = *p.EffectivePrefix
			} else if p.KeyPrefix != nil && *p.KeyPrefix != "" {
				prefix = *p.KeyPrefix
			}
			if prefix == "" {
				continue
			}
			entries = append(entries, Entry{
				Value:       prefix,
				Description: p.Name,
			})
		}
		return entries, nil
	})
}

// CompleteViews 补全 Saved View 名称及展示类型/JQL 摘要。
func (s *Service) CompleteViews(ctx context.Context, profileFlag, toComplete string) []Entry {
	return s.fetchWithCache(ctx, profileFlag, "views", toComplete, func(tctx context.Context, client *api.AtlasClient) ([]Entry, error) {
		views, err := client.ListViews(tctx)
		if err != nil {
			return nil, err
		}
		entries := make([]Entry, 0, len(views))
		for _, v := range views {
			desc := string(v.DisplayType)
			if strings.TrimSpace(v.Jql) != "" {
				desc = v.Jql
			}
			entries = append(entries, Entry{
				Value:       v.Name,
				Description: desc,
			})
		}
		return entries, nil
	})
}

// CompleteCycles 补全 Cycle 名称及活跃状态摘要。
func (s *Service) CompleteCycles(ctx context.Context, profileFlag, toComplete string) []Entry {
	return s.fetchWithCache(ctx, profileFlag, "cycles", toComplete, func(tctx context.Context, client *api.AtlasClient) ([]Entry, error) {
		cycles, err := client.ListCycles(tctx)
		if err != nil {
			return nil, err
		}
		entries := make([]Entry, 0, len(cycles))
		for _, c := range cycles {
			desc := "inactive"
			if c.IsActive {
				desc = "active"
			}
			if c.Goal != nil && strings.TrimSpace(*c.Goal) != "" {
				desc = desc + " - " + strings.TrimSpace(*c.Goal)
			}
			entries = append(entries, Entry{
				Value:       c.Name,
				Description: desc,
			})
		}
		return entries, nil
	})
}

// CompleteStates 补全工作流状态名称（优先使用指定任务所在项目的工作流状态）。
func (s *Service) CompleteStates(ctx context.Context, profileFlag, taskKey, toComplete string) []Entry {
	trimmedTask := strings.TrimSpace(taskKey)
	cacheKey := "states:all"
	if trimmedTask != "" {
		cacheKey = "states:" + strings.ToLower(trimmedTask)
	}
	return s.fetchWithCache(ctx, profileFlag, cacheKey, toComplete, func(tctx context.Context, client *api.AtlasClient) ([]Entry, error) {
		var entries []Entry
		seen := make(map[string]struct{})
		addState := func(name, category string) {
			n := strings.TrimSpace(name)
			if n == "" {
				return
			}
			k := strings.ToLower(n)
			if _, exists := seen[k]; exists {
				return
			}
			seen[k] = struct{}{}
			entries = append(entries, Entry{Value: n, Description: category})
		}

		if trimmedTask != "" {
			if task, err := client.GetTask(tctx, trimmedTask); err == nil && task != nil {
				if projects, err := client.ListProjects(tctx); err == nil {
					for _, p := range projects {
						if p.Id == task.ProjectId {
							for _, st := range p.EffectiveWorkflow.States {
								addState(st.Name, string(st.Category))
							}
							break
						}
					}
				}
			}
			if len(entries) > 0 {
				return entries, nil
			}
		}

		workflows, err := client.ListWorkflows(tctx)
		if err != nil {
			return nil, err
		}
		for _, wf := range workflows {
			for _, st := range wf.States {
				addState(st.Name, string(st.Category))
			}
		}
		return entries, nil
	})
}

// CompleteAssignees 补全 Assignee 用户名及显示名称。
func (s *Service) CompleteAssignees(ctx context.Context, profileFlag, toComplete string) []Entry {
	return s.fetchWithCache(ctx, profileFlag, "assignees", toComplete, func(tctx context.Context, client *api.AtlasClient) ([]Entry, error) {
		principals, err := client.ListPrincipals(tctx)
		if err != nil {
			return nil, err
		}
		entries := make([]Entry, 0, len(principals))
		for _, p := range principals {
			val := p.DisplayName
			if p.Username != nil && strings.TrimSpace(*p.Username) != "" {
				val = strings.TrimSpace(*p.Username)
			}
			entries = append(entries, Entry{
				Value:       val,
				Description: p.DisplayName,
			})
		}
		return entries, nil
	})
}
