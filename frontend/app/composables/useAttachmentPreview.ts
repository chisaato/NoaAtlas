import {
  readAttachmentPreviewMode,
  type AttachmentPreviewMode
} from '~/utils/attachmentPreviewPref'
import type { AttachmentPreviewTarget } from '~/utils/attachmentPreview'

/**
 * 附件只读预览与全站图片 Lightbox 全局状态：
 * 由挂载在 app.vue 中的 AttachmentPreviewHost 统一渲染。
 */
export function useAttachmentPreview() {
  const target = useState<AttachmentPreviewTarget | null>('atlas-attachment-preview-target', () => null)
  const mode = useState<AttachmentPreviewMode>('atlas-attachment-preview-mode', () => 'drawer')
  const wide = useState<boolean>('atlas-attachment-preview-wide', () => false)
  const gallery = useState<AttachmentPreviewTarget[]>('atlas-attachment-preview-gallery', () => [])
  const galleryIndex = useState<number>('atlas-attachment-preview-gallery-index', () => 0)
  const isLightbox = useState<boolean>('atlas-attachment-preview-lightbox', () => false)
  // 宿主已挂载计数：未挂载时调用方应回退到原有打开方式
  const hostCount = useState<number>('atlas-attachment-preview-hosts', () => 0)
  // 附件列表版本号：编辑器等位置上传后递增，附件条据此刷新
  const attachmentsVersion = useState<number>('atlas-attachments-version', () => 0)

  function open(next: AttachmentPreviewTarget) {
    mode.value = readAttachmentPreviewMode()
    wide.value = false
    isLightbox.value = false
    gallery.value = []
    galleryIndex.value = 0
    target.value = next
  }

  function openImageLightbox(images: AttachmentPreviewTarget[], initialIndex = 0) {
    if (images.length === 0) return
    const safeIdx = Math.min(Math.max(0, initialIndex), images.length - 1)
    gallery.value = images
    galleryIndex.value = safeIdx
    isLightbox.value = true
    target.value = images[safeIdx]!
  }

  function stepGallery(delta: -1 | 1) {
    const list = gallery.value
    if (list.length <= 1) return
    const nextIdx = (galleryIndex.value + delta + list.length) % list.length
    galleryIndex.value = nextIdx
    target.value = list[nextIdx]!
  }

  function close() {
    target.value = null
    isLightbox.value = false
    gallery.value = []
    galleryIndex.value = 0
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
    gallery,
    galleryIndex,
    isLightbox,
    hostCount,
    hostMounted: computed(() => hostCount.value > 0),
    attachmentsVersion,
    open,
    openImageLightbox,
    stepGallery,
    close,
    switchMode,
    bumpAttachmentsVersion
  }
}
