<script setup lang="ts">
import { getWorkspaceSettingsPath } from '~/utils/workspaceRoutes'
</script>

<template>
  <LegacyWorkspaceRedirect :build-target="(wsId) => getWorkspaceSettingsPath(wsId, 'workflows')" />
</template>
