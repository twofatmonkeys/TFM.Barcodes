# AGENTS.md

Repo level notes for anyone, human or agent, working in this repo.

## What this repo is

`TFM.Barcodes`: barcode encoding for .NET with no dependencies at all. Code 128, Code 39, Code 93,
EAN-13/8, UPC-A/E, Interleaved 2 of 5, ITF-14, Codabar and QR, plus SVG and PNG writers.

Follows the TFM NuGet package scaffold. The layout, the MSBuild property split, the version schema
and the workflows are the shared TFM standard and are documented in `docs/`.

## Architecture

| Piece | File(s) | Role |
| --- | --- | --- |
| Entry point | `src/TFM.Barcodes/Barcode.cs` | `Barcode.Encode(content, symbology, options)` is the one public gateway. |
| Result | `BarcodePattern.cs` | Symbology-neutral module grid the writers consume. |
| Options | `BarcodeOptions.cs` | Sizing, quiet zones, caption and QR styling knobs, validated up front. |
| Error type | `BarcodeException.cs` | The only exception type callers see for encode failures. |
| Symbologies | `Symbologies/` | One encoder per symbology (Code128, Code39, Code93, EanUpc, Itf, Codabar, Qr) plus the shared `LinearBuilder`. Internal where possible. |
| Writers | `Rendering/` | `BarcodeSvgWriter` (vector) and `BarcodePngWriter` (1-bit paletted raster, hand-rolled PNG encoding), QR styling, caption fonts. |

The shipped package has zero `PackageReference`s. Keep it that way: the empty dependency list is a
feature of the package, not an accident.

`tests/TFM.Barcodes.Tests` verifies encoders against golden vectors and the specifications'
mathematics, round-trips through hand-written decoders, and cross-checks against ZXing.Net as an
independent implementation. The PNG writer is verified by decoding its own output, CRCs and zlib
framing included. No symbol has been read by a physical scanner; conformance is what is covered.

## Build and test

```powershell
dotnet build --configuration Release
dotnet test  --configuration Release --no-build
```

The library itself has no TFM.* dependencies, so a plain restore resolves everything from
nuget.org. `GITHUB_USER` and `GITHUB_TOKEN` are only needed if a TFM.* package reference is ever
added, because `nuget.config` maps `TFM.*` to GitHub Packages. See `docs/publishing.md`.

Warnings become errors only when `ContinuousIntegrationBuild=true`. To reproduce what CI enforces:

```powershell
dotnet build --configuration Release -p:ContinuousIntegrationBuild=true
```

## Rules

- **Do not move a shared property into a csproj.** The three level props split (repo, `src`,
  `tests`) is the standard. A csproj carries package identity, description, tags, dependencies
  and nothing else.
- **Do not hardcode a version anywhere.** `VersionMajor` in `Directory.Build.props` is the only
  version value in the repo. CI supplies the rest. See `docs/versioning.md`.
- **Do not add configuration to the workflows.** Both workflow files are byte identical across TFM
  package repos and are updated by copying from the scaffold. Repo settings
  (`PublishToNuGetOrg`, `VersionMajor`, `TargetFrameworks`) live in `Directory.Build.props` and
  the workflows read them at run time.
- **Cover the failure paths in tests**, not only the happy one: invalid content per symbology,
  boundary lengths, check digit rejection, options that should be rejected up front.
- **Update this file and `docs/` in the same commit** as any change to the layout or the public
  surface.

## Known constraints

- If a package reference is ever added to the shipping project, pin it per target framework
  (conditional on `$(TargetFramework)`), not as one lowest common denominator version.
- `dotnet msbuild -getProperty:` is used before restore in both workflows. It evaluates rather
  than builds, which is why it works without an assets file. Do not replace it with a grep over
  the props file.
- **Every action in both workflows runs on Node 24.** GitHub hosted runners defaulted to Node 24
  on 16 June 2026 and Node 20 was removed from them on 23 September 2026, so a `node20` action
  fails rather than warning. Current pins: `actions/checkout@v7`, `actions/setup-dotnet@v6`,
  `actions/upload-artifact@v7`, `NuGet/login@v1`. Before bumping any of them, read the new major's
  `action.yml` and confirm `runs.using` is `node24`. A newer major is not automatically a Node 24
  one: `actions/upload-artifact@v5` is still `node20` and only v6 moved across.
- `actions/checkout@v7` refuses to check out fork pull requests on `pull_request_target` and
  `workflow_run`. `build.yml` uses plain `pull_request`, so it is unaffected, but switching that
  trigger would need the `allow-unsafe-pr-checkout` input and a good reason for it.
- `tests/Directory.Build.props` imports the repo root props directly rather than chaining through
  `src/Directory.Build.props`, so that no packaging property can reach a test project.
- The tests reach internal encoders through `InternalsVisibleTo` declared in the package csproj.
  Keep that list to real test projects: every entry is a hole in the assembly boundary.
