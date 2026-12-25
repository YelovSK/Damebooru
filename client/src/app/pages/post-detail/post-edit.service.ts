import { Injectable, inject } from '@angular/core';
import { type Observable, Subject, firstValueFrom, map, switchMap } from 'rxjs';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { PendingMergeService } from '@services/pending-merge.service';
import { ToastService } from '@services/toast.service';
import { type DamebooruPostDto, type DamebooruTagDto, type PostRating, PostRatingSource, PostTagSource } from '@models';
import { errorMessage } from '@shared/utils/http-error';

/** Saves each edit right away, one after another. Edits that lose something offer an undo. */
@Injectable()
export class PostEditService {
  private readonly damebooru = inject(DamebooruService);
  private readonly pendingMerge = inject(PendingMergeService);
  private readonly toast = inject(ToastService);

  private lastSave: Promise<unknown> = Promise.resolve();

  /** The post as it is after an edit. */
  readonly saved = new Subject<DamebooruPostDto>();

  addTag(postId: number, name: string): Promise<boolean> {
    return this.save(postId, 'Failed to add the tag', this.damebooru.addPostTag(postId, name));
  }

  async removeTag(postId: number, tag: DamebooruTagDto): Promise<void> {
    if (await this.save(postId, 'Failed to remove the tag', this.damebooru.removePostTag(postId, tag.name))) {
      const sources = tag.sources.filter(source => source !== PostTagSource.Implication);
      this.offerUndo(`Removed "${tag.name}"`, () =>
        this.save(postId, 'Failed to restore the tag', this.damebooru.addPostTag(postId, tag.name, sources)));
    }
  }

  async setRating(post: DamebooruPostDto, rating: PostRating | null, label: string): Promise<void> {
    if (await this.save(post.id, 'Failed to change the rating', this.damebooru.setPostRating(post.id, rating))) {
      this.offerUndo(`Rating changed to ${label}`, () =>
        this.save(post.id, 'Failed to restore the rating', this.damebooru.setPostRating(
          post.id, post.rating ?? null, post.ratingSource ?? PostRatingSource.Manual)));
    }
  }

  addSources(postId: number, urls: string[]): Promise<boolean> {
    return this.save(postId, 'Failed to add the source', this.changeSources(postId, current => [...current, ...urls]));
  }

  async removeSources(postId: number, urls: string[], label: string): Promise<void> {
    let previous: string[] = [];
    const removal = this.changeSources(postId, current => {
      previous = current;
      return current.filter(url => !urls.includes(url));
    });

    if (await this.save(postId, 'Failed to remove the source', removal)) {
      // Keeps the old order as well as anything added or removed since.
      this.offerUndo(`Removed ${label}`, () =>
        this.save(postId, 'Failed to restore the source', this.changeSources(postId, current => [
          ...previous.filter(url => urls.includes(url) || current.includes(url)),
          ...current.filter(url => !previous.includes(url)),
        ])));
    }
  }

  /** The server only takes the whole list, so it has to start from the current one. */
  private changeSources(postId: number, change: (current: string[]) => string[]): Observable<void> {
    return this.damebooru.getPost(postId).pipe(
      map(post => change(post.sources)),
      switchMap(sources => this.damebooru.setPostSources(postId, sources)),
    );
  }

  private save(postId: number, failure: string, change: Observable<void>): Promise<boolean> {
    const result = this.lastSave.then(async () => {
      try {
        // A waiting merge would bring back what this edit removes.
        await this.pendingMerge.flush();
        this.saved.next(await firstValueFrom(change.pipe(switchMap(() => this.damebooru.getPost(postId)))));
        return true;
      } catch (error) {
        this.toast.error(errorMessage(failure, error));
        return false;
      }
    });
    this.lastSave = result;
    return result;
  }

  private offerUndo(message: string, undo: () => Promise<boolean>): void {
    this.toast.success(message, undefined, { label: 'Undo', run: () => void undo() });
  }
}
