import { inject } from '@angular/core';
import { type CanActivateFn, RedirectCommand, Router } from '@angular/router';
import { DamebooruService } from '@services/api/damebooru/damebooru.service';
import { AppPaths } from '@app/app.paths';
import { catchError, map, of } from 'rxjs';

export const authGuard: CanActivateFn = () => requireSignedIn(true, AppPaths.login);

export const loginGuard: CanActivateFn = () => requireSignedIn(false, AppPaths.posts);

function requireSignedIn(expected: boolean, otherwise: string) {
  const router = inject(Router);

  return inject(DamebooruService).ensureAuthState().pipe(
    map(isLoggedIn => isLoggedIn === expected ? true : router.parseUrl(`/${otherwise}`)),
    // The address stays the requested one, so retrying or refreshing goes there.
    catchError(() => of(new RedirectCommand(router.parseUrl(`/${AppPaths.serverUnreachable}`), { skipLocationChange: true }))),
  );
}
