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
nuget.org. `FORGEJO_USER` and `FORGEJO_TOKEN` are only needed if a TFM.* package reference is ever
added, because `nuget.config` maps `TFM.*` to the Forgejo package registry. See `docs/publishing.md`.

Warnings become errors only when `ContinuousIntegrationBuild=true`. To reproduce what CI enforces:

```powershell
dotnet build --configuration Release -p:ContinuousIntegrationBuild=true
```

## Hosting

The repo lives on Forgejo (`git.twofatmonkeys.com`), where CI runs and releases are cut, and
publishes to the private TwoFatMonkeys Forgejo feed. Forgejo requires sign-in for everything, so
Forgejo push-mirrors every branch and tag to the public `github.com/twofatmonkeys/TFM.Barcodes`.
`RepositoryUrl`, the README links and SourceLink all point at GitHub so anyone can reach the
source.

## Rules

- **Push to Forgejo only, never to GitHub.** The GitHub repo is a mirror: each sync overwrites its
  branches and tags with Forgejo's, so a commit pushed straight to GitHub is lost. Its Actions are
  off, so nothing there builds or publishes.- **Do not move a shared property into a csproj.** The three level props split (repo, `src`,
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
- **Workflows run on the `dotnet` runner label**, the `TwoFatMonkeys/ci-dotnet` job image, which
  carries every .NET SDK and runtime the packages target, so nothing installs .NET per run. A new
  target framework needs its SDK in that image first.
- **Actions are referenced by full URL and run on the job image's node.** Current pins:
  `https://github.com/actions/checkout@v7` and `https://code.forgejo.org/forgejo/upload-artifact@v4`
  (`actions/upload-artifact` v4 and later refuse any server that is not github.com). Bump them in
  the scaffold first and copy.
- `actions/checkout@v7` refuses to check out fork pull requests on `pull_request_target` and
  `workflow_run`. `build.yml` uses plain `pull_request`, so it is unaffected, but switching that
  trigger would need the `allow-unsafe-pr-checkout` input and a good reason for it.
- `tests/Directory.Build.props` imports the repo root props directly rather than chaining through
  `src/Directory.Build.props`, so that no packaging property can reach a test project.
- The tests reach internal encoders through `InternalsVisibleTo` declared in the package csproj.
  Keep that list to real test projects: every entry is a hole in the assembly boundary.
