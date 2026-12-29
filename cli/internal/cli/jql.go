package cli

import (
	"fmt"
	"strconv"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/output"
)

type jqlSchemaDocument struct {
	Fields    []jqlSchemaField         `json:"fields"`
	Operators []jqlSchemaOperatorGroup `json:"operators"`
	Functions []jqlSchemaFunction      `json:"functions"`
	Examples  []jqlSchemaExample       `json:"examples"`
}

type jqlSchemaField struct {
	Name        string   `json:"name"`
	Type        string   `json:"type"`
	Operators   []string `json:"operators"`
	Values      []string `json:"values,omitempty"`
	Description string   `json:"description"`
}

type jqlSchemaOperatorGroup struct {
	Category  string              `json:"category"`
	Operators []jqlSchemaOperator `json:"operators"`
}

type jqlSchemaOperator struct {
	Symbol      string `json:"symbol"`
	Description string `json:"description"`
}

type jqlSchemaFunction struct {
	Name        string `json:"name"`
	Signature   string `json:"signature"`
	Category    string `json:"category"`
	Description string `json:"description"`
	Example     string `json:"example"`
}

type jqlSchemaExample struct {
	Title       string `json:"title"`
	Jql         string `json:"jql"`
	Description string `json:"description"`
}

// buildJqlSchema 返回与后端 JqlCompiler.cs / JqlParser.cs 100% 对齐的离线 JQL 能力清单。
func buildJqlSchema() jqlSchemaDocument {
	return jqlSchemaDocument{
		Fields: []jqlSchemaField{
			{
				Name:        "project",
				Type:        "string|uuid",
				Operators:   []string{"=", "!=", "IN", "NOT IN"},
				Description: "项目前缀 KeyPrefix、项目名称或 UUID（同时匹配归属项目与跨项目挂载）",
			},
			{
				Name:        "key",
				Type:        "string",
				Operators:   []string{"=", "!=", "~", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"},
				Description: "任务短 Key（支持历史 KeyAlias 精确匹配；~ 为大小写不敏感子串包含）",
			},
			{
				Name:        "number",
				Type:        "integer",
				Operators:   []string{"=", "!=", ">", ">=", "<", "<=", "IN", "NOT IN"},
				Description: "全局递增数字编号（支持带 # 前缀，如 #42）",
			},
			{
				Name:        "title",
				Type:        "string",
				Operators:   []string{"=", "!=", "~", "IN", "NOT IN"},
				Description: "任务标题（= 精确匹配；~ 大小写不敏感包含匹配）",
			},
			{
				Name:        "text",
				Type:        "string",
				Operators:   []string{"~", "=", "!=", "IS EMPTY", "IS NOT EMPTY"},
				Description: "全文检索（匹配 title / descriptionMd / shortKey；IS EMPTY 检查描述为空，别名 description）",
			},
			{
				Name:        "status",
				Type:        "string",
				Operators:   []string{"=", "!=", "IN", "NOT IN"},
				Description: "工作流状态名称（大小写不敏感）",
			},
			{
				Name:        "category",
				Type:        "enum",
				Operators:   []string{"=", "!=", "IN", "NOT IN"},
				Values:      []string{"Open", "Active", "Closed"},
				Description: "工作流状态分类",
			},
			{
				Name:        "resolution",
				Type:        "enum",
				Operators:   []string{"=", "!=", "IN", "NOT IN"},
				Values:      []string{"None", "Completed", "Canceled", "NotPlanned", "Duplicate"},
				Description: "任务解决结果",
			},
			{
				Name:        "priority",
				Type:        "enum",
				Operators:   []string{"=", "!=", ">", ">=", "<", "<=", "IN", "NOT IN"},
				Values:      []string{"None", "Low", "Medium", "High", "Urgent"},
				Description: "优先级（按 None < Low < Medium < High < Urgent 支持大小比较）",
			},
			{
				Name:        "assignee",
				Type:        "principal",
				Operators:   []string{"=", "!=", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"},
				Description: "指派人（DisplayName / Username / UUID，支持 currentUser() 与 membersOf(groupName)）",
			},
			{
				Name:        "creator",
				Type:        "principal",
				Operators:   []string{"=", "!=", "IN", "NOT IN"},
				Description: "创建人（DisplayName / Username / UUID，支持 currentUser() 与 membersOf(groupName)）",
			},
			{
				Name:        "cycle",
				Type:        "cycle",
				Operators:   []string{"=", "!=", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"},
				Description: "周期名称或 UUID（支持 currentCycle() / openSprints() / futureSprints() / closedSprints()）",
			},
			{
				Name:        "parent",
				Type:        "taskRef",
				Operators:   []string{"=", "!=", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"},
				Description: "父任务 UUID、数字编号（#42）或短 Key",
			},
			{
				Name:        "label",
				Type:        "string",
				Operators:   []string{"=", "!=", "IN", "NOT IN", "IS EMPTY", "IS NOT EMPTY"},
				Description: "任务标签名称（大小写不敏感匹配）",
			},
			{
				Name:        "isImplicit",
				Type:        "boolean",
				Operators:   []string{"=", "!="},
				Values:      []string{"true", "false"},
				Description: "是否归属隐式个人项目",
			},
			{
				Name:        "created",
				Type:        "datetime",
				Operators:   []string{"=", "!=", ">", ">=", "<", "<="},
				Description: "创建时间（ISO 8601、相对偏移如 -7d/-4h/+2w/-30m，或时间函数）",
			},
			{
				Name:        "updated",
				Type:        "datetime",
				Operators:   []string{"=", "!=", ">", ">=", "<", "<="},
				Description: "最后更新时间（同 created）",
			},
			{
				Name:        "closed",
				Type:        "datetime",
				Operators:   []string{"=", "!=", ">", ">=", "<", "<=", "IS EMPTY", "IS NOT EMPTY"},
				Description: "关闭时间（同 created，另支持 IS EMPTY / IS NOT EMPTY）",
			},
		},
		Operators: []jqlSchemaOperatorGroup{
			{
				Category: "comparison",
				Operators: []jqlSchemaOperator{
					{Symbol: "=", Description: "等于"},
					{Symbol: "!=", Description: "不等于"},
					{Symbol: ">", Description: "大于（适用于 number / priority / datetime）"},
					{Symbol: ">=", Description: "大于等于（适用于 number / priority / datetime）"},
					{Symbol: "<", Description: "小于（适用于 number / priority / datetime）"},
					{Symbol: "<=", Description: "小于等于（适用于 number / priority / datetime）"},
				},
			},
			{
				Category: "text",
				Operators: []jqlSchemaOperator{
					{Symbol: "~", Description: "模糊包含匹配（适用于 title / text / key；如需否定请使用 NOT (field ~ \"...\")）"},
				},
			},
			{
				Category: "set",
				Operators: []jqlSchemaOperator{
					{Symbol: "IN (...)", Description: "值在给定集合中"},
					{Symbol: "NOT IN (...)", Description: "值不在给定集合中"},
				},
			},
			{
				Category: "null",
				Operators: []jqlSchemaOperator{
					{Symbol: "IS EMPTY", Description: "字段为空（NULL 可作为 EMPTY 同义词；适用于 assignee / parent / text / description / key / cycle / label / closed）"},
					{Symbol: "IS NOT EMPTY", Description: "字段非空（NULL 可作为 EMPTY 同义词）"},
				},
			},
			{
				Category: "logical",
				Operators: []jqlSchemaOperator{
					{Symbol: "AND", Description: "逻辑与"},
					{Symbol: "OR", Description: "逻辑或"},
					{Symbol: "NOT", Description: "逻辑非（优先级：NOT > AND > OR，支持括号分组 (...)）"},
				},
			},
		},
		Functions: []jqlSchemaFunction{
			{
				Name:        "isReady",
				Signature:   "isReady()",
				Category:    "predicate",
				Description: "AI 拓扑谓词：筛选未关闭且不存在未关闭 Blocks 前置阻塞的可执行任务",
				Example:     "isReady() AND priority >= High",
			},
			{
				Name:        "inSubtree",
				Signature:   "inSubtree(projectKey)",
				Category:    "predicate",
				Description: "AI 拓扑谓词：按项目层级 ltree 路径筛选指定项目及其全部子项目（含跨项目挂载）内的任务",
				Example:     `inSubtree("CORE") AND category != Closed`,
			},
			{
				Name:        "linkedIssues",
				Signature:   "linkedIssues(idOrKey, [linkType], [direction])",
				Category:    "predicate",
				Description: "AI 拓扑谓词：筛选与指定任务存在关联的任务。blocks/precedes/duplicates 默认查 outward（本任务指向对方），blocked_by/depends_on/follows/duplicated_by 默认查 inward（对方指向本任务），relates_to 双向；可选第 3 参数 direction 支持 outward|inward|any",
				Example:     `linkedIssues("PROJ-12", "blocked_by")`,
			},
			{
				Name:        "currentUser",
				Signature:   "currentUser()",
				Category:    "principal",
				Description: "返回当前认证主体（Human 或 Agent），用于 assignee / creator",
				Example:     "assignee = currentUser() AND category != Closed",
			},
			{
				Name:        "membersOf",
				Signature:   "membersOf(groupName)",
				Category:    "principal",
				Description: "返回指定用户组的全部成员，用于 assignee / creator",
				Example:     `assignee = membersOf("backend")`,
			},
			{
				Name:        "currentCycle",
				Signature:   "currentCycle()",
				Category:    "cycle",
				Description: "返回当前活跃周期（别名 openSprints()），用于 cycle",
				Example:     "cycle = currentCycle() AND isReady()",
			},
			{
				Name:        "openSprints",
				Signature:   "openSprints()",
				Category:    "cycle",
				Description: "currentCycle() 的同义函数，返回当前活跃周期",
				Example:     "cycle = openSprints()",
			},
			{
				Name:        "futureSprints",
				Signature:   "futureSprints()",
				Category:    "cycle",
				Description: "返回尚未开始的未来周期，用于 cycle",
				Example:     "cycle = futureSprints()",
			},
			{
				Name:        "closedSprints",
				Signature:   "closedSprints()",
				Category:    "cycle",
				Description: "返回已关闭或已结束的周期，用于 cycle",
				Example:     "cycle = closedSprints()",
			},
			{
				Name:        "now",
				Signature:   "now([offset])",
				Category:    "datetime",
				Description: "当前 UTC 时间，支持可选偏移参数（m/h/d/w，如 \"-7d\"）",
				Example:     `updated >= now("-24h")`,
			},
			{
				Name:        "startOfDay",
				Signature:   "startOfDay([offset])",
				Category:    "datetime",
				Description: "当日 UTC 00:00:00，支持可选偏移参数",
				Example:     `created >= startOfDay("-7d")`,
			},
			{
				Name:        "endOfDay",
				Signature:   "endOfDay([offset])",
				Category:    "datetime",
				Description: "当日 UTC 23:59:59，支持可选偏移参数",
				Example:     "updated <= endOfDay()",
			},
			{
				Name:        "startOfWeek",
				Signature:   "startOfWeek([offset])",
				Category:    "datetime",
				Description: "本周一 UTC 00:00:00，支持可选偏移参数",
				Example:     "created >= startOfWeek()",
			},
			{
				Name:        "endOfWeek",
				Signature:   "endOfWeek([offset])",
				Category:    "datetime",
				Description: "本周日 UTC 23:59:59，支持可选偏移参数",
				Example:     "closed <= endOfWeek()",
			},
			{
				Name:        "startOfMonth",
				Signature:   "startOfMonth([offset])",
				Category:    "datetime",
				Description: "本月 1 日 UTC 00:00:00，支持可选偏移参数",
				Example:     "created >= startOfMonth()",
			},
		},
		Examples: []jqlSchemaExample{
			{
				Title:       "查找当前可执行的高优任务",
				Jql:         "isReady() AND priority >= High",
				Description: "筛选无未关闭阻塞且优先级为 High/Urgent 的可立即执行任务",
			},
			{
				Title:       "查找项目子树内未关闭的高优任务",
				Jql:         `inSubtree("CORE") AND category != Closed AND priority >= High`,
				Description: "覆盖 CORE 及其全部子项目与跨项目挂载中的未关闭高优任务",
			},
			{
				Title:       "查找指派给当前主体的待办任务",
				Jql:         "assignee = currentUser() AND isReady()",
				Description: "Agent 或用户拉取自己的可执行工作队列",
			},
			{
				Title:       "查找某任务的未关闭前置阻塞项",
				Jql:         `linkedIssues("PROJ-12", "blocked_by") AND category != Closed`,
				Description: "仅定位阻塞 PROJ-12 的未关闭前置任务（如需双向查询可传第 3 参数 \"any\"）",
			},
			{
				Title:       "查找近 7 天更新的未指派活跃周期任务",
				Jql:         `cycle = currentCycle() AND assignee IS EMPTY AND updated >= -7d`,
				Description: "排查当前周期中近期活跃但无人认领的任务",
			},
		},
	}
}

func renderJqlSchemaMarkdown(doc jqlSchemaDocument) string {
	var b strings.Builder
	b.WriteString("# NoaAtlas JQL Schema\n\n")

	b.WriteString("## Fields\n\n")
	b.WriteString("| Field | Type | Operators | Values | Description |\n")
	b.WriteString("| --- | --- | --- | --- | --- |\n")
	for _, f := range doc.Fields {
		vals := "-"
		if len(f.Values) > 0 {
			vals = "`" + strings.Join(f.Values, "`, `") + "`"
		}
		fmt.Fprintf(&b, "| `%s` | `%s` | `%s` | %s | %s |\n",
			f.Name,
			f.Type,
			strings.Join(f.Operators, "`, `"),
			vals,
			strings.ReplaceAll(f.Description, "|", "\\|"),
		)
	}

	b.WriteString("\n## Operators\n\n")
	b.WriteString("| Category | Operator | Description |\n")
	b.WriteString("| --- | --- | --- |\n")
	for _, g := range doc.Operators {
		for _, op := range g.Operators {
			fmt.Fprintf(&b, "| %s | `%s` | %s |\n",
				g.Category,
				op.Symbol,
				strings.ReplaceAll(op.Description, "|", "\\|"),
			)
		}
	}

	b.WriteString("\n## Functions\n\n")
	b.WriteString("| Function | Category | Description | Example |\n")
	b.WriteString("| --- | --- | --- | --- |\n")
	for _, fn := range doc.Functions {
		fmt.Fprintf(&b, "| `%s` | %s | %s | `%s` |\n",
			fn.Signature,
			fn.Category,
			strings.ReplaceAll(fn.Description, "|", "\\|"),
			strings.ReplaceAll(fn.Example, "|", "\\|"),
		)
	}

	b.WriteString("\n## AI Agent Examples\n\n")
	for _, ex := range doc.Examples {
		fmt.Fprintf(&b, "- **%s**: `%s` — %s\n", ex.Title, ex.Jql, ex.Description)
	}

	return b.String()
}

func newJqlCmd(profileFlag *string) *cobra.Command {
	jqlCmd := &cobra.Command{
		Use:   "jql",
		Short: "Inspect JQL schema and validate JQL queries",
	}

	jqlCmd.AddCommand(newJqlSchemaCmd())
	jqlCmd.AddCommand(newJqlValidateCmd(profileFlag))
	return jqlCmd
}

func newJqlSchemaCmd() *cobra.Command {
	var outputFormat string

	cmd := &cobra.Command{
		Use:   "schema",
		Short: "Print offline JQL schema (fields, operators, functions, examples)",
		Args:  cobra.NoArgs,
		RunE: func(cmd *cobra.Command, _ []string) error {
			doc := buildJqlSchema()
			switch strings.ToLower(strings.TrimSpace(outputFormat)) {
			case "", "md", "markdown":
				_, err := fmt.Fprint(cmd.OutOrStdout(), renderJqlSchemaMarkdown(doc))
				return err
			case "json":
				return output.WriteJSON(cmd.OutOrStdout(), doc)
			default:
				return fmt.Errorf("不支持的输出格式 %q，可选值: md|json", outputFormat)
			}
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", "md", "Output format: md|json")
	return cmd
}

func newJqlValidateCmd(profileFlag *string) *cobra.Command {
	var outputFormat string

	cmd := &cobra.Command{
		Use:   "validate <JQL>",
		Short: "Validate a JQL expression via the server",
		Args:  cobra.MinimumNArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			format := strings.ToLower(strings.TrimSpace(outputFormat))
			if format == "" {
				format = "table"
			}
			if format != "table" && format != "json" {
				return fmt.Errorf("不支持的输出格式 %q，可选值: table|json", outputFormat)
			}

			jqlExpr := strings.TrimSpace(strings.Join(args, " "))
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			res, err := client.ValidateJql(cmd.Context(), jqlExpr)
			if err != nil {
				return err
			}

			out := cmd.OutOrStdout()
			if res.Valid {
				if format == "json" {
					return output.WriteJSON(out, res)
				}
				return output.WriteTable(out, []string{"VALID", "MESSAGE"}, [][]string{{"true", "OK"}})
			}

			cmd.SilenceUsage = true
			if format == "json" {
				if err := output.WriteJSON(out, res); err != nil {
					return err
				}
			} else {
				_ = output.WriteTable(
					out,
					[]string{"VALID", "LINE", "COLUMN", "ERROR"},
					[][]string{{
						"false",
						strconv.Itoa(int(res.Line)),
						strconv.Itoa(int(res.Column)),
						res.Error,
					}},
				)
			}
			return fmt.Errorf("JQL 语法错误 (line %d, column %d): %s", res.Line, res.Column, res.Error)
		},
	}

	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|json")
	return cmd
}

func newQueryCmd(profileFlag *string) *cobra.Command {
	var opts taskQueryOptions

	cmd := &cobra.Command{
		Use:   "query [JQL...]",
		Short: "Query tasks using JQL with optional limit and field projection",
		RunE: func(cmd *cobra.Command, args []string) error {
			posJql := strings.TrimSpace(strings.Join(args, " "))
			flagJql := strings.TrimSpace(opts.jql)
			if posJql != "" && flagJql != "" {
				return fmt.Errorf("请勿同时通过位置参数和 --jql 指定查询语句")
			}
			if posJql != "" {
				opts.jql = posJql
			}
			return executeTaskListQuery(cmd, *profileFlag, opts)
		},
	}

	cmd.Flags().StringVarP(&opts.outputFormat, "output", "o", string(output.FormatTable), "Output format: table|wide|json|yaml|md")
	cmd.Flags().StringVarP(&opts.project, "project", "p", "", "Filter by project key prefix or ID")
	cmd.Flags().BoolVar(&opts.allProjects, "all-projects", false, "Ignore default/bound project filter and query across all projects")
	cmd.Flags().StringVar(&opts.jql, "jql", "", "JQL query expression (alternative to positional argument)")
	cmd.Flags().StringVarP(&opts.keyword, "search", "q", "", "Combine JQL with multi-word keyword search (title/key/description/comments)")
	cmd.Flags().StringVar(&opts.category, "category", "", "Filter by state category: Open|Active|Closed")
	cmd.Flags().BoolVar(&opts.readyOnly, "ready", false, "Show only tasks with no unresolved blockers")
	cmd.Flags().StringVar(&opts.cycle, "cycle", "", "Filter by cycle name or ID")
	cmd.Flags().IntVar(&opts.limit, "limit", 0, "Maximum number of tasks per page (or total cap with --all; 0 = server default)")
	cmd.Flags().StringVar(&opts.cursor, "cursor", "", "Pagination cursor token from a previous page")
	cmd.Flags().BoolVar(&opts.all, "all", false, "Automatically fetch all matching pages")
	cmd.Flags().StringVar(&opts.fields, "fields", "", "Comma-separated whitelist of fields to include in output")
	return cmd
}
