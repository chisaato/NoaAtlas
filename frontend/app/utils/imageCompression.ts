const BACKEND_IMAGE_MIMES = new Set([
  'image/png',
  'image/jpeg',
  'image/webp',
  'image/gif'
])

const DEFAULT_MAX_DIMENSION = 2048
const SKIP_REENCODE_MAX_BYTES = 350 * 1024
const BACKEND_SAFE_MAX_BYTES = 9.5 * 1024 * 1024

export interface ImageCompressionOptions {
  maxDimension?: number
  maxBytes?: number
}

export function replaceFileExtension(fileName: string, newExt: string): string {
  const cleanExt = newExt.startsWith('.') ? newExt : `.${newExt}`
  const idx = fileName.lastIndexOf('.')
  if (idx <= 0) return `${fileName}${cleanExt}`
  return `${fileName.slice(0, idx)}${cleanExt}`
}

export function isBackendSupportedImageMime(mime: string): boolean {
  return BACKEND_IMAGE_MIMES.has(mime.trim().toLowerCase())
}

export function computeScaledDimensions(
  width: number,
  height: number,
  maxDimension: number
): { width: number; height: number; scaled: boolean } {
  const maxSide = Math.max(width, height)
  if (!Number.isFinite(maxSide) || maxSide <= maxDimension) {
    return { width, height, scaled: false }
  }
  const ratio = maxDimension / maxSide
  return {
    width: Math.max(1, Math.round(width * ratio)),
    height: Math.max(1, Math.round(height * ratio)),
    scaled: true
  }
}

interface DecodedImage {
  source: CanvasImageSource
  width: number
  height: number
  cleanup: () => void
}

async function decodeImage(file: File): Promise<DecodedImage> {
  if (typeof createImageBitmap === 'function') {
    const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' })
    return {
      source: bitmap,
      width: bitmap.width,
      height: bitmap.height,
      cleanup: () => bitmap.close()
    }
  }

  return await new Promise<DecodedImage>((resolve, reject) => {
    const objectUrl = URL.createObjectURL(file)
    const img = new Image()
    img.onload = () => {
      resolve({
        source: img,
        width: img.naturalWidth || img.width,
        height: img.naturalHeight || img.height,
        cleanup: () => URL.revokeObjectURL(objectUrl)
      })
    }
    img.onerror = () => {
      URL.revokeObjectURL(objectUrl)
      reject(new Error('无法解码图片'))
    }
    img.src = objectUrl
  })
}

async function encodeCanvas(
  source: CanvasImageSource,
  width: number,
  height: number,
  mimeType: string,
  quality?: number
): Promise<Blob | null> {
  if (typeof OffscreenCanvas === 'function') {
    const canvas = new OffscreenCanvas(width, height)
    const ctx = canvas.getContext('2d')
    if (!ctx) return null
    ctx.drawImage(source, 0, 0, width, height)
    return await canvas.convertToBlob({ type: mimeType, quality })
  }

  if (typeof document === 'undefined') return null
  const canvas = document.createElement('canvas')
  canvas.width = width
  canvas.height = height
  const ctx = canvas.getContext('2d')
  if (!ctx) return null
  ctx.drawImage(source, 0, 0, width, height)
  return await new Promise<Blob | null>((resolve) => {
    canvas.toBlob(blob => resolve(blob), mimeType, quality)
  })
}

function extensionForMime(mime: string): string {
  if (mime === 'image/webp') return '.webp'
  if (mime === 'image/png') return '.png'
  return '.jpg'
}

/**
 * 上传前客户端图片预处理：方向校正、长边降采样、PNG->WebP 与 HEIC/BMP/AVIF->JPEG 转码。
 * 保留 GIF 动图原样；解码或编码失败时安全回退原文件。
 */
export async function prepareImageForUpload(
  file: File,
  options: ImageCompressionOptions = {}
): Promise<File> {
  const rawMime = (file.type || '').trim().toLowerCase()
  const isImage = rawMime.startsWith('image/') || /\.(heic|heif|png|jpe?g|webp|bmp|avif|gif)$/i.test(file.name)
  if (!isImage || rawMime === 'image/gif' || /\.gif$/i.test(file.name)) {
    return file
  }
  if (typeof window === 'undefined') {
    return file
  }

  const maxDimension = options.maxDimension ?? DEFAULT_MAX_DIMENSION
  const maxBytes = options.maxBytes ?? BACKEND_SAFE_MAX_BYTES
  const alreadySupported = isBackendSupportedImageMime(rawMime)

  let decoded: DecodedImage | null = null
  try {
    decoded = await decodeImage(file)
    const target = computeScaledDimensions(decoded.width, decoded.height, maxDimension)
    if (alreadySupported && !target.scaled && file.size <= SKIP_REENCODE_MAX_BYTES) {
      return file
    }

    const prefersWebp = rawMime === 'image/png' || /\.png$/i.test(file.name)
    let targetMime = prefersWebp ? 'image/webp' : 'image/jpeg'
    let quality = prefersWebp ? 0.85 : 0.82
    let blob = await encodeCanvas(decoded.source, target.width, target.height, targetMime, quality)

    if (prefersWebp && blob && blob.type !== 'image/webp') {
      targetMime = 'image/png'
      blob = await encodeCanvas(decoded.source, target.width, target.height, 'image/png')
    }
    if (!blob) return file

    // 若仍超过安全上限，二次降采样并压低质量
    if (blob.size > maxBytes) {
      const retryDim = computeScaledDimensions(decoded.width, decoded.height, Math.round(maxDimension * 0.7))
      const retryMime = targetMime === 'image/png' ? 'image/jpeg' : targetMime
      const retryBlob = await encodeCanvas(decoded.source, retryDim.width, retryDim.height, retryMime, 0.72)
      if (retryBlob && retryBlob.size < blob.size) {
        blob = retryBlob
        targetMime = retryMime
      }
    }

    if (alreadySupported && !target.scaled && blob.size >= file.size && file.size <= maxBytes) {
      return file
    }

    const nextName = rawMime === targetMime
      ? file.name
      : replaceFileExtension(file.name, extensionForMime(targetMime))
    return new File([blob], nextName, { type: targetMime, lastModified: file.lastModified })
  } catch {
    return file
  } finally {
    decoded?.cleanup()
  }
}
