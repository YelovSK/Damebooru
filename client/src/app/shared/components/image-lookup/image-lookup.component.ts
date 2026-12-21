import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type Observable, type Subscription, catchError, defer, finalize, switchMap, throwError } from 'rxjs';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { ToastService } from '@services/toast.service';
import { type DuplicateLookupMatch, type DuplicateLookupResponse } from '@models';
import { ButtonDirective } from '@shared/directives';
import { FileDropZoneComponent } from '@shared/components/file-drop-zone/file-drop-zone.component';
import { DimensionsPipe } from '@shared/pipes/dimensions.pipe';
import { DisplayPathPipe } from '@shared/pipes/display-path.pipe';
import { FileSizePipe } from '@shared/pipes/file-size.pipe';
import { showMissingImage } from '@shared/utils/utils';
import { computeLookupContentHash } from './lookup-hash';

/** Finds posts matching a file that may or may not be in the library. */
@Component({
  selector: 'app-image-lookup',
  standalone: true,
  imports: [NgTemplateOutlet, RouterLink, ButtonDirective, FileDropZoneComponent, DimensionsPipe, DisplayPathPipe, FileSizePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './image-lookup.component.html',
})
export class ImageLookupComponent {
  private readonly damebooru = inject(DamebooruService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly toast = inject(ToastService);

  readonly selectedFile = signal<File | null>(null);
  readonly previewUrl = signal<string | null>(null);
  readonly result = signal<DuplicateLookupResponse | null>(null);
  readonly error = signal<string | null>(null);
  readonly loading = signal(false);
  readonly loadingText = signal('Finding Matches...');
  readonly exactMatches = computed(() => this.result()?.exactMatches ?? []);
  readonly similarMatches = computed(() => this.result()?.perceptualMatches ?? []);
  readonly onImageError = showMissingImage;

  private subscription?: Subscription;

  constructor() {
    this.destroyRef.onDestroy(() => this.revokePreviewUrl());
  }

  setFile(file: File | null) {
    this.result.set(null);
    this.error.set(null);
    this.selectedFile.set(file);
    this.revokePreviewUrl();

    if (file && isImageFile(file)) {
      this.previewUrl.set(URL.createObjectURL(file));
    }

    this.runLookup();
  }

  runLookup() {
    this.subscription?.unsubscribe();
    const file = this.selectedFile();
    if (!file) {
      return;
    }

    this.loading.set(true);
    this.error.set(null);
    this.loadingText.set(isImageFile(file) ? 'Finding Matches...' : 'Hashing File...');
    this.subscription = this.createRequest(file)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: result => this.result.set(result),
        error: (error: unknown) => {
          this.result.set(null);
          if (error instanceof LookupHashError) {
            this.error.set('Could not hash this file in the browser.');
            this.toast.error('Failed to hash file locally.');
            return;
          }

          this.error.set('Lookup failed. Please try a different file or check the server logs.');
          this.toast.error('Failed to look up similar posts.');
        }
      });
  }

  trackMatch(_: number, match: DuplicateLookupMatch) {
    return `${match.id}:${match.similarityPercent ?? 'exact'}`;
  }

  getThumbnailUrl(match: DuplicateLookupMatch): string {
    return this.damebooru.getThumbnailUrl(match.contentHash);
  }

  private revokePreviewUrl() {
    const currentUrl = this.previewUrl();
    if (currentUrl) {
      URL.revokeObjectURL(currentUrl);
      this.previewUrl.set(null);
    }
  }

  private createRequest(file: File): Observable<DuplicateLookupResponse> {
    if (isImageFile(file)) {
      return this.damebooru.lookupDuplicates(file);
    }

    return defer(() => computeLookupContentHash(file)).pipe(
      catchError(() => throwError(() => new LookupHashError())),
      switchMap(contentHash => {
        this.loadingText.set('Finding Exact Matches...');
        return this.damebooru.lookupDuplicatesByHash({
          fileName: file.name,
          contentType: file.type || 'application/octet-stream',
          sizeBytes: file.size,
          contentHash,
        });
      }),
    );
  }
}

class LookupHashError extends Error {}

function isImageFile(file: File): boolean {
  return file.type.startsWith('image/')
    || /\.(jpg|jpeg|png|gif|bmp|tga|webp|jxl)$/i.test(file.name);
}
