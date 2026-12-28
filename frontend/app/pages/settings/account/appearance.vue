<script setup lang="ts">
import {
  DEFAULT_THEME_ACCENT_HEX,
  PALETTE_SHADES,
  THEME_ACCENT_PRESETS,
  getContrastRatio,
  getReadableForeground,
  normalizeHexColor
} from '~/utils/themePalette'

useHead({
  title: '外观与主题 · 个人账号 · Noa.Atlas'
})

const colorMode = useColorMode()
const { accentHex, accentPresetId, scale, setAccentHex, selectPreset, resetToDefault } = useThemeAccent()

const hexDraft = ref(accentHex.value)
const hexError = ref<string | null>(null)

watch(accentHex, (val) => {
  hexDraft.value = val
  hexError.value = null
})

const modeOptions = [
  { label: '跟随系统', value: 'system', icon: 'i-lucide-monitor' },
  { label: '浅色', value: 'light', icon: 'i-lucide-sun' },
  { label: '深色', value: 'dark', icon: 'i-lucide-moon' }
] as const

const isDefault = computed(() =>
  accentHex.value.toUpperCase() === DEFAULT_THEME_ACCENT_HEX.toUpperCase()
)

const lightContrast = computed(() => {
  const bg = scale.value[500]
  return {
    bg,
    fg: '#FFFFFF',
    ratioOnWhiteBtn: getContrastRatio(bg, '#FFFFFF').toFixed(2),
    ratioAsTextOnSurface: getContrastRatio(bg, '#F8FAFC').toFixed(2)
  }
})

const darkContrast = computed(() => {
  const bg = scale.value[400]
  return {
    bg,
    fg: '#0B1120',
    ratioOnBtn: getContrastRatio(bg, '#0B1120').toFixed(2),
    ratioAsTextOnSurface: getContrastRatio(bg, '#0B1120').toFixed(2)
  }
})

function handleHexInput(val: string) {
  hexDraft.value = val
  hexError.value = null
}

function handleApplyHex() {
  const norm = normalizeHexColor(hexDraft.value)
  if (!norm) {
    hexError.value = '请输入有效的 3 位或 6 位 Hex 颜色（例如 #2563EB）'
    return
  }
  setAccentHex(norm)
}

function handlePickerChange(e: Event) {
  const input = e.target as HTMLInputElement
  if (input.value) {
    setAccentHex(input.value)
  }
}
</script>

