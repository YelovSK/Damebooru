import { ChangeDetectionStrategy, Component, type ElementRef, afterRenderEffect, computed, inject, viewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ToastService } from '@services/toast.service';
import { IconComponent } from '@shared/components/icon/icon.component';
import { CountdownBarComponent } from '@shared/components/countdown-bar/countdown-bar.component';

@Component({
  selector: 'app-toasts',
  standalone: true,
  imports: [IconComponent, CommonModule, CountdownBarComponent],
  templateUrl: './toasts.component.html',
  styleUrl: './toasts.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ToastsComponent {
  toastService = inject(ToastService);
  private readonly container = viewChild.required<ElementRef<HTMLElement>>('container');
  private readonly latestToastId = computed(() => this.toastService.toasts().at(-1)?.id);

  constructor() {
    afterRenderEffect(() => {
      if (this.latestToastId() === undefined) {
        return;
      }

      // The browser stacks popovers in the order they were shown, so showing it again lifts it above an open modal.
      const container = this.container().nativeElement;
      container.hidePopover();
      container.showPopover();
    });
  }
}
