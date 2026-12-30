using System.Reflection;

namespace TFM.Barcodes.Tests;

/// <summary>
/// Pins everything the package exposes. A failure here is not necessarily a mistake, but it is a
/// decision: anything added can never be taken away again without a new major version.
/// </summary>
public class PublicSurfaceTests
{
    [Fact]
    public void The_public_surface_is_exactly_this()
    {
        const string expected = """
            Barcode: Encode(String BarcodeSymbology BarcodeOptions?), TryEncode(String BarcodeSymbology BarcodePattern& String& BarcodeOptions?)
            BarcodeException:
            BarcodeOptions: .ctor(), AppendChecksum, IncludeCaption, QrErrorCorrection, QrVersion, QuietZoneModules, WideRatio
            BarcodePattern: Caption, IsMatrix, Item, ModuleCount, QuietZoneModules, RowCount, Symbology, ToString(), Value
            BarcodePngWriter: Write(BarcodePattern BarcodeRenderOptions?), Write(BarcodePattern Stream BarcodeRenderOptions?)
            BarcodeRenderOptions: .ctor(), Background, BarHeight, Foreground, IncludeBearerBars, IncludeCaption, IncludeQuietZone, ModuleSize, QrStyle
            BarcodeSvgWriter: Write(BarcodePattern BarcodeRenderOptions?), Write(BarcodePattern TextWriter BarcodeRenderOptions?)
            BarcodeSymbology: Code128=0, Code39=1, Code93=2, Ean13=3, Ean8=4, UpcA=5, UpcE=6, Itf=7, Itf14=8, Codabar=9, Qr=10, Gs1128=11
            QrErrorCorrection: L=0, M=1, Q=2, H=3
            QrEyeShape: Square=0, Rounded=1, Circle=2
            QrGradient: .ctor(), AngleDegrees, EndColor, Kind, StartColor
            QrGradientKind: Linear=0, Radial=1
            QrLogo: .ctor(), Knockout, KnockoutPaddingModules, Png, SizeFraction
            QrModuleShape: Square=0, Rounded=1, Dot=2, Connected=3
            QrStyleOptions: .ctor(), CornerRadius, DotScale, EyeBallColor, EyeBallShape, EyeFrameColor, EyeFrameShape, Gradient, Logo, ModuleShape
            """;

        var actual = string.Join('\n', typeof(Barcode).Assembly.GetExportedTypes()
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => $"{t.Name}: {string.Join(", ", Members(t))}".TrimEnd()));

        Assert.Equal(expected.ReplaceLineEndings("\n"), actual);
    }

    private static IEnumerable<string> Members(Type type)
    {
        const BindingFlags Declared =
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        // Enum values are part of the contract as well: they get stored.
        if (type.IsEnum)
            return Enum.GetValuesAsUnderlyingType(type).Cast<int>().Select(v => $"{Enum.GetName(type, v)}={v}");

        return type.GetMembers(Declared)
            .Where(m => m is not MethodInfo { IsSpecialName: true })
            .Select(m => m is MethodBase method
                ? $"{m.Name}({string.Join(' ', method.GetParameters().Select(p => p.ParameterType.Name + (p.IsOptional ? "?" : "")))})"
                : m.Name)
            .Order(StringComparer.Ordinal);
    }
}
