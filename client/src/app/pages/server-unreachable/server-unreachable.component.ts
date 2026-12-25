import { Location } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';

import { ButtonDirective } from '@shared/directives';

@Component({
  selector: 'app-server-unreachable',
  imports: [ButtonDirective],
  templateUrl: './server-unreachable.component.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ServerUnreachableComponent {
  private readonly router = inject(Router);
  private readonly location = inject(Location);

  readonly retrying = signal(false);

  async retry(): Promise<void> {
    this.retrying.set(true);
    try {
      await this.router.navigateByUrl(this.location.path(true));
    } finally {
      this.retrying.set(false);
    }
  }
}
