# TFM.Barcodes

Barcode encoding for .NET with **no dependencies at all**. Code 128, Code 39, Code 93, EAN-13,
EAN-8, UPC-A, UPC-E, Interleaved 2 of 5, ITF-14, Codabar and QR, plus SVG and PNG writers.

```csharp
var pattern = Barcode.Encode("GC-ABCDEF", BarcodeSymbology.Code128);

string svg   = BarcodeSvgWriter.Write(pattern);   // vector, best for print
byte[] png   = BarcodePngWriter.Write(pattern);   // raster, 1-bit paletted
```

## Installation

```bash
dotnet add package TFM.Barcodes
```

Published to the private Forgejo package registry at
`https://git.twofatmonkeys.com/api/packages/twofatmonkeys/nuget/index.json`; configure that source
(with `FORGEJO_USER` / `FORGEJO_TOKEN` in the environment) before restoring. This repo's
[nuget.config](nuget.config) is the reference.

Targets .NET 8.0 and .NET 10.0. No package references - not a short list, an empty one. (The test
project references ZXing.Net for cross-verification; the shipped package references nothing.)

## Symbologies

| `BarcodeSymbology` | Accepts | Captioned by default |
|---|---|---|
| `Code128` | Any ASCII. Auto-switches subsets A, B and C | no |
| `Code39` | `0-9 A-Z - . $ / + %` and space. Folds lowercase up | no |
| `Code93` | Same set as Code 39, denser, two mandatory check characters | no |
| `Ean13` | 13 digits, or 12 to have the check digit calculated | yes |
| `Ean8` | 8 digits, or 7 | yes |
| `UpcA` | 12 digits, or 11 | yes |
| `UpcE` | 6, 7 or 8 digits; expands to its UPC-A to check | yes |
| `Itf` | Digits, any even count (odd is left-padded with a zero) | no |
| `Itf14` | 14 digits, or 13 | yes |
| `Codabar` | `0-9 - $ : / . +`, wrapped in A-D start/stop | no |
| `Qr` | Any text. Picks numeric, alphanumeric or byte mode automatically | no |

A value that is not valid for its symbology throws `BarcodeException`, and the message names the
rule that rejected it (`Ean13 check digit is wrong for '5901234123456': expected 7, got 6.`). Use
`Barcode.TryEncode` where a bad value is an expected outcome rather than a defect.

## The pattern

`Barcode.Encode` returns a `BarcodePattern` - a grid of dark and light modules, plus what a renderer
needs to place it:

```csharp
pattern.ModuleCount        // columns, EXCLUDING quiet zones
pattern.RowCount           // rows, 1 for a linear symbology
pattern[column, row]       // true where the module is dark
pattern.QuietZoneModules   // clear space each side, which the renderer adds
pattern.Caption            // "5 901234 123457", or null
pattern.Value              // the value as encoded, check digit and all
```

**The grid excludes quiet zones.** Double-counting them makes the symbol too wide; leaving them off
makes it unscannable. The renderer adds `QuietZoneModules` on every side.

Drawing a pattern yourself is the expected path for anything with its own graphics stack - it is
about fifteen lines:

```csharp
for (var row = 0; row < pattern.RowCount; row++)
for (var col = 0; col < pattern.ModuleCount; col++)
    if (pattern[col, row])
        canvas.FillRect(col * module, row * module, module, module);
```

## Options

```csharp
Barcode.Encode(value, symbology, new BarcodeOptions
{
    IncludeCaption    = true,   // null follows the symbology's own convention
    QuietZoneModules  = 12,     // null uses the specified minimum
    AppendChecksum    = true,   // Code 39 / ITF optional check character
    QrErrorCorrection = QrErrorCorrection.H,
    QrVersion         = 4,      // null picks the smallest that fits
});
```

## Writing images

```csharp
var options = new BarcodeRenderOptions
{
    ModuleSize       = 3,          // device units per module - the X-dimension
    BarHeight        = 60,         // linear only; matrix symbols are square
    IncludeQuietZone = true,
    IncludeCaption   = true,
    Foreground       = "#000000",
    Background       = "#FFFFFF",  // null for transparent
};
```

`BarcodeSvgWriter` merges adjacent dark modules into single `<rect>` elements, so a Code 128 symbol
is about 60 rects rather than 700. `BarcodePngWriter` emits a 1-bit paletted PNG - the smallest
legal encoding for two colours - with the zlib stream framed by hand around `DeflateStream`.

**For print, use SVG.** A raster barcode is locked to the resolution it was generated at, and
resampling it is what makes bars uneven and scanners fail.

## Styling QR codes

QR symbols carry enough error correction to survive decoration, so `BarcodeRenderOptions.QrStyle`
offers module shapes, eye styling, gradient fills and a centre logo. Both writers honour every
option and draw the same picture: the SVG writer emits vector paths, and the PNG writer switches
from 1-bit to anti-aliased 8-bit truecolor. Leave `QrStyle` null (or all defaults) and nothing
changes - the classic output is byte-identical. Linear symbologies ignore `QrStyle` entirely, the
same way matrix symbols ignore `BarHeight`.

