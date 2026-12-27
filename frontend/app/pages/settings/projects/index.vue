<script setup lang="ts">
import { getProjectSettingsPath } from '~/utils/settingsNav'

useHead({
  title: '项目设置 · Noa.Atlas'
})

const router = useRouter()
const ws = useAtlasWorkspace()

const targetProject = computed(() =>
  ws.activeProject.value
  ?? ws.formalProjects.value[0]
  ?? ws.implicitProjects.value[0]
  ?? null
)

watch(
  [() => ws.meta.value.loaded, targetProject],
  ([loaded, target]) => {
    if (!loaded || !target) return
    void router.replace(getProjectSettingsPath(target.id))
  },
  { immediate: true }
)
</script>

<template>
  <ProjectSettingsShell :project="null" title="项目设置">
    <template #empty>
      <div class="rounded-xl border border-default bg-elevated/30 p-8 text-center space-y-3">
        <UIcon name="i-lucide-folder-kanban" class="mx-auto size-8 text-muted" />
        <p class="text-sm font-medium text-default">当前工作区还没有项目</p>
        <p class="text-xs text-muted">请返回工作台创建项目后再进入对应项目设置页。</p>
        <UButton size="sm" color="primary" variant="soft" label="返回工作台" to="/" />
      </div>
    </template>
  </ProjectSettingsShell>
</template>
