# WebSharper.Templates

Dotnet `dotnet new` templates for WebSharper.

All templates default to `net11.0`. Use `--framework` to select an older target framework.

Two options select what a project is created with:

- `--include-sample false` creates it without the sample code, with only the minimal code it needs to build and run.
- `--typescript-mode` selects whether WebSharper also generates TypeScript, set in the project's `wsconfig.json`:

| Template | `JavaScript` | `JavaScriptWithDefinitions` | `TypeScript` |
|---|---|---|---|
| `websharper-web`, `websharper-min` | esbuild bundles the JavaScript in Release | also `.d.ts` files in Debug (default) | esbuild bundles the TypeScript in Release |
| `websharper-html` | esbuild bundles the JavaScript | also `.d.ts` files (default) | esbuild bundles the TypeScript |
| `websharper-spa` | esbuild processes the JavaScript bundle in Release (default) | - | esbuild processes the TypeScript bundle in Release |
| `websharper-npm` | JavaScript package without types | `.d.ts` files are the types of the package (default) | `.ts` modules are the types of the package |
| `websharper-lib`, `websharper-prx` | the library has JavaScript only | also `.d.ts` files (default), for the projects that reference it | also `.ts` modules, for the projects that reference it |

Debug builds of the web projects write the generated code to `wwwroot/Scripts`, one file per class (one file in an SPA), for debugging and for vite. Release builds write the generated code to the `build` folder, and `esbuild.config.mjs` writes only the bundles, and other files that pages load, for example stylesheets, to `wwwroot`. It also removes the generated code of earlier Debug builds from there.

`websharper-svc` and `websharper-ext` have no client-side output, so they have no `--typescript-mode`.

With `TypeScript`, Debug and Release builds of the templates in the first four rows also type-check the generated TypeScript with the TypeScript compiler, so wrong `Inline`s and bindings are build errors. The projects only reference the `Microsoft.TypeScript.MSBuild` package for this, as other ASP.NET Core projects do, and have the settings in `tsconfig.json`. The types of npm packages that you bind to are found after `npm install`. To describe scripts that have no types, add a `.d.ts` file next to `tsconfig.json`. A library has no TypeScript files on disk, its code is checked in the projects that reference it.

```powershell
dotnet new websharper-web -o MyApp --include-sample false --typescript-mode TypeScript
```

## Building

This repository produces NuGet packages implementing `dotnet new` templates. It does not require Visual Studio or local vsix tools to build; use the included build script to create release packages.

Build release packages:

```powershell
.\build CI-Release
```

`CI-Release` also runs `TestTemplatesRelease`, which uses `test-templates.fsx` to install the built package into a separate template hive, instantiate every template under `build/tests`, build them in Release, and check that the web projects serve their pages and scripts, and that only the bundles are in their output folder, also when publishing after a Debug build. At the end it checks that `dotnet clean` removes everything that the builds wrote. To test an existing package without the rest of the build:

```powershell
dotnet fsi test-templates.fsx <path-to-nupkg> build/tests
```

`TestTemplatesTypeScript` (also part of `CI-Release`) does the same under `build/tests-ts` with `--typescript-mode TypeScript` for all the projects, and tests that the builds type-check the generated `.ts` files and report a wrong inline. `TestTemplatesMinimal` (also part of `CI-Release`) tests the templates under `build/tests-min` with `--include-sample false --typescript-mode JavaScript`, and checks that no `.d.ts` files are generated. To run these on an existing package:

```powershell
dotnet fsi test-templates.fsx <path-to-nupkg> build/tests-ts --typescript-mode TypeScript
dotnet fsi test-templates.fsx <path-to-nupkg> build/tests-min --typescript-mode JavaScript --no-sample
```

Install and test a generated package locally:

```powershell
dotnet new install <path-to-nupkg>
dotnet new websharper-web -n MyApp -lang F#
```
