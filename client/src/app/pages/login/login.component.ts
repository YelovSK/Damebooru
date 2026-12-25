import { HttpErrorResponse } from '@angular/common/http';
import { Component, ChangeDetectionStrategy, inject, signal } from '@angular/core';

import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ButtonDirective, FieldLabelDirective, InputDirective } from '@shared/directives';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { AppLinks } from '@app/app.paths';

@Component({
  selector: 'app-login',
  imports: [FormsModule, ButtonDirective, FieldLabelDirective, InputDirective],
  templateUrl: './login.component.html',
  styleUrl: './login.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class LoginComponent {
  private readonly damebooru = inject(DamebooruService);
  private readonly router = inject(Router);

  username = '';
  password = '';
  loading = signal(false);
  error = signal('');

  onLogin() {
    if (!this.username || !this.password) return;

    this.loading.set(true);
    this.error.set('');

    this.damebooru.login(this.username, this.password).subscribe({
      next: () => {
        this.router.navigate(AppLinks.posts());
      },
      error: (err) => {
        console.error(err);
        this.error.set(loginErrorMessage(err));
        this.loading.set(false);
      }
    });
  }
}

function loginErrorMessage(error: unknown): string {
  switch (error instanceof HttpErrorResponse ? error.status : null) {
    case 401:
      return 'Invalid username or password. Please try again.';
    case 429:
      return 'Too many attempts. Wait a minute and try again.';
    default:
      return "Can't reach the server. Please try again.";
  }
}
