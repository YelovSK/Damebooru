import { type DuplicatePost, type DuplicatePostFile } from '@models';
import { formatPathForDisplay, getPixelCount } from '@shared/utils/utils';

type QualityPost = Pick<DuplicatePost, 'id' | 'width' | 'height' | 'sizeBytes' | 'fileModifiedDate'>;

/** The post worth keeping: most pixels, then the largest and newest file. */
export function getBestQualityPost<T extends QualityPost>(posts: readonly T[]): T {
  return posts.reduce((best, post) => compareQuality(post, best) > 0 ? post : best);
}

export function areVariants(a: Pick<DuplicatePost, 'variantGroupId'>, b: Pick<DuplicatePost, 'variantGroupId'>): boolean {
  return a.variantGroupId !== null && a.variantGroupId === b.variantGroupId;
}

export function getPostFilePlacementLabel(file: DuplicatePostFile): string {
  const libraryName = file.libraryName || `Library #${file.libraryId}`;
  return `${libraryName} / ${formatPathForDisplay(file.relativePath)}`;
}

function compareQuality(a: QualityPost, b: QualityPost): number {
  return getPixelCount(a) - getPixelCount(b)
    || a.sizeBytes - b.sizeBytes
    || Date.parse(a.fileModifiedDate) - Date.parse(b.fileModifiedDate)
    || a.id - b.id;
}
