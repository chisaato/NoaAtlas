<script setup lang="ts">
import { getWorkspaceProjectSettingsPath } from '~/utils/workspaceRoutes'

const route = useRoute()
const projectId = String(route.params.id ?? '')
</script>

<template>
  <LegacyWorkspaceRedirect :build-target="(wsId) => getWorkspaceProjectSettingsPath(wsId, projectId, 'workflow')" />
</template>
