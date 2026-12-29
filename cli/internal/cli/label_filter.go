package cli

import (
	"fmt"
	"strings"
)

// BuildLabelFilterJQL 统一解析 --label 参数为 JQL 表达式：
// - 多个 --label flag 与逗号 ',' 完全等价，均为 OR；
// - 加号 '+' 表示同一分组内的 AND（例如 bug+urgent,p0 -> ((label = "bug" AND label = "urgent") OR label = "p0")）。
func BuildLabelFilterJQL(rawValues []string) (string, error) {
	if len(rawValues) == 0 {
		return "", nil
	}

	var singleTerms []string
	var andBranches []string
	seenSingle := make(map[string]struct{})
	seenBranch := make(map[string]struct{})

	for _, raw := range rawValues {
		if strings.TrimSpace(raw) == "" {
			return "", fmt.Errorf("--label 不能为空（使用 ',' 表示 OR，'+' 表示 AND）")
		}
		orParts := strings.Split(raw, ",")
		for _, orPart := range orParts {
			group := strings.TrimSpace(orPart)
			if group == "" {
				return "", fmt.Errorf("无效的 --label 表达式 %q：逗号分隔的分组不能为空", raw)
			}

			andParts := strings.Split(group, "+")
			var terms []string
			seenTerm := make(map[string]struct{}, len(andParts))
			for _, ap := range andParts {
				name := strings.TrimSpace(ap)
				if name == "" {
					return "", fmt.Errorf("无效的 --label 表达式 %q：'+' 连接的标签名不能为空", raw)
				}
				lower := strings.ToLower(name)
				if _, ok := seenTerm[lower]; ok {
					continue
				}
				seenTerm[lower] = struct{}{}
				terms = append(terms, name)
			}

			if len(terms) == 1 {
				key := strings.ToLower(terms[0])
				if _, ok := seenSingle[key]; ok {
					continue
				}
				seenSingle[key] = struct{}{}
				singleTerms = append(singleTerms, terms[0])
				continue
			}

			conds := make([]string, 0, len(terms))
			normParts := make([]string, 0, len(terms))
			for _, name := range terms {
				conds = append(conds, fmt.Sprintf(`label = "%s"`, escapeJQLString(name)))
				normParts = append(normParts, strings.ToLower(name))
			}
			branchKey := strings.Join(normParts, "+")
			if _, ok := seenBranch[branchKey]; ok {
				continue
			}
			seenBranch[branchKey] = struct{}{}
			andBranches = append(andBranches, "("+strings.Join(conds, " AND ")+")")
		}
	}

	var orExprs []string
	if len(andBranches) > 0 {
		orExprs = append(orExprs, andBranches...)
	}
	if len(singleTerms) == 1 {
		orExprs = append(orExprs, fmt.Sprintf(`label = "%s"`, escapeJQLString(singleTerms[0])))
	} else if len(singleTerms) > 1 {
		quoted := make([]string, 0, len(singleTerms))
		for _, name := range singleTerms {
			quoted = append(quoted, fmt.Sprintf(`"%s"`, escapeJQLString(name)))
		}
		if len(andBranches) == 0 {
			return fmt.Sprintf("label IN (%s)", strings.Join(quoted, ", ")), nil
		}
		for _, name := range singleTerms {
			orExprs = append(orExprs, fmt.Sprintf(`label = "%s"`, escapeJQLString(name)))
		}
	}

	if len(orExprs) == 0 {
		return "", nil
	}
	if len(orExprs) == 1 {
		return orExprs[0], nil
	}
	return "(" + strings.Join(orExprs, " OR ") + ")", nil
}

// CombineJQL 使用 AND 安全合并两段 JQL 表达式。
func CombineJQL(baseJQL, extraJQL string) string {
	base := strings.TrimSpace(baseJQL)
	extra := strings.TrimSpace(extraJQL)
	if base == "" {
		return extra
	}
	if extra == "" {
		return base
	}
	return "(" + base + ") AND (" + extra + ")"
}

func escapeJQLString(s string) string {
	escaped := strings.ReplaceAll(s, `\`, `\\`)
	return strings.ReplaceAll(escaped, `"`, `\"`)
}
