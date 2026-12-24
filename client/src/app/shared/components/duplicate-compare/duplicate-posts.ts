import { type DuplicatePost, type DuplicatePostFile } from '@models';
import { formatPathForDisplay, getPixelCount } from '@shared/utils/utils';

type QualityPost = Pick<DuplicatePost, 'width' | 'height' | 'sizeBytes'>;

/** The post that is better than all the others, or null if there is no clear winner. */
export function getBestQualityPost<T extends QualityPost>(posts: readonly T[]): T | null {
  return posts.find(post => posts.every(other => other === post || describeQualityAdvantage(post, other) !== null)) ?? null;
}

/**
 * Why the post is likely better than the other, like "3× the pixels", or null if it isn't or a resolution is unknown.
 * At the same resolution the larger file wins, since it was probably compressed less.
 */
export function describeQualityAdvantage(post: QualityPost, other: QualityPost): string | null {
  const pixels = getPixelCount(post);
  const otherPixels = getPixelCount(other);
  if (pixels === 0 || otherPixels === 0) {
    return null;
  }

  return pixels === otherPixels
    ? describeIncrease(post.sizeBytes, other.sizeBytes, 'file size')
    : describeIncrease(pixels, otherPixels, 'pixels');
}

function describeIncrease(value: number, other: number, unit: 'pixels' | 'file size'): string | null {
  if (value <= other) {
    return null;
  }

  const ratio = value / other;
  if (ratio >= 2) {
    return `${Number(ratio.toFixed(1))}× the ${unit}`;
  }

  const percent = Math.max(1, Math.round((ratio - 1) * 100));
  return unit === 'pixels' ? `${percent}% more pixels` : `${percent}% larger file`;
}

export function areVariants(a: Pick<DuplicatePost, 'variantGroupId'>, b: Pick<DuplicatePost, 'variantGroupId'>): boolean {
  return a.variantGroupId !== null && a.variantGroupId === b.variantGroupId;
}

export function getPostFilePlacementLabel(file: DuplicatePostFile): string {
  const libraryName = file.libraryName || `Library #${file.libraryId}`;
  return `${libraryName} / ${formatPathForDisplay(file.relativePath)}`;
}
