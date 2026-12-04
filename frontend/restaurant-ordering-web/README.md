# RestaurantOrderingWeb

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 21.1.4.

## Development server

To start a local development server, run:

```bash
ng serve
```

Once the server is running, open your browser and navigate to `http://localhost:4200/`. The application will automatically reload whenever you modify any of the source files.

## Code scaffolding

Angular CLI includes powerful code scaffolding tools. To generate a new component, run:

```bash
ng generate component component-name
```

For a complete list of available schematics (such as `components`, `directives`, or `pipes`), run:

```bash
ng generate --help
```

## Building

To build the project run:

```bash
ng build
```

This will compile your project and store the build artifacts in the `dist/` directory. By default, the production build optimizes your application for performance and speed.

## Running unit tests

Use Node.js 24 LTS for the Angular 21 workspace. The regression suites were verified
with Node.js 24.23.0. Activate a project-local installation or select it with your
version manager before running these commands. On Windows, an extracted Node.js
distribution can be prepended to PATH for the current PowerShell session, leaving
the system installation available in other shells.

```bash
node --version
npm ci
VITEST_MAX_WORKERS=4 node node_modules/@angular/cli/bin/ng.js test restaurant-ordering-web --watch=false
node node_modules/@angular/cli/bin/ng.js test platform-admin --watch=false
node node_modules/@angular/cli/bin/ng.js build restaurant-ordering-web
node node_modules/@angular/cli/bin/ng.js build platform-admin
```

The tests use browser storage provided by their test environment. Run them with
Node.js 24 defaults, without a Web Storage flag in `NODE_OPTIONS`. This workspace
documents the verified runtime without enforcing a machine-wide version or
requiring a specific version manager.

For a complete Restaurant Angular regression run, use the four-worker command
above and run it separately from builds and development servers. With Node
24.23.0, the default worker count produced intermittent test and setup timeouts.
Three consecutive full runs with four workers passed all 773 tests. Run the
Platform Admin suite separately using its command above.

In PowerShell, scope the worker limit to a child shell:

```powershell
powershell -NoProfile -Command '$env:VITEST_MAX_WORKERS = 4; node node_modules/@angular/cli/bin/ng.js test restaurant-ordering-web --watch=false; exit $LASTEXITCODE'
```

## Running end-to-end tests

For end-to-end (e2e) testing, run:

```bash
ng e2e
```

Angular CLI does not come with an end-to-end testing framework by default. You can choose one that suits your needs.

## Additional Resources

For more information on using the Angular CLI, including detailed command references, visit the [Angular CLI Overview and Command Reference](https://angular.dev/tools/cli) page.
