using System.Globalization;
using System.Text;

namespace TFM.Barcodes;

/// <summary>
/// Renders a pattern as SVG. Vector output, so it stays sharp at any size - which is what a printed
/// barcode wants.
/// </summary>
public static class BarcodeSvgWriter
{
    /// <summary>Renders the pattern as a standalone SVG document.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> is null.</exception>
    public static string Write(BarcodePattern pattern, BarcodeRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        var o = options ?? BarcodeRenderOptions.Default;
        o.Validate();

        var layout = new BarcodeLayout(pattern, o);
        var svg = new StringBuilder();

        svg.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" version=\"1.1\" width=\"")
           .Append(Number(layout.Width)).Append("\" height=\"").Append(Number(layout.Height))
           .Append("\" viewBox=\"0 0 ").Append(Number(layout.Width)).Append(' ')
           .Append(Number(layout.Height)).Append("\">");

        if (o.Background is not null)
        {
            svg.Append("<rect width=\"").Append(Number(layout.Width))
               .Append("\" height=\"").Append(Number(layout.Height))
               .Append("\" fill=\"").Append(Escape(o.Background)).Append("\"/>");
        }

        svg.Append("<g fill=\"").Append(Escape(o.Foreground)).Append("\">");

        // One rect per horizontal run of dark modules rather than per module - a Code 128 symbol
        // drops from ~700 rects to ~60, and the output is identical.
        foreach (var run in layout.DarkRuns())
        {
            svg.Append("<rect x=\"").Append(Number(run.X))
               .Append("\" y=\"").Append(Number(run.Y))
               .Append("\" width=\"").Append(Number(run.Width))
               .Append("\" height=\"").Append(Number(run.Height))
               .Append("\"/>");
        }

        svg.Append("</g>");

        if (layout.HasCaption)
        {
            // The caption is centred under the symbol and sized to the caption band, so it scales
            // with the barcode rather than needing its own configuration.
            svg.Append("<text x=\"").Append(Number(layout.Width / 2))
               .Append("\" y=\"").Append(Number(layout.CaptionBaseline))
               .Append("\" text-anchor=\"middle\" font-family=\"monospace\" font-size=\"")
               .Append(Number(layout.CaptionFontSize))
               .Append("\" fill=\"").Append(Escape(o.Foreground)).Append("\">")
               .Append(Escape(pattern.Caption!))
               .Append("</text>");
        }

        svg.Append("</svg>");
        return svg.ToString();
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Escape(string value) => value
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);
}
