---
title: Contributing setup
nav_order: 100
---

# Contributing Setup

## Required Software

The requirements to setup, develop, and build this project are listed below.

### .NET Runtime

.NET SDK 10.0 or newer

- <https://dotnet.microsoft.com/en-us/download/dotnet/10.0>
- See `global.json` file for specific SDK requirements

### Node.js

Node.js LTS. The administration client in `src/XperienceCommunity.Lucene.Suite.Admin/Client` is built and embedded by every configuration except `Debug`; how to run a `Debug` build is in [Getting started › Referencing the Admin project](getting-started#referencing-the-admin-project). The widget scripts and stylesheet are compiled in the same configurations ([Change a script or the stylesheet](#change-a-script-or-the-stylesheet)). Script tests run with `node --test`.

### SQL Server

Tests named `*DatabaseTests` need a local SQL Server database. CI skips them.

## Build and Test

```powershell
dotnet build XperienceCommunity.Lucene.Suite.slnx
```

```powershell
dotnet test XperienceCommunity.Lucene.Suite.slnx
```

```powershell
node --test "src/XperienceCommunity.Lucene.Suite.Widgets/Client/test/*.test.ts" "src/XperienceCommunity.Lucene.Suite.Admin/Client/src/**/*.test.ts" "examples/LuceneSuite/wwwroot/js/*.test.mjs" "examples/Heartwood.Intranet/wwwroot/js/*.test.mjs"
```

The last command tests the widget scripts, the administration client and the example store's scripts. One of its tests checks the shipped types with TypeScript; it is skipped until the packages in `src/XperienceCommunity.Lucene.Suite.Widgets/Client` are installed (step 1 of [Change a script or the stylesheet](#change-a-script-or-the-stylesheet)).

- CI restores with `--locked-mode`; commit `packages.lock.json` changes after changing a package reference.
- Run `dotnet format whitespace XperienceCommunity.Lucene.Suite.slnx` before committing; CI checks it with `--verify-no-changes`.
- New public members go in the project's `PublicAPI.Unshipped.txt`.

## Change a script or the stylesheet

The scripts and the stylesheet of the Widgets package are written in TypeScript and SCSS in `src/XperienceCommunity.Lucene.Suite.Widgets/Client/src`. Each source file is compiled to a file of the same name in `src/XperienceCommunity.Lucene.Suite.Widgets/wwwroot`, which is what a site serves:

| Edit in `Client/src` | Compiled files in `wwwroot` |
|---|---|
| `lucene-suite-search.ts` (and the other `.ts` files) | `lucene-suite-search.js`, `lucene-suite-search.d.ts` |
| `lucene-suite-suggest.scss` | `lucene-suite-suggest.css` |

Never edit the files in `wwwroot`: the next build overwrites them.

1. Install the packages, once and after every change of `package-lock.json`. Run this in `src/XperienceCommunity.Lucene.Suite.Widgets/Client`:

   ```powershell
   npm ci --ignore-scripts --omit=optional
   ```

2. Edit the file in `Client/src`. Its tests are in `Client/test`.
3. Compile and test, in the same folder:

   ```powershell
   npm run build
   npm test
   ```

   `npm run build` also type-checks the tests. On a type error it stops and names the file and line; an error in `Client/src` writes no compiled file. `npm run typecheck` checks the types without writing anything.
4. Commit the source together with the compiled files in `wwwroot`.

**What you see when it worked:** `git status` lists your source file and its compiled files.

- **`dotnet build` compiles too.** Every configuration except `Debug` needs Node.js, installs the packages when they are missing or outdated, and compiles when a source changed. A `Debug` build installs nothing: it compiles changed sources when step 1 has run, and otherwise uses the committed files in `wwwroot`.
- **Delete compiled files by hand.** After you delete or rename a file in `Client/src`, its old `.js` and `.d.ts`, or `.css`, stay in `wwwroot` and in the package until you delete them in the same commit. The build does not report them; CI does.
- **What CI checks.** The step *Check compiled widget files* compiles the sources into an empty `wwwroot`. It fails when the result differs from the committed files, also when a new file was not committed or the output of a deleted source was left behind, and prints the difference. To fix it, do steps 1, 3 and 4, or delete the leftover files. The step *Test scripts* runs the `node --test` command of [Build and Test](#build-and-test).

## Development Workflow

1. Create a new branch with one of the following prefixes
   - `feat/` - for new functionality
   - `refactor/` - for restructuring of existing features
   - `fix/` - for bugfixes

1. Commit changes, with a commit message preferably following the [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/#summary) convention.

1. Once ready, create a PR on GitHub. The PR will need to have all comments resolved and all tests passing before it will be merged.
   - The PR should have a helpful description of the scope of changes being contributed.
   - Include screenshots or video to reflect UX or UI updates
   - Indicate if new settings need to be applied when the changes are merged - locally or in other environments

1. This repository is stored with `lf` line endings; `.gitattributes` and `.editorconfig` enforce it on every platform.
