# 领域建模与 ADR 约定

NoaAtlas 采用单上下文布局：

- **术语表**：根目录 [GLOSSARY.md](../../GLOSSARY.md)
- **架构决策记录**：`docs/adr/NNNN-<slug>.md`

## 术语表（GLOSSARY.md）

- 只记录业务与领域概念的定义、边界与易混淆术语（`_Avoid_`），不写入实现细节、表结构或代码路径。
- 每个词条保持 1–2 句精炼定义，引用其他术语时使用加粗链接形式。
- 新增或重命名核心概念时，与代码或 Spec 同批更新 `GLOSSARY.md`。

## ADR（docs/adr/）

- 仅当决策同时满足“**难以逆转 + 存在反直觉或易踩坑之处 + 有真实权衡**”时才新建 ADR。
- 编号从 `0001` 起顺序递增，文件名为 `NNNN-<kebab-slug>.md`。
- 每篇 ADR 至少包含：状态、背景（Context）、决策（Decision）、理由与权衡（Rationale / Trade-offs）以及后果（Consequences）；涉及后续待拍板项时显式标注为未决，不得冒充已接受决策。
