import type { Editor } from '@tiptap/core'
import type { ComputedRef, Ref } from 'vue'
import { formatAttachmentMarkdown, insertMarkdownAtCursor } from '~/utils/attachments'
import { AtlasApiError, extractApiErrorMessage } from '~/utils/authClient'
import { extractImageFilesFromDataTransfer } from '~/utils/editorExtensions'
import { prepareImageForUpload } from '~/utils/imageCompression'

export interface UseMarkdownEditorUploadOptions {
  projectId: () => string | undefined
  taskId: () => string | undefined
  effectiveReadonly: ComputedRef<boolean>
  isUploadBlocked: ComputedRef<boolean>
  isCompact: ComputedRef<boolean>
  sourceMode: Ref<boolean>
  getEditor: () => Editor | null
  textareaRef: ComputedRef<HTMLTextAreaElement | null>
  uploadActionsRef: Ref<{ triggerFilePicker: () => void; triggerImagePicker: () => void } | null>
  validateUploadAllowed: () => string | null
  onMarkdownInserted: (nextMd: string, shouldSave: boolean) => void
  autoResizeTextarea: () => void
}

export function useMarkdownEditorUpload(options: UseMarkdownEditorUploadOptions) {
  const api = useAtlasApi()
  const preview = useAttachmentPreview()

  const uploading = ref(false)
  const pickingFile = ref(false)
  const uploadError = ref<string | null>(null)

  function triggerFilePicker() {
    if (options.isUploadBlocked.value || uploading.value) return
    options.uploadActionsRef.value?.triggerFilePicker()
  }

  async function uploadSingleFile(rawFile: File): Promise<boolean> {
    const blockedReason = options.validateUploadAllowed()
    if (blockedReason) {
      uploadError.value = blockedReason
      return false
    }

    const file = await prepareImageForUpload(rawFile)
    const uploaded = await api.uploadAttachment(file, {
      projectId: options.projectId(),
      taskId: options.taskId()
    })
    const fullUrl = api.authClient.resolveUrl(uploaded.url)
    preview.bumpAttachmentsVersion()
    const editor = options.getEditor()

    if (!options.sourceMode.value && editor) {
      if (uploaded.isImage) {
        editor.chain().focus().setImage({ src: fullUrl, alt: uploaded.fileName }).run()
      } else {
        editor
          .chain()
          .focus()
          .insertContent({
            type: 'text',
            text: uploaded.fileName,
            marks: [{ type: 'link', attrs: { href: fullUrl } }]
          })
          .run()
      }
      const nextMd = editor.getMarkdown()
      options.onMarkdownInserted(nextMd, !options.isCompact.value)
      return true
    }

    const snippet = formatAttachmentMarkdown(uploaded.fileName, fullUrl, uploaded.isImage)
    const el = options.textareaRef.value
    const { value, cursor } = insertMarkdownAtCursor(
      el?.value || '',
      snippet,
      el?.selectionStart ?? null,
      el?.selectionEnd ?? null
    )
    options.onMarkdownInserted(value, !options.isCompact.value)
    await nextTick()
    options.autoResizeTextarea()
    if (options.textareaRef.value && options.sourceMode.value) {
      options.textareaRef.value.focus()
      options.textareaRef.value.setSelectionRange(cursor, cursor)
    }
    return true
  }

  async function uploadFiles(files: File[]) {
    if (options.effectiveReadonly.value || uploading.value || files.length === 0) return
    uploading.value = true
    uploadError.value = null
    try {
      for (const file of files) {
        const ok = await uploadSingleFile(file)
        if (!ok) break
      }
    } catch (err) {
      if (err instanceof AtlasApiError) {
        uploadError.value = extractApiErrorMessage(err.body, err.message)
      } else if (err instanceof Error) {
        uploadError.value = err.message
      } else {
        uploadError.value = '上传附件失败，请稍后重试。'
      }
    } finally {
      uploading.value = false
      pickingFile.value = false
    }
  }

  async function handleSourcePaste(event: ClipboardEvent) {
    if (options.effectiveReadonly.value) return
    const images = extractImageFilesFromDataTransfer(event.clipboardData)
    if (images.length === 0) return
    event.preventDefault()
    await uploadFiles(images)
  }

  async function handleSourceDrop(event: DragEvent) {
    if (options.effectiveReadonly.value) return
    const images = extractImageFilesFromDataTransfer(event.dataTransfer)
    if (images.length === 0) return
    event.preventDefault()
    await uploadFiles(images)
  }

  return {
    uploading,
    pickingFile,
    uploadError,
    triggerFilePicker,
    uploadFiles,
    handleSourcePaste,
    handleSourceDrop
  }
}
