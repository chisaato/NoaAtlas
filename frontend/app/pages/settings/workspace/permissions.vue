<script setup lang="ts">
import { getWorkspaceSettingsPath } from '~/utils/workspaceRoutes'
</script>

<template>
  <LegacyWorkspaceRedirect :build-target="(wsId) => getWorkspaceSettingsPath(wsId, 'permissions')" />
</template>
