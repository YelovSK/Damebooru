import { DOCUMENT } from '@angular/common';
import { Injectable, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { SwUpdate } from '@angular/service-worker';
import { filter, fromEvent, startWith } from 'rxjs';

import { PendingMergeService } from '@services/pending-merge.service';
import { ToastService } from '@services/toast.service';

/**
 * Offers a reload when a new version of the app is ready. The service worker only looks for one some time after
 * a page load, and an installed app can stay open in the background for days without loading a page.
 */
@Injectable({
  providedIn: 'root'
})
export class AppUpdateService {
  private readonly document = inject(DOCUMENT);
  private readonly updates = inject(SwUpdate);
  private readonly pendingMerge = inject(PendingMergeService);
  private readonly toast = inject(ToastService);
  private toastId: number | null = null;

  constructor() {
    if (!this.updates.isEnabled) {
      return;
    }

    this.updates.versionUpdates
      .pipe(filter(event => event.type === 'VERSION_READY'), takeUntilDestroyed())
      .subscribe(() => this.offerReload());

    fromEvent(this.document, 'visibilitychange')
      .pipe(startWith(null), filter(() => this.document.visibilityState === 'visible'), takeUntilDestroyed())
      .subscribe(() => void this.updates.checkForUpdate());
  }

  private offerReload(): void {
    if (this.toastId !== null) {
      this.toast.remove(this.toastId);
    }
    this.toastId = this.toast.info('A new version is ready', 0, { label: 'Reload', run: () => void this.reload() });
  }

  private async reload(): Promise<void> {
    await this.pendingMerge.flush();
    this.document.location.reload();
  }
}
