import { Injectable, signal } from '@angular/core';
import { Observable, type Subscriber, map } from 'rxjs';

import type { ButtonVariant } from '@shared/directives';

export interface ConfirmOptions {
  title: string;
  message: string;
  confirmText?: string;
  cancelText?: string;
  variant?: ButtonVariant;
  requireTypedText?: string;
}

export interface ConfirmChoice<T extends string = string> {
  value: T;
  text: string;
  variant: ButtonVariant;
}

export interface ConfirmDialogOptions extends ConfirmOptions {
  /** Buttons shown instead of the confirm button. */
  choices?: ConfirmChoice[];
}

@Injectable({
  providedIn: 'root'
})
export class ConfirmService {
  private activeRequest: ConfirmRequest | null = null;
  private pendingRequests: ConfirmRequest[] = [];

  options = signal<ConfirmDialogOptions | null>(null);

  confirm(options: ConfirmOptions): Observable<boolean> {
    return this.open(options).pipe(map(result => result === true));
  }

  /** Asks to pick one of several actions. Emits null if the user cancels. */
  choose<T extends string>(options: Pick<ConfirmOptions, 'title' | 'message' | 'cancelText'>, choices: ConfirmChoice<T>[]): Observable<T | null> {
    return this.open({ ...options, choices }).pipe(
      map(result => choices.find(choice => choice.value === result)?.value ?? null),
    );
  }

  private open(options: ConfirmDialogOptions): Observable<boolean | string> {
    return new Observable<boolean | string>((subscriber) => {
      const request: ConfirmRequest = { options, subscriber };
      this.pendingRequests.push(request);
      this.showNextRequest();

      return () => {
        this.pendingRequests = this.pendingRequests.filter((r) => r !== request);
      };
    });
  }

  /** True or false for a plain confirmation, or the value of the picked choice. */
  resolve(result: boolean | string): void {
    const active = this.activeRequest;
    if (!active) {
      return;
    }

    this.activeRequest = null;
    this.options.set(null);

    active.subscriber.next(result);
    active.subscriber.complete();

    // Defer the next dialog to avoid click-event bleed-through.
    setTimeout(() => this.showNextRequest(), 0);
  }

  private showNextRequest(): void {
    if (this.activeRequest || this.pendingRequests.length === 0) {
      return;
    }

    const next = this.pendingRequests.shift();
    if (!next) {
      return;
    }

    this.activeRequest = next;
    this.options.set(next.options);
  }
}

interface ConfirmRequest {
  options: ConfirmDialogOptions;
  subscriber: Subscriber<boolean | string>;
}
