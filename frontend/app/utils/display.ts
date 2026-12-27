export function getDisplayInitial(text: string | null | undefined, fallback = 'NA'): string {
  const trimmed = text?.trim()
  if (!trimmed) return fallback
  return Array.from(trimmed)[0]!.toUpperCase()
}
