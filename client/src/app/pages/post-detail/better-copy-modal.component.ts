import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter, finalize, switchMap, tap } from 'rxjs';

import { type BetterCopy, type DamebooruPostDto } from '@models';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { ConfirmService } from '@services/confirm.service';
import { ToastService } from '@services/toast.service';
import { type CompareItem, CompareModalComponent } from '@shared/components/compare-modal/compare-modal.component';
import { ButtonDirective } from '@shared/directives';
import { getAutoTagProviderLabel } from '@shared/utils/auto-tag-provider';
import { errorMessage } from '@shared/utils/http-error';
import { getFileFormat, getMediaType } from '@shared/utils/utils';

@Component({
  selector: 'app-better-copy-modal',
  standalone: true,
  imports: [CompareModalComponent, ButtonDirective],
  templateUrl: './better-copy-modal.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BetterCopyModalComponent {
  private readonly damebooru = inject(DamebooruService);
  private readonly confirmService = inject(ConfirmService);
  private readonly toast = inject(ToastService);
  private readonly destroyRef = inject(DestroyRef);

  readonly post = input.required<DamebooruPostDto>();
  readonly copy = input.required<BetterCopy>();

  readonly closed = output<void>();
  readonly replaced = output<DamebooruPostDto>();

  readonly replacing = signal(false);

  readonly providerLabel = computed(() => getAutoTagProviderLabel(this.copy().provider));
  private readonly isVideo = computed(() => getMediaType(this.post().contentType) === 'video');

  readonly currentItem = computed<CompareItem>(() => {
    const post = this.post();
    return {
      label: 'Current',
      name: 'Current file',
      contentUrl: this.damebooru.getPostContentUrl(post),
      isVideo: this.isVideo(),
      width: post.width,
      height: post.height,
      sizeBytes: post.sizeBytes,
      format: getFileFormat(post.relativePath, post.contentType),
    };
  });

  readonly copyItem = computed<CompareItem>(() => {
    const copy = this.copy();
    return {
      label: this.providerLabel(),
      name: `${this.providerLabel()} copy`,
      contentUrl: this.damebooru.getBetterCopyContentUrl(this.post().id, copy.provider),
      isVideo: this.isVideo(),
      width: copy.width,
      height: copy.height,
      sizeBytes: copy.sizeBytes,
    };
  });

  replace(): void {
    const post = this.post();
    const provider = this.copy().provider;
    const label = this.providerLabel();
    this.confirmService
      .confirm({
        title: `Replace with the ${label} copy?`,
        message: `The post's files are overwritten with the ${label} file and renamed after the ${label} post. Tags and other post data stay.`,
        confirmText: 'Replace',
        variant: 'danger',
      })
      .pipe(
        filter(Boolean),
        tap(() => this.replacing.set(true)),
        switchMap(() => this.damebooru.replaceWithBetterCopy(post.id, provider)),
        finalize(() => this.replacing.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: updatedPost => {
          this.toast.success(`Replaced with the ${label} copy`);
          this.replaced.emit(updatedPost);
        },
        error: error => this.toast.error(errorMessage('Failed to replace the file', error)),
      });
  }
}
