# Benchmarks

How `TFM.Barcodes` compares with other .NET barcode libraries, and how to repeat the measurements.

## Method

- BenchmarkDotNet 0.15.8, Release build, .NET 10.0.16 on Windows 11, Intel Core Ultra 7 165H, 32 GB.
  Nothing else running. Each figure is the mean over three processes of seven 100 ms iterations.
- A laptop's clock speed drifts, so treat differences under about 15% as a tie.
- Objects an application would keep are kept: ZXing's writers and every library's options are created
  once, outside the measurement. BarcodeLib's `Barcode` is created for each image, because it holds the
  image and has to be disposed.
- Libraries: Net.Codecrete.QrCodeGenerator 3.2.1, QRCoder 1.10.0, ZXing.Net 0.16.11 and
  BarcodeLib 3.1.5 (the BarcodeStandard project, which draws with SkiaSharp).
- Every library gets the same text. QR is error correction level M throughout, and all four choose the
  same symbol size for all three texts. The PNGs are the same size in pixels.

Differences that could not be removed: Codecrete is told not to raise the error correction level when
there is room, which it does by default. QRCoder and Codecrete draw their SVG in their own way. ZXing
draws Code 128 to SVG at the size requested, with its own quiet zone.

## QR matrix

From text to modules, with no image.

| Text | Library | Mean | Allocated |
|---|---|---|---|
| 9 characters, 21 x 21 | TFM.Barcodes | 3.96 us | 256 B |
| | Codecrete | **2.60 us** | 1,192 B |
| | QRCoder | 13.6 us | 2,368 B |
| | ZXing.Net | 45.1 us | 14,584 B |
| 59 characters, 33 x 33 | TFM.Barcodes | 6.77 us | 352 B |
| | Codecrete | **4.83 us** | 1,840 B |
| | QRCoder | 35.0 us | 3,424 B |
| | ZXing.Net | 261 us | 68,872 B |
| 1,200 characters, 133 x 133 | TFM.Barcodes | 91.9 us | 3,280 B |
| | Codecrete | **67.4 us** | 21,480 B |
| | QRCoder | 1,112 us | 16,040 B |
| | ZXing.Net | 4,839 us | 1,678,568 B |

Codecrete is the quickest here, by 1.4 to 1.5 times.

The 1,200-character figure for `TFM.Barcodes` averages two speeds: about 75 us in most processes and up
to 117 us in some. The difference is how well .NET's profile-guided optimisation does in that process.
With it turned off the time is a steady 85 us.

## Linear modules

| Task | Library | Mean | Allocated |
|---|---|---|---|
| Code 128, 18 characters | TFM.Barcodes | **0.11 us** | 120 B |
| | ZXing.Net | 0.40 us | 960 B |
| EAN-13 | TFM.Barcodes | **0.12 us** | 240 B |
| | ZXing.Net | 0.25 us | 688 B |

## Text to finished image

The 59-character QR code, and the 18-character Code 128, at 4 pixels a module.

| Task | Library | Mean | Allocated | Output |
|---|---|---|---|---|
| QR to PNG | TFM.Barcodes | **27.1 us** | 2.2 KB | 381 bytes |
| | Codecrete | 36.6 us | 7.6 KB | 381 bytes |
| | QRCoder | 76.5 us | 5.2 KB | **369 bytes** |
| QR to SVG | TFM.Barcodes | **19.4 us** | 16.5 KB | 4,047 bytes |
| | Codecrete | 53.2 us | 157.7 KB | **2,517 bytes** |
| | QRCoder | 56.4 us | 25.0 KB | 3,967 bytes |
| Code 128 to PNG | TFM.Barcodes | **9.9 us** | 1.8 KB | **216 bytes** |
| | BarcodeLib | 3,550 us | 42.1 KB | 999 bytes |
| Code 128 to SVG | TFM.Barcodes | **2.5 us** | 4.2 KB | **989 bytes** |
| | ZXing.Net | 260 us | 52.2 KB | 2,928 bytes |

## Styled QR codes

The 59-character text at level H, 8 pixels a module, 424 x 424 pixels. The other libraries do not draw
the same thing, so there is nothing to compare with. Most of the time is compression.

| Output | Mean | Allocated |
|---|---|---|
| Dots, PNG | 1.16 ms | 206 KB |
| Connected, PNG | 1.76 ms | 410 KB |
| Connected, gradient and logo, PNG | 4.96 ms | 805 KB |
| Connected, SVG | 0.27 ms | 239 KB |

## Running them

From `benchmarks/TFM.Barcodes.Benchmarks`:

```powershell
dotnet run -c Release                              # choose from a list
dotnet run -c Release -- --filter '*QrEncode*'     # or LinearEncode, Image, StyledQr
dotnet run -c Release -- sizes                     # output sizes, and proof the QR sizes match
```

The project is not in the solution, so that an advisory against one of the other libraries cannot fail
a build or a release.
