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

Node.js LTS. Every configuration except `Debug` builds and embeds the administration client in `src/XperienceCommunity.Lucene.Suite.Admin/Client`; `Debug` serves it in Proxy mode. The widget scripts are tested with `node --test`.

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
node --test "src/XperienceCommunity.Lucene.Suite.Widgets/js/*.test.mjs"
```

- CI restores with `--locked-mode`; commit `packages.lock.json` changes after changing a package reference.
- Run `dotnet format whitespace XperienceCommunity.Lucene.Suite.slnx` before committing; CI checks it with `--verify-no-changes`.
- New public members go in the project's `PublicAPI.Unshipped.txt`.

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
