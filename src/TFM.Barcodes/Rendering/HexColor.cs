using System.Globalization;

namespace TFM.Barcodes;

/// <summary>
/// Parses CSS-style hex colours. One parser shared by every consumer, so the PNG writer, the SVG
/// writer and option validation all accept exactly the same strings.
/// </summary>
internal static class HexColor
{
    /// <summary>Parses "#RGB", "#RRGGBB", or either form without the "#".</summary>
    /// <exception cref="ArgumentException">The value is null or not a hex colour.</exception>
    public static (byte R, byte G, byte B) Parse(string? value, string paramName = "value")
    {
        ArgumentNullException.ThrowIfNull(value, paramName);

        var hex = value.AsSpan(value.StartsWith('#') ? 1 : 0);

        // AllowHexSpecifier rather than HexNumber, which would let spaces through.
        if (hex.Length is not (3 or 6)
            || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            throw new ArgumentException($"'{value}' is not a hex colour like #000000.", paramName);

        // Each digit of the short form stands for a doubled pair, and 0xN * 17 is 0xNN.
        return hex.Length == 3
            ? ((byte)((rgb >> 8) * 17), (byte)(((rgb >> 4) & 0xF) * 17), (byte)((rgb & 0xF) * 17))
            : ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    /// <summary>The colour as "#RRGGBB", the form SVG needs. One already in that form is unchanged.</summary>
    public static string Normalise(string value)
    {
        var (r, g, b) = Parse(value);
        return value.Length == 7 ? value : $"#{r:X2}{g:X2}{b:X2}";
    }
}