```csharp
var pattern = Barcode.Encode("https://example.test", BarcodeSymbology.Qr,
    new BarcodeOptions { QrErrorCorrection = QrErrorCorrection.H });  // H when embedding a logo

var options = new BarcodeRenderOptions
{
    ModuleSize = 8,
    QrStyle = new QrStyleOptions
    {
        ModuleShape   = QrModuleShape.Connected,  // Square, Rounded, Dot, Connected
        CornerRadius  = 0.35,                     // fraction of a module, 0 to 0.5
        DotScale      = 0.85,                     // Dot only, 0.5 to 1.0
        EyeFrameShape = QrEyeShape.Circle,        // Square, Rounded, Circle
        EyeBallShape  = QrEyeShape.Circle,
        EyeFrameColor = "#003366",                // null falls back to Foreground / gradient
        EyeBallColor  = "#660033",
        Gradient      = new QrGradient
        {
            StartColor   = "#000000",
            EndColor     = "#1A1A6E",
            Kind         = QrGradientKind.Linear, // or Radial
            AngleDegrees = 45,                    // 0 = left to right, 90 = top to bottom
        },
        Logo = new QrLogo
        {
            Png                   = logoBytes,    // PNG only; both writers carry it dependency-free
            SizeFraction          = 0.2,          // of the symbol width, hard cap 0.3
            Knockout              = true,         // clear the modules behind the logo
            KnockoutPaddingModules = 0.5,
        },
    },
};

var svg = BarcodeSvgWriter.Write(pattern, options);
var png = BarcodePngWriter.Write(pattern, options);
```

The ranges are enforced because they are where scanning stops being reliable:

| Setting | Range | Why the limit |
|---|---|---|
| `CornerRadius` | 0 to 0.5 | above half a module, corners would overlap |
| `DotScale` | 0.5 to 1.0 | smaller dots skew the dark/light balance readers depend on |
| `Logo.SizeFraction` | up to 0.3 | error correction H recovers 30% of codewords; 0.2 is the safe ceiling |
| `Logo.KnockoutPaddingModules` | 0 to 2 | wider padding wipes modules for no visual gain |

Two things the library cannot enforce, so they are on you: encode with `QrErrorCorrection.H`
when embedding a logo, and keep gradient stops dark - contrast against the background is what a
scanner actually reads. Every styled mode above, including the combination of all of them at
once, is cross-checked against ZXing.Net in the test suite.

The logo decoder handles standard 8-bit PNGs (grayscale, RGB, palette, and their alpha variants,
all filter types). Interlaced and 16-bit files are rejected with a message asking for a re-export.

## What makes this trustworthy

Barcode encoders are easy to write and hard to verify: a symbol that looks right and scans wrong is
the normal failure. The test suite attacks that from four directions, because none alone is enough:

- **Round-trip through a reference decoder.** `LinearDecoder` and `QrDecoder` read the finished
  modules back the way a scanner does - measuring runs, reading format information out of the
  symbol, undoing the mask, de-interleaving blocks. That proves symbol assembly, guard patterns,
  checksums, parity selection, interleaving and matrix placement.
- **Structural rules from the specifications.** A round-trip reads back through the same width
  tables that produced the symbol, so a mistyped table entry would cancel out and pass. So the
  suite also asserts what each specification says about its own symbols - every Code 128 symbol is
  eleven modules, every Code 39 character has exactly three wide elements in nine, EAN left-hand
  digits carry the parity their position requires.
- **Golden vectors.** Whole symbols are pinned against module strings assembled by hand from the
  published tables - guard by guard, character by character, checksum arithmetic shown - never
  captured from the encoder's own output. A table entry that is consistently wrong in both the
  encoder and the reference decoder cancels out of a round-trip; it cannot cancel out of these.
- **Third-party cross-verification.** Every symbology is rendered to PNG and decoded by ZXing.Net,
  a reader whose tables nobody in this repo typed in. The full pipeline is exercised: encode, PNG
  writer, pixel decode, ZXing. This is the test that caught a six-entry transcription error in the
  Codabar table that every other technique had accepted.

QR parity is checked harder still: every error-correction block is verified to be a valid
Reed-Solomon codeword by evaluating it at the generator's roots, which tests the parity bytes
against the mathematics of the code rather than against the routine that produced them. The PNG
writer is verified by decoding its output - chunk CRCs, zlib framing, Adler-32 and 1-bit scanline
packing all included.

340 tests. What is **not** covered: no symbol produced by this library has been read by a physical
scanner. The verification above is thorough about conformance to the specifications and says
nothing about print contrast, substrate or optics.

## Versioning and release

Versions are `1.YY.DDD.N` (major, two-digit year, day-of-year, revision within the day). No
version number lives in the repo: on every push to `master`,
[tag-and-release.yml](.forgejo/workflows/tag-and-release.yml) computes the whole version from the
existing release tags, builds, tests, packs, pushes to the Forgejo feed, creates a
`release/v<version>` branch and a `v<version>` Forgejo release. The only human-edited part is
`VersionMajor` in [Directory.Build.props](Directory.Build.props), bumped only for a breaking
release. See [docs/versioning.md](docs/versioning.md) for the full scheme and
[docs/publishing.md](docs/publishing.md) for feeds and credentials.
