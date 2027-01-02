<script setup lang="ts">
import { getWorkspaceProjectsIndexSettingsPath } from '~/utils/workspaceRoutes'
</script>

<template>
  <LegacyWorkspaceRedirect :build-target="getWorkspaceProjectsIndexSettingsPath" />
</template>
