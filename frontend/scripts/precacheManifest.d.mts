export interface PrecacheManifest {
  version: string
  generatedAt: string
  urls: string[]
}

export function isEligiblePrecachePath(urlPath: string): boolean
export function buildPrecacheManifest(publicDir: string, now?: Date): PrecacheManifest
export function writePrecacheManifest(publicDir: string): PrecacheManifest
