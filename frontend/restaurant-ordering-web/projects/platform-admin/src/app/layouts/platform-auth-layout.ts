import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';

@Component({
  imports: [RouterOutlet],
  template: '<main class="platform-main platform-auth"><router-outlet /></main>',
})
export class PlatformAuthLayout {}
