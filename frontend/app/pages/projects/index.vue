<script setup lang="ts">
import { getWorkspaceProjectsPath } from '~/utils/workspaceRoutes'
</script>

<template>
  <LegacyWorkspaceRedirect :build-target="getWorkspaceProjectsPath" />
</template>
