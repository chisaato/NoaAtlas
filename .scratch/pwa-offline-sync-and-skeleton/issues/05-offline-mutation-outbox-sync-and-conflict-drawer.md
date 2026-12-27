---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-31"
blocked_by:
  - "ATLAS-28"
  - "ATLAS-29"
  - "ATLAS-30"
---

# 实现离线写入队列（Outbox）、乐观更新、上线自动同步与冲突解决抽屉

## 目标

支持移动端/弱网/短期断线期间的高频任务写入先落本地队列并乐观生效，联网后自动按序回放同步，并提供可查看、重试、放弃与解决 `409` 正文冲突的同步队列抽屉。详细规格见 [spec.md](../spec.md)。

## 改动范围

1. **离线支持边界与禁用提示**
   - 支持离线入队：新建任务、编辑标题/描述/状态/优先级/负责人/完结原因、列表勾选完成/看板拖拽改状态、发表评论、添加子任务。
   - 离线禁用并提示「需联网操作」：附件图片上传、工作区/项目/ACL/成员/超管设置、任务删除、DAG 依赖连线、JQL 语法校验。
2. **持久化 Outbox 与同步引擎**
   - 新增 `frontend/app/composables/useOfflineSync.ts`（或拆分纯队列引擎 `frontend/app/utils/outboxEngine.ts` 以便单测）：
     - 离线或请求遇网络中断 / `AuthTransientError` 时入队 `offlineDb.outbox` 并乐观更新本地缓存；
     - 离线新建任务生成临时 ID `local-<uuid>`，立即插入列表/看板顶部并标 `待同步` 徽标，可点进详情继续编辑与评论；
     - 所有创建类请求附带客户端 UUID `Idempotency-Key`；编辑标题/正文附带本地基准 `expectedUpdatedAt`；
     - 恢复在线、`visibilitychange` 或手动点击重试时，先调用 `authClient.ensureFreshSession()` 刷新会话，按 FIFO 回放；
     - 维护 `tempId -> realId` 映射，自动改写后续队列项中的任务/父任务 ID，若用户停留在 `/tasks/local-<uuid>` 则静默 `router.replace` 到真实 `ATLAS-xx` 且保留焦点。
3. **顶部状态条与同步队列 Slideover 抽屉**
   - 升级 `frontend/app/app.vue` 顶部状态条：实时展示「离线中 · 待同步 N 条 / 正在同步 / N 条失败或冲突」，点击展开抽屉。
   - 新增 `frontend/app/components/SyncQueueDrawer.vue`：列表展示每条操作状态，支持单条重试、放弃；`409 task_content_conflict` 并排对比「本地版本 vs 云端最新版本」，提供「覆盖云端 / 采用云端 / 复制本地内容」三选一裁决。
4. **测试**
   - 新增 Vitest 测试覆盖 FIFO 回放、临时 ID 替换映射、网络暂态重试、以及 `409` 冲突三选一状态流转。

## 验收标准

- 断网新建任务、改状态、评论、加子任务均即时呈现且刷新不丢；恢复联网后自动同步无重复记录，临时 ID 路由平滑切换至真实 Key。
- 冲突条目清晰进入抽屉并可三选一解决，不静默覆盖云端正文。
- 离线受限操作均明确禁用并提示「需联网操作」。
