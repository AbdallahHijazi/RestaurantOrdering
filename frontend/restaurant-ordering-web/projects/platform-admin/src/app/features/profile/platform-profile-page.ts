import { Component, inject } from '@angular/core';
import { PlatformAuthentication } from '../../core/auth/platform-access';

@Component({
  template: '@if (user(); as profile) { <p>{{ profile.email }}</p> }',
})
export class PlatformProfilePage {
  protected readonly user = inject(PlatformAuthentication).user;
}
