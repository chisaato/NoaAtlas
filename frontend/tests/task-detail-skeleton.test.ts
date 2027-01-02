import { readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'

const readSource = (relativePath: string) =>
  readFileSync(resolve(process.cwd(), relativePath), 'utf8')

describe('TaskDetailSkeleton & instant preview', () => {
  it('TaskDetailSkeleton renders full-width responsive layout with a11y and reduced-motion support', () => {
    const src = readSource('app/components/TaskDetailSkeleton.vue')

    expect(src).toContain('w-full')
    expect(src).toContain('max-w-5xl')
    expect(src).toContain('pt-safe')
    expect(src).toContain('h-12')
    expect(src).toContain('aria-busy="true"')
    expect(src).toContain('role="status"')
    expect(src).toContain('lg:w-64')
    expect(src).toContain('motion-reduce:animate-none')
    expect(src).toContain('UDashboardSidebarToggle')
    expect(src).toContain("emit('back')")
  })

  it('TaskDetailView supports detailPending local skeletons without hiding core content', () => {
    const src = readSource('app/components/TaskDetailView.vue')
    const relationsSrc = readSource('app/components/TaskDetailRelations.vue')
    const activitySrc = readSource('app/components/TaskActivityFeed.vue')

    expect(src).toContain('detailPending?: boolean')
    expect(relationsSrc).toContain('aria-busy="true"')
    expect(relationsSrc).toContain('v-if="detailPending"')
    expect(activitySrc).toContain('aria-busy="true"')
    expect(activitySrc).toContain('v-if="detailPending"')
  })

  it('tasks/[id].vue uses TaskDetailSkeleton and does not block first paint on linkCandidates', () => {
    const src = readSource('app/pages/w/[wsId]/tasks/[id].vue')
    const sessionSrc = readSource('app/composables/useTaskDetailSession.ts')

    expect(src).toContain('<TaskDetailSkeleton')
    expect(src).not.toContain('p-8 max-w-4xl mx-auto space-y-4')
    expect(src).not.toContain('linkCandidates.value = await api.listTasks(')
    expect(src).toContain('useTaskDetailSession(')
    expect(sessionSrc).toContain('void loadLinkCandidates(')
  })
})
