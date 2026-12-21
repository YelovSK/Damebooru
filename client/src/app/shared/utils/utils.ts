export function escapeTagName(tagName: string): string {
    return tagName.replace(/:/g, '\\:');
}

export function formatBytes(bytes: number, decimals = 1): string {
    if (!Number.isFinite(bytes) || bytes <= 0) {
        return '0 B';
    }

    const units = ['B', 'KB', 'MB', 'GB', 'TB', 'PB'];
    const unitIndex = Math.min(
        Math.floor(Math.log(bytes) / Math.log(1024)),
        units.length - 1,
    );
    const value = bytes / Math.pow(1024, unitIndex);

    if (unitIndex === 0) {
        return `${Math.round(value)} ${units[unitIndex]}`;
    }

    return `${value.toFixed(decimals)} ${units[unitIndex]}`;
}

export function getFileNameFromPath(path: string): string {
    return path.split(/[/\\]/).pop() || path;
}

/** Pixel count for comparing quality; unknown dimensions count as 0 so they rank last. */
export function getPixelCount(item: { width: number | null; height: number | null }): number {
    return (item.width ?? 0) * (item.height ?? 0);
}

/** A short format label like "JPG" or "JXL": the file extension, falling back to the MIME subtype. */
export function getFileFormat(path: string, contentType?: string | null): string {
    const extension = /\.([a-z0-9]+)$/i.exec(path)?.[1];
    return (extension ?? contentType?.split('/')[1] ?? '').toUpperCase();
}

export function formatPathForDisplay(path: string): string {
    return path
        .split(/[/\\]/)
        .filter(segment => segment.length > 0)
        .join(' / ');
}

export function areArraysEqual<T>(
    left: readonly T[],
    right: readonly T[],
    compare: (a: T, b: T) => boolean = Object.is,
): boolean {
    if (left === right) return true;
    if (left.length !== right.length) return false;

    for (let i = 0; i < left.length; i++) {
        if (!compare(left[i], right[i])) {
            return false;
        }
    }

    return true;
}

export function areSetsEqual<T>(left: ReadonlySet<T>, right: ReadonlySet<T>): boolean {
    if (left === right) return true;
    if (left.size !== right.size) return false;

    for (const value of left) {
        if (!right.has(value)) {
            return false;
        }
    }

    return true;
}

/** Generate a unique ID, with fallback for non-secure contexts (HTTP) */
export function generateId(): string {
    if (typeof crypto !== 'undefined' && crypto.randomUUID) {
        return crypto.randomUUID();
    }
    // Fallback for HTTP contexts
    return 'id-' + Math.random().toString(36).substring(2, 11) + Date.now().toString(36);
}

export function getMediaType(contentType: string): 'image' | 'animation' | 'video' {
  if (contentType.startsWith('video/')) {
      return 'video';
  }

  if (contentType === 'image/gif') {
      return 'animation';
  }

  return 'image';
}

/** Error handler for images: shows a "No image" placeholder instead of the broken image. */
export function showMissingImage(event: Event): void {
  (event.target as HTMLImageElement).src = 'data:image/svg+xml,<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><rect fill="%23374151" width="100" height="100"/><text x="50" y="55" text-anchor="middle" fill="%239CA3AF" font-size="12">No image</text></svg>';
}
