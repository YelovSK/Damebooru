import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { Subject, firstValueFrom } from 'rxjs';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { ToastService } from '@services/toast.service';
import { type MergeRequest } from '@shared/components/duplicate-compare/duplicate-compare-overlay.component';
import { errorMessage } from '@shared/utils/http-error';
import { getFileNameFromPath } from '@shared/utils/utils';

const UNDO_WINDOW_MS = 10_000;

interface PendingMerge {
  request: MergeRequest;
  message: string;
  /** When it gets saved, in epoch milliseconds. */
  endsAt: number;
  timer: ReturnType<typeof setTimeout>;
}

/**
 * Holds a merge back for a moment so it can be undone, since the server deletes files permanently.
 * Only the latest merge waits. Closing the app drops it, and the posts stay in review.
 */
@Injectable({
  providedIn: 'root'
})
export class PendingMergeService {
  private readonly damebooru = inject(DamebooruService);
  private readonly toast = inject(ToastService);

  private readonly waiting = signal<PendingMerge | null>(null);
  private readonly unsavedCount = signal(0);
  private readonly removedIds = signal<ReadonlySet<number>>(new Set());
  private saving = Promise.resolve();

  readonly pending = this.waiting.asReadonly();
  /** Set while a page shows the pending merge itself. Otherwise a toast offers the undo. */
  readonly shownOnPage = signal(false);
  readonly hasUnsaved = computed(() => this.unsavedCount() > 0);
  /** Posts to hide, because they are merged away or about to be. */
  readonly removedPostIds = this.removedIds.asReadonly();

  readonly saved = new Subject<MergeRequest>();
  readonly undone = new Subject<MergeRequest>();

  constructor() {
    effect(onCleanup => {
      const pending = this.waiting();
      if (pending && !this.shownOnPage()) {
        const toastId = untracked(() => this.toast.countdown(pending.message, pending.endsAt, { label: 'Undo', run: () => this.undo() }));
        onCleanup(() => this.toast.remove(toastId));
      }
    });
  }

  schedule(request: MergeRequest): void {
    void this.flush();

    const { removed, deleteFiles } = request;
    const removedNames = removed.map(post => `"${getFileNameFromPath(post.relativePath)}"`).join(', ');
    this.unsavedCount.update(count => count + 1);
    this.removedIds.update(ids => new Set([...ids, ...removed.map(post => post.id)]));
    this.waiting.set({
      request,
      message: `${deleteFiles ? 'Deleting' : 'Excluding'} ${removedNames}`,
      endsAt: Date.now() + UNDO_WINDOW_MS,
      timer: setTimeout(() => void this.flush(), UNDO_WINDOW_MS),
    });
  }

  undo(): void {
    const request = this.takePending();
    if (request) {
      this.unsavedCount.update(count => count - 1);
      this.showRemoved(request);
      this.undone.next(request);
    }
  }

  /** Saves the waiting merge now. Resolves once every merge has been saved or has failed. */
  flush(): Promise<void> {
    const request = this.takePending();
    if (request) {
      this.saving = this.saving.then(() => this.save(request));
    }
    return this.saving;
  }

  private takePending(): MergeRequest | null {
    const pending = this.waiting();
    if (!pending) {
      return null;
    }

    clearTimeout(pending.timer);
    this.waiting.set(null);
    return pending.request;
  }

  private async save(request: MergeRequest): Promise<void> {
    const { keeper, removed, deleteFiles } = request;
    try {
      await firstValueFrom(this.damebooru.mergeDuplicates(keeper.id, removed.map(post => post.id), deleteFiles));
      this.saved.next(request);
    } catch (error) {
      this.showRemoved(request);
      this.toast.error(errorMessage('Failed to merge the posts', error));
    } finally {
      this.unsavedCount.update(count => count - 1);
    }
  }

  private showRemoved({ removed }: MergeRequest): void {
    this.removedIds.update(ids => new Set([...ids].filter(id => !removed.some(post => post.id === id))));
  }
}
