using System.Globalization;

namespace TFM.Barcodes;

/// <summary>
/// Parses CSS-style hex colours. One parser shared by every consumer, so the PNG writer, the SVG
/// writer and option validation all accept exactly the same strings.
/// </summary>
internal static class HexColor
{
    /// <summary>Parses "#RGB", "#RRGGBB", or either form without the "#".</summary>
    /// <exception cref="ArgumentException">The value is not a hex colour.</exception>
    public static (byte R, byte G, byte B) Parse(string value, string paramName = "value")
    {
        var hex = value.StartsWith('#') ? value[1..] : value;

        if (hex.Length == 3)
            hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);

        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            throw new ArgumentException($"'{value}' is not a hex colour like #000000.", paramName);

        return ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
