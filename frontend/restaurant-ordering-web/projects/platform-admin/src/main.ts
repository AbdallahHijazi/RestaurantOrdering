import { bootstrapApplication } from '@angular/platform-browser';
import { PlatformApp } from './app/platform-app';
import { platformAppConfig } from './app/app.config';

bootstrapApplication(PlatformApp, platformAppConfig).catch(console.error);
