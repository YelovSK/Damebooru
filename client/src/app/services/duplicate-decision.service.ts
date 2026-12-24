import { Injectable, inject } from '@angular/core';
import { type Observable, defer, filter, map, switchMap } from 'rxjs';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { ConfirmService } from '@services/confirm.service';
import { PendingMergeService } from '@services/pending-merge.service';
import { type DuplicateComparePost } from '@shared/components/duplicate-compare/duplicate-compare-overlay.component';
import { getPostFilePlacementLabel } from '@shared/components/duplicate-compare/duplicate-posts';
import { getFileNameFromPath } from '@shared/utils/utils';

/** What the user decided about some look-alike posts, ready to be saved. */
export interface DuplicateDecision {
  save: Observable<void>;
  successMessage: string;
  failureMessage: string;
  postIds: number[];
  removedPostIds: number[];
  /** Puts the posts back in the review queue. Missing if the decision can't be taken back. */
  undo?: Observable<void>;
}

/** Builds the decisions. The ones that remove posts ask first and emit nothing if the user cancels. */
@Injectable({
  providedIn: 'root'
})
export class DuplicateDecisionService {
  private readonly damebooru = inject(DamebooruService);
  private readonly confirmService = inject(ConfirmService);
  private readonly pendingMerge = inject(PendingMergeService);

  merge(keeper: DuplicateComparePost, removed: DuplicateComparePost[]): Observable<DuplicateDecision> {
    const removedIds = removed.map(post => post.id);
    const others = removed.length === 1 ? 'Other' : 'Others';
    return this.confirmService.choose({
      title: 'Keep One',
      message: [
        `Keep "${getFileNameFromPath(keeper.relativePath)}" and move the tags, sources, rating and favorite of the ${others.toLowerCase()} to it?`,
        '',
        'What should happen to these files? Excluded files stay on disk, but will not be imported again.',
        ...listFiles(removed),
      ].join('\n'),
    }, [
      { value: 'exclude', text: `Exclude ${others}`, variant: 'warning' },
      { value: 'delete', text: `Delete ${others}`, variant: 'danger' },
    ]).pipe(
      filter(choice => choice !== null),
      map(choice => ({
        save: this.afterPendingMerge(this.damebooru.mergeDuplicates(keeper.id, removedIds, choice === 'delete')),
        successMessage: `Kept one post and ${choice === 'delete' ? 'deleted' : 'excluded'} ${removed.length}.`,
        failureMessage: 'Failed to merge the posts.',
        postIds: [keeper.id, ...removedIds],
        removedPostIds: removedIds,
      })),
    );
  }

  exclude(post: DuplicateComparePost): Observable<DuplicateDecision> {
    const one = post.files.length === 1;
    return this.confirm({
      title: 'Exclude Post',
      message: [
        `Exclude "${getFileNameFromPath(post.relativePath)}" from the booru?`,
        '',
        `The physical ${one ? 'file will remain' : 'files will remain'} on disk, but ${one ? 'it' : 'they'} will not be imported again:`,
        ...listFiles([post]),
      ].join('\n'),
      confirmText: 'Exclude',
      variant: 'warning',
    }, {
      save: this.afterPendingMerge(this.damebooru.excludeDuplicatePost(post.id)),
      successMessage: 'Post excluded.',
      failureMessage: 'Failed to exclude the post.',
      postIds: [post.id],
      removedPostIds: [post.id],
    });
  }

  delete(post: DuplicateComparePost): Observable<DuplicateDecision> {
    return this.confirm({
      title: 'Delete Post and Files',
      message: [
        `Delete "${getFileNameFromPath(post.relativePath)}" from disk and remove it from the booru?`,
        '',
        `This will permanently delete ${post.files.length} file${post.files.length === 1 ? '' : 's'} attached to this post:`,
        ...listFiles([post]),
      ].join('\n'),
      confirmText: 'Delete',
      variant: 'danger',
    }, {
      save: this.afterPendingMerge(this.damebooru.deleteDuplicatePost(post.id)),
      successMessage: 'Post and files deleted.',
      failureMessage: 'Failed to delete the post.',
      postIds: [post.id],
      removedPostIds: [post.id],
    });
  }

  markVariants(posts: DuplicateComparePost[]): DuplicateDecision {
    const postIds = posts.map(post => post.id);
    // Taking the new posts back out restores an existing group. Two groups that were joined can't be told apart anymore.
    const newIds = posts.filter(post => post.variantGroupId === null).map(post => post.id);
    const joinsGroups = new Set(posts.map(post => post.variantGroupId).filter(id => id !== null)).size > 1;
    return {
      save: this.afterPendingMerge(this.damebooru.markVariants(postIds)),
      successMessage: 'Marked as variants.',
      failureMessage: 'Failed to mark the posts as variants.',
      postIds,
      removedPostIds: [],
      undo: joinsGroups || newIds.length === 0 ? undefined : this.damebooru.returnVariantsToReview(newIds),
    };
  }

  markNotRelated(posts: DuplicateComparePost[], otherPosts: DuplicateComparePost[]): DuplicateDecision {
    const ids = posts.map(post => post.id);
    const otherIds = otherPosts.map(post => post.id);
    return {
      save: this.afterPendingMerge(this.damebooru.markNotRelated(ids, otherIds)),
      successMessage: 'Marked as not related.',
      failureMessage: 'Failed to mark the posts as not related.',
      postIds: [...ids, ...otherIds],
      removedPostIds: [],
      undo: this.damebooru.returnNotRelatedToReview(ids, otherIds),
    };
  }

  /** Decisions can build on each other, so they are saved in the order they were made. */
  private afterPendingMerge(save: Observable<void>): Observable<void> {
    return defer(() => this.pendingMerge.flush()).pipe(switchMap(() => save));
  }

  private confirm(options: Parameters<ConfirmService['confirm']>[0], decision: DuplicateDecision): Observable<DuplicateDecision> {
    return this.confirmService.confirm(options).pipe(
      filter(confirmed => confirmed),
      map(() => decision),
    );
  }
}

function listFiles(posts: DuplicateComparePost[]): string[] {
  return posts.flatMap(post => post.files).map(file => `- ${getPostFilePlacementLabel(file)}`);
}
