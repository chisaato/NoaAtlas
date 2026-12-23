# 05: 服务端动态 Tab 补全与 fzf 流式协作

**What to build:** 提供类 `rclone` 的服务端动态 Tab 补全体验，覆盖远端任务、项目、视图、周期、状态与成员，并通过本地短命缓存、前缀过滤、硬超时静默降级与 `fzf` 流式协作保证补全既丰富又永不卡死终端。

**Blocked by:** 04: kubectl 风格查询与三层渐进任务编辑

**Status:** ready-for-agent

- [ ] 提供 `atlas completion <bash|zsh|fish|powershell>` 命令，生成开箱即用的 Shell 补全脚本。
- [ ] 通过 Cobra 动态补全接口为 Task Key（附带简短标题描述）、Project Key、Saved View 名称、Cycle 名称、Workflow State 与 Assignee 用户名提供实时服务端补全。
- [ ] 内置按 **CLI Profile** 隔离的本地短命缓存（默认 TTL 30 秒，可配置/清空），并在任意写操作（创建、编辑、移动、指派等）成功后主动使相关缓存失效。
- [ ] 动态补全请求强制使用当前输入做前缀过滤与合理数量上限，并配置 800ms 硬超时；网络离线、未登录或超时时静默降级返回空候选且不影响终端响应。
- [ ] 补全候选输出格式保持对 `fzf` / `fzf-tab` 友好，支持增量筛选与流式读取而不要求 CLI 一次性预加载全量历史数据。
- [ ] Go 测试验证缓存命中、TTL 过期、Profile 隔离、写后失效、前缀过滤以及慢响应超时降级。
