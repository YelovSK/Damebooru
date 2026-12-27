import { Injectable, signal } from '@angular/core';

export type ToastType = 'success' | 'warning' | 'error' | 'info';

export interface Toast {
  id: number;
  message: string;
  type: ToastType;
  duration?: number;
  action?: ToastAction;
  /** Set when something happens as the toast runs out, so it shows the time left and can't be dismissed. */
  endsAt?: number;
}

export interface ToastAction {
  label: string;
  run: () => void;
}

@Injectable({
  providedIn: 'root'
})
export class ToastService {
  private nextId = 0;
  toasts = signal<Toast[]>([]);

  show(message: string, type: ToastType = 'success', duration = 5000, action?: ToastAction, endsAt?: number) {
    const id = this.nextId++;
    const toast: Toast = { id, message, type, duration, action, endsAt };
    
    this.toasts.update(t => [...t, toast]);

    if (duration > 0) {
      setTimeout(() => this.remove(id), duration);
    }
    return id;
  }

  success(message: string, duration?: number, action?: ToastAction) {
    return this.show(message, 'success', duration, action);
  }

  countdown(message: string, endsAt: number, action: ToastAction) {
    return this.show(message, 'success', Math.max(1, endsAt - Date.now()), action, endsAt);
  }

  warning(message: string, duration?: number) {
    return this.show(message, 'warning', duration);
  }

  error(message: string, duration?: number) {
    return this.show(message, 'error', duration);
  }

  info(message: string, duration?: number, action?: ToastAction) {
    return this.show(message, 'info', duration, action);
  }

  runAction(toast: Toast) {
    this.remove(toast.id);
    toast.action?.run();
  }

  remove(id: number) {
    this.toasts.update(t => t.filter(x => x.id !== id));
  }
}
