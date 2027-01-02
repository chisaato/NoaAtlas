<script setup lang="ts">
import { getWorkspaceNewTaskPath } from '~/utils/workspaceRoutes'
</script>

<template>
  <LegacyWorkspaceRedirect :build-target="getWorkspaceNewTaskPath" />
</template>