<template>
  <AccountSettingsShell title="外观与主题">
    <!-- 明暗模式 -->
    <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
      <div>
        <h2 class="text-sm font-semibold text-default">明暗外观</h2>
        <p class="mt-0.5 text-xs text-muted">选择界面配色方案，支持跟随操作系统自动切换。</p>
      </div>

      <div class="grid grid-cols-3 gap-2.5 sm:max-w-md">
        <UButton
          v-for="opt in modeOptions"
          :key="opt.value"
          :color="colorMode.preference === opt.value ? 'primary' : 'neutral'"
          :variant="colorMode.preference === opt.value ? 'soft' : 'outline'"
          :icon="opt.icon"
          :label="opt.label"
          class="min-h-10 justify-center"
          @click="colorMode.preference = opt.value"
        />
      </div>
    </section>

    <!-- 主题主色调 -->
    <section class="space-y-5 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
      <div class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 class="text-sm font-semibold text-default">主色调</h2>
          <p class="mt-0.5 text-xs text-muted">
            基于 OKLCH 感知均匀色空间自动生成 50–950 完整色阶，并执行 sRGB 色域收敛以保持色彩纯净与可读性。
          </p>
        </div>
        <UButton
          v-if="!isDefault"
          size="xs"
          color="neutral"
          variant="outline"
          icon="i-lucide-rotate-ccw"
          label="恢复默认诺亚蓝"
          @click="resetToDefault"
        />
      </div>

      <!-- 预设色卡 -->
      <div class="grid grid-cols-1 gap-2.5 sm:grid-cols-2 lg:grid-cols-3">
        <button
          v-for="preset in THEME_ACCENT_PRESETS"
          :key="preset.id"
          type="button"
          class="flex items-center gap-3 rounded-lg border px-3 py-2.5 text-left transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
          :class="accentPresetId === preset.id
            ? 'border-primary bg-primary/10'
            : 'border-default bg-default hover:bg-elevated/50'"
          @click="selectPreset(preset.id)"
        >
          <span
            class="flex size-7 shrink-0 items-center justify-center rounded-full ring-1 ring-inset ring-black/10"
            :style="{ backgroundColor: preset.hex }"
          >
            <UIcon
              v-if="accentPresetId === preset.id"
              name="i-lucide-check"
              class="size-4"
              :style="{ color: getReadableForeground(preset.hex) }"
            />
          </span>
          <span class="min-w-0 flex-1">
            <span class="flex items-center gap-1.5">
              <span class="truncate text-sm font-medium text-default">{{ preset.name }}</span>
              <UBadge v-if="preset.isDefault" color="primary" variant="subtle" size="xs">默认</UBadge>
            </span>
            <span class="block truncate text-xs text-muted">{{ preset.description }}</span>
          </span>
        </button>
      </div>

      <!-- 自定义颜色 -->
      <form class="flex flex-wrap items-end gap-3 border-t border-default/60 pt-4" @submit.prevent="handleApplyHex">
        <div class="space-y-1.5">
          <label for="theme-accent-picker" class="block text-xs font-medium text-default">自定义取色</label>
          <div class="flex h-9 w-12 items-center justify-center overflow-hidden rounded-md border border-default bg-default">
            <input
              id="theme-accent-picker"
              type="color"
              :value="accentHex"
              class="size-12 cursor-pointer border-0 bg-transparent p-0"
              aria-label="选择自定义主题主色"
              @input="handlePickerChange"
            >
          </div>
        </div>

        <UFormField label="Hex 色值" :error="hexError ?? undefined" class="w-44">
          <UInput
            :model-value="hexDraft"
            placeholder="#2563EB"
            autocorrect="off"
            autocapitalize="none"
            spellcheck="false"
            size="sm"
            :ui="{ base: 'text-base sm:text-sm font-mono uppercase' }"
            class="w-full"
            @update:model-value="handleHexInput"
          />
        </UFormField>

        <UButton type="submit" size="sm" color="primary" variant="soft" label="应用色值" />
      </form>
    </section>

    <!-- OKLCH 派生色阶与 WCAG 对比度预览 -->
    <section class="space-y-4 border-t border-default/60 pt-5 first:border-t-0 first:pt-0">
      <div>
        <h2 class="text-sm font-semibold text-default">色阶与对比度预览</h2>
        <p class="mt-0.5 text-xs text-muted">
          当前主色 <span class="font-mono text-default">{{ accentHex }}</span> 自动生成的 OKLCH 11 级色阶及实时 WCAG 对比度。
        </p>
      </div>

      <!-- 50..950 色带 -->
      <div class="grid grid-cols-11 gap-1">
        <div v-for="shade in PALETTE_SHADES" :key="shade" class="space-y-1 text-center">
          <div
            class="h-10 rounded-md ring-1 ring-inset ring-black/10"
            :style="{ backgroundColor: scale[shade] }"
            :title="`${shade}: ${scale[shade]}`"
          />
          <div class="font-mono text-xs text-muted tabular-nums">{{ shade }}</div>
        </div>
      </div>

      <!-- 组件与对比度卡片 -->
      <div class="grid gap-3 sm:grid-cols-2">
        <div class="space-y-3 rounded-lg border border-default bg-[#F8FAFC] p-4 text-[#1E293B]">
          <div class="flex items-center justify-between text-xs">
            <span class="font-medium">浅色表面预览</span>
            <span class="font-mono tabular-nums" :style="{ color: lightContrast.bg }">
              文本 {{ lightContrast.ratioAsTextOnSurface }}:1
            </span>
          </div>
          <div class="flex flex-wrap items-center gap-2">
            <span
              class="inline-flex items-center rounded-md px-3 py-1.5 text-xs font-medium"
              :style="{ backgroundColor: lightContrast.bg, color: lightContrast.fg }"
            >
              主按钮 ({{ lightContrast.ratioOnWhiteBtn }}:1)
            </span>
            <span
              class="inline-flex items-center rounded-md px-2.5 py-1 text-xs font-medium"
              :style="{ backgroundColor: scale[100], color: scale[700] }"
            >
              选中标签
            </span>
          </div>
        </div>

        <div class="space-y-3 rounded-lg border border-[#2A3A58] bg-[#0B1120] p-4 text-[#E2E8F0]">
          <div class="flex items-center justify-between text-xs">
            <span class="font-medium">深色表面预览</span>
            <span class="font-mono tabular-nums" :style="{ color: scale[400] }">
              文本 {{ darkContrast.ratioAsTextOnSurface }}:1
            </span>
          </div>
          <div class="flex flex-wrap items-center gap-2">
            <span
              class="inline-flex items-center rounded-md px-3 py-1.5 text-xs font-medium"
              :style="{ backgroundColor: darkContrast.bg, color: darkContrast.fg }"
            >
              主按钮 ({{ darkContrast.ratioOnBtn }}:1)
            </span>
            <span
              class="inline-flex items-center rounded-md px-2.5 py-1 text-xs font-medium"
              :style="{ backgroundColor: scale[900], color: scale[300] }"
            >
              选中标签
            </span>
          </div>
        </div>
      </div>
    </section>
  </AccountSettingsShell>
</template>
