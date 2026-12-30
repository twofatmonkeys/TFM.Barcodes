# TFM.Barcodes

Barcode encoding for .NET with **no dependencies at all**. Code 128, Code 39, Code 93, EAN-13,
EAN-8, UPC-A, UPC-E, Interleaved 2 of 5, ITF-14, Codabar, GS1-128 and QR, plus SVG and PNG writers.

```csharp
var pattern = Barcode.Encode("GC-ABCDEF", BarcodeSymbology.Code128);

string svg   = BarcodeSvgWriter.Write(pattern);   // vector, best for print
byte[] png   = BarcodePngWriter.Write(pattern);   // raster, 1-bit paletted
```

## Installation

```bash
dotnet add package TFM.Barcodes
```

Published to [nuget.org](https://www.nuget.org/packages/TFM.Barcodes) and to the private Two Fat
Monkeys package registry. Targets .NET 8, 9, 10 and 11. No package references - not a short list, an empty one. (The test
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
| `Itf14` | 14 digits, or 13. Drawn to GS1's rules: 3:1, with bearer bars | yes |
| `Codabar` | `0-9 - $ : / . +`, wrapped in A-D start/stop | no |
| `Gs1128` | GS1 element strings such as `(01)09312345678907(10)ABC123` | yes |
| `Qr` | Any text. Picks numeric, alphanumeric or byte mode automatically | no |

A value that is not valid for its symbology throws `BarcodeException`, and the message names the
rule that rejected it (`Ean13 check digit is wrong for '5901234123456': expected 7, got 6.`). Use
`Barcode.TryEncode` where a bad value is an expected outcome rather than a defect:

```csharp
if (!Barcode.TryEncode(input, BarcodeSymbology.Ean13, out var pattern, out var error))
    return error;
```

The writers throw `ArgumentException` (or `ArgumentOutOfRangeException`) for a drawing option that is
out of range, and `BarcodeException` for a logo they cannot decode.

### GS1-128

Write each Application Identifier in brackets. They are for reading: the caption shows them, the
symbol does not contain them, and the Function 1 separators are put in for you, exactly where GS1
requires them.

```csharp
var label = Barcode.Encode("(01)09312345678907(17)271231(10)ABC123", BarcodeSymbology.Gs1128);
```

Checked, against the GS1 General Specifications Release 26: the length of every identifier in the
predefined-length table, check digits for `00` to `03` and `410` to `417`, the character set, and the
48-character limit (identifiers and separators included). **Not** checked: whether any other
identifier exists, or the format of its data. Three things to know:

- Brackets are also legal in data, so data containing two to four digits in brackets, such as
  `A(12)B`, is read as the start of a new field. There is no way to write that value.
- GS1 limits the symbol to 165.1 mm including quiet zones. That depends on the size you print it.
- For GS1 content in a QR code, use a GS1 Digital Link URL with `Qr`. FNC1 mode is not supported.

### Limits of the QR encoder

Text outside ASCII is stored as UTF-8 without the marker (ECI) that says so. Current phones and
scanners detect it; an old one may not. The whole value uses one mode, so a mixture of long digit
runs and text can come out slightly larger than the best possible symbol.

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
    WideRatio         = 3,      // 2 or 3 - ITF, ITF-14, Code 39, Codabar; null is 3 for ITF-14, else 2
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
    IncludeBearerBars = true,      // ITF-14 only
    Foreground       = "#000000",  // hex only: "#RRGGBB" or "#RGB"
    Background       = "#FFFFFF",  // null for transparent
};

string svg = BarcodeSvgWriter.Write(pattern, options);
byte[] png = BarcodePngWriter.Write(pattern, options);

BarcodeSvgWriter.Write(pattern, textWriter, options);   // or straight to a TextWriter
BarcodePngWriter.Write(pattern, stream, options);       // or a Stream; both are left open
```

The stream and text writer overloads write synchronously, which an ASP.NET Core response body refuses
by default. In an endpoint, return the bytes instead: `Results.Bytes(png, "image/png")`.

`BarcodeSvgWriter` draws the whole symbol as one `<path>`, with adjacent dark modules merged, so a
typical Code 128 label is about 1 KB. `BarcodePngWriter` emits a 1-bit paletted PNG, the smallest
legal encoding for two colours.

**For print, use SVG.** A raster barcode is locked to the resolution it was generated at, and
resampling it is what makes bars uneven and scanners fail.

### ITF-14

GS1 requires wide bars of at least 2.25 times the narrow ones, and bearer bars wherever they can be
printed, so both are on by default. The bearer bars sit above and below the symbol, two modules
thick, and make the image four modules taller. The sides are left open: GS1 needs them only for
printing plates. For the more compact 2:1 symbol, set `WideRatio = 2` and
`IncludeBearerBars = false`. If you draw the pattern yourself, the bearer bars are yours to add.

## Styling QR codes

QR symbols carry enough error correction to survive decoration, so `BarcodeRenderOptions.QrStyle`
offers module shapes, eye styling, gradient fills and a centre logo. Both writers honour every
option and draw the same picture: the SVG writer emits vector paths, and the PNG writer switches
from 1-bit to anti-aliased 8-bit colour. Leave `QrStyle` null (or all defaults) and nothing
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

The logo decoder handles PNGs of every colour type at up to 8 bits a sample. Interlaced and 16-bit
files, and anything over 16,777,216 pixels, are rejected with a `BarcodeException` asking for a
re-export, and so is a damaged file. The SVG writer embeds the logo as it is, without decoding it, so
only the PNG writer can find those problems. Colour-key transparency (rare, and distinct from an alpha
channel) is ignored.

## Performance

Mean time from a value to a finished result, on .NET 10. Lower is better.

| Task | TFM.Barcodes | Codecrete | QRCoder | ZXing.Net | BarcodeLib |
|---|---|---|---|---|---|
| QR matrix, 59-character URL | 6.8 us | **4.8 us** | 35 us | 261 us | |
| QR matrix, 1,200 characters | 92 us | **67 us** | 1,112 us | 4,839 us | |
| QR to PNG | **27 us** | 37 us | 76 us | | |
| QR to SVG | **19 us** | 53 us | 56 us | | |
| Code 128 to PNG | **9.9 us** | | | | 3,550 us |
| Code 128 to SVG | **2.5 us** | | | 260 us | |

Codecrete is quicker at the QR matrix alone, by 1.4 to 1.5 times, and writes smaller
SVG. Memory use, versions, output sizes and method are in
[docs/benchmarks.md](https://github.com/twofatmonkeys/TFM.Barcodes/blob/master/docs/benchmarks.md).

Everything is static, stateless and safe to call from any thread.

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
  writer, pixel decode, ZXing. All 160 combinations of QR version and error correction level,
  each filled to capacity, are also compared with ZXing's own encoder module by module. These are the
  tests that caught a six-entry transcription error in the Codabar table, and a wrong block count
  that made one QR size unreadable, after every other technique had accepted both.

QR parity is checked harder still: every error-correction block is verified to be a valid
Reed-Solomon codeword by evaluating it at the generator's roots, which tests the parity bytes
against the mathematics of the code rather than against the routine that produced them. The PNG
writer is verified by decoding its output - chunk CRCs, zlib framing, Adler-32 and 1-bit scanline
packing all included.

What is **not** covered: no symbol produced by this library has been read by a physical
scanner. The verification above is thorough about conformance to the specifications and says
nothing about print contrast, substrate or optics.

## Versioning and release

Versions are `1.YY.DDD.N` (major, two-digit year, day-of-year, revision within the day). No
version number lives in the repo: on every push to `master`,
[tag-and-release.yml](https://github.com/twofatmonkeys/TFM.Barcodes/blob/master/.forgejo/workflows/tag-and-release.yml) computes the whole version from the
existing release tags, builds, tests, packs, pushes to nuget.org and the Forgejo feed, creates a
`release/v<version>` branch and a `v<version>` Forgejo release. The only human-edited part is
`VersionMajor` in [Directory.Build.props](https://github.com/twofatmonkeys/TFM.Barcodes/blob/master/Directory.Build.props), bumped only for a breaking
release. See [docs/versioning.md](https://github.com/twofatmonkeys/TFM.Barcodes/blob/master/docs/versioning.md) for the full scheme and
[docs/publishing.md](https://github.com/twofatmonkeys/TFM.Barcodes/blob/master/docs/publishing.md) for feeds and credentials.
