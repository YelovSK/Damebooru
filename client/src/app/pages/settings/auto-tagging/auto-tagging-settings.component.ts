import { ChangeDetectionStrategy, Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type Subscription } from 'rxjs';
import { finalize } from 'rxjs/operators';

import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { type AiTaggingSettings, type AutoTagDiscoverySettings } from '@services/api/damebooru/models';
import { FileDropZoneComponent } from '@shared/components/file-drop-zone/file-drop-zone.component';
import { FormCheckboxComponent } from '@shared/components/form-checkbox/form-checkbox.component';
import { FormNumberInputComponent } from '@shared/components/form-number-input/form-number-input.component';
import { ButtonDirective } from '@shared/directives';
import { errorMessage } from '@shared/utils/http-error';

type AutoTagDiscoverySettingKey = keyof AutoTagDiscoverySettings;

@Component({
  selector: 'app-auto-tagging-settings',
  standalone: true,
  imports: [CommonModule, FormsModule, FileDropZoneComponent, FormCheckboxComponent, FormNumberInputComponent, ButtonDirective],
  templateUrl: './auto-tagging-settings.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AutoTaggingSettingsComponent {
  private readonly damebooru = inject(DamebooruService);
  private readonly destroyRef = inject(DestroyRef);

  readonly settings = signal<AutoTagDiscoverySettings | null>(null);
  readonly aiSettings = signal<AiTaggingSettings | null>(null);
  readonly aiDraft = signal<AiTaggingSettings | null>(null);
  readonly isLoading = signal(true);
  readonly isAiLoading = signal(true);
  readonly isSaving = signal(false);
  readonly isAiSaving = signal(false);
  readonly error = signal<string | null>(null);
  readonly aiError = signal<string | null>(null);

  readonly privacyPreviewFile = signal<File | null>(null);
  readonly privacyOriginalUrl = signal<string | null>(null);
  readonly privacyResultUrl = signal<string | null>(null);
  readonly privacyPreviewLoading = signal(false);
  readonly privacyPreviewError = signal<string | null>(null);
  private privacyPreviewSubscription?: Subscription;

  readonly hasAiChanges = computed(() => {
    const settings = this.aiSettings();
    const draft = this.aiDraft();
    return !!settings
      && !!draft
      && (settings.suggestionThreshold !== draft.suggestionThreshold
        || settings.applyThreshold !== draft.applyThreshold);
  });

  constructor() {
    this.destroyRef.onDestroy(() => this.revokePrivacyPreviewUrls());
    this.loadSettings();
    this.loadAiSettings();
  }

  updateProvider(key: AutoTagDiscoverySettingKey, value: boolean): void {
    const current = this.settings();
    if (!current) {
      return;
    }

    const updated = { ...current, [key]: value };
    this.settings.set(updated);
    this.isSaving.set(true);
    this.error.set(null);

    this.damebooru.updateAutoTagDiscoverySettings(updated).subscribe({
      next: saved => {
        this.settings.set(saved);
        this.isSaving.set(false);
      },
      error: err => {
        this.settings.set(current);
        this.error.set(errorMessage('Failed to update auto-tagging settings', err));
        this.isSaving.set(false);
      },
    });
  }

  updateAiSuggestionThreshold(value: number | null): void {
    this.updateAiDraft({
      suggestionThreshold: this.normalizeThreshold(value, 0.492),
    });
  }

  updateAiApplyThreshold(value: number | null): void {
    this.updateAiDraft({
      applyThreshold: this.normalizeThreshold(value, 0.7),
    });
  }

  saveAiSettings(): void {
    const draft = this.aiDraft();
    if (!draft || this.isAiSaving()) {
      return;
    }

    this.isAiSaving.set(true);
    this.aiError.set(null);

    this.damebooru.updateAiTaggingSettings(draft).subscribe({
      next: saved => {
        this.aiSettings.set(saved);
        this.aiDraft.set(saved);
        this.isAiSaving.set(false);
      },
      error: err => {
        this.aiError.set(errorMessage('Failed to update AI tagging settings', err));
        this.isAiSaving.set(false);
      },
    });
  }

  previewPrivacyFile(file: File): void {
    this.privacyPreviewSubscription?.unsubscribe();
    this.revokePrivacyPreviewUrls();

    this.privacyPreviewFile.set(file);
    this.privacyOriginalUrl.set(URL.createObjectURL(file));
    this.privacyPreviewError.set(null);
    this.privacyPreviewLoading.set(true);

    this.privacyPreviewSubscription = this.damebooru.previewSauceNaoPrivacyImage(file)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.privacyPreviewLoading.set(false)),
      )
      .subscribe({
        next: blob => {
          this.privacyResultUrl.set(URL.createObjectURL(blob));
        },
        error: (err: unknown) => {
          this.setPrivacyPreviewError(err);
        },
      });
  }

  clearPrivacyPreview(): void {
    this.privacyPreviewSubscription?.unsubscribe();
    this.privacyPreviewFile.set(null);
    this.privacyPreviewLoading.set(false);
    this.privacyPreviewError.set(null);
    this.revokePrivacyPreviewUrls();
  }

  private setPrivacyPreviewError(err: unknown): void {
    const fallback = 'Failed to generate privacy preview';
    if (err instanceof HttpErrorResponse && err.error instanceof Blob) {
      void err.error.text().then(text => {
        const reason = text.trim();
        this.privacyPreviewError.set(reason && !reason.startsWith('<') ? `${fallback}: ${reason}` : fallback);
      });
      return;
    }

    this.privacyPreviewError.set(errorMessage(fallback, err));
  }

  private revokePrivacyPreviewUrls(): void {
    const originalUrl = this.privacyOriginalUrl();
    if (originalUrl) {
      URL.revokeObjectURL(originalUrl);
      this.privacyOriginalUrl.set(null);
    }

    const resultUrl = this.privacyResultUrl();
    if (resultUrl) {
      URL.revokeObjectURL(resultUrl);
      this.privacyResultUrl.set(null);
    }
  }

  private loadSettings(): void {
    this.isLoading.set(true);
    this.error.set(null);

    this.damebooru.getAutoTagDiscoverySettings().subscribe({
      next: settings => {
        this.settings.set(settings);
        this.isLoading.set(false);
      },
      error: err => {
        this.error.set(errorMessage('Failed to load auto-tagging settings', err));
        this.isLoading.set(false);
      },
    });
  }

  private loadAiSettings(): void {
    this.isAiLoading.set(true);
    this.aiError.set(null);

    this.damebooru.getAiTaggingSettings().subscribe({
      next: settings => {
        this.aiSettings.set(settings);
        this.aiDraft.set(settings);
        this.isAiLoading.set(false);
      },
      error: err => {
        this.aiError.set(errorMessage('Failed to load AI tagging settings', err));
        this.isAiLoading.set(false);
      },
    });
  }

  private updateAiDraft(settings: Partial<AiTaggingSettings>): void {
    const current = this.aiDraft();
    if (!current) {
      return;
    }

    this.aiDraft.set({ ...current, ...settings });
    this.aiError.set(null);
  }

  private normalizeThreshold(value: number | null, fallback: number): number {
    if (value === null || Number.isNaN(value)) {
      return fallback;
    }

    return Math.max(0.01, Math.min(1, Number(value.toFixed(3))));
  }
}
