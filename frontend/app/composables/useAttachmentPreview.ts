import {
  readAttachmentPreviewMode,
  type AttachmentPreviewMode
} from '~/utils/attachmentPreviewPref'
import type { AttachmentPreviewTarget } from '~/utils/attachmentPreview'

/**
 * 附件只读预览全局状态：任意组件（附件条、Markdown 内链）可触发，
 * 由挂载在任务详情中的 AttachmentPreviewHost 统一渲染。
 */
export function useAttachmentPreview() {
  const target = useState<AttachmentPreviewTarget | null>('atlas-attachment-preview-target', () => null)
  const mode = useState<AttachmentPreviewMode>('atlas-attachment-preview-mode', () => 'drawer')
  const wide = useState<boolean>('atlas-attachment-preview-wide', () => false)
  // 宿主已挂载计数：未挂载时调用方应回退到原有打开方式
  const hostCount = useState<number>('atlas-attachment-preview-hosts', () => 0)
  // 附件列表版本号：编辑器等位置上传后递增，附件条据此刷新
  const attachmentsVersion = useState<number>('atlas-attachments-version', () => 0)

  function open(next: AttachmentPreviewTarget) {
    mode.value = readAttachmentPreviewMode()
    wide.value = false
    target.value = next
  }

  function close() {
    target.value = null
  }

  function switchMode() {
    mode.value = mode.value === 'drawer' ? 'modal' : 'drawer'
  }

  function bumpAttachmentsVersion() {
    attachmentsVersion.value += 1
  }

  return {
    target,
    mode,
    wide,
    hostCount,
    hostMounted: computed(() => hostCount.value > 0),
    attachmentsVersion,
    open,
    close,
    switchMode,
    bumpAttachmentsVersion
  }
}
