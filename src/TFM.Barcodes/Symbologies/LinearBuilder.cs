using System.Text;

namespace TFM.Barcodes.Symbologies;

/// <summary>
/// Assembles a linear symbol from the width tables the published symbology references use, so each
/// encoder reads like its specification rather than like bit manipulation.
/// </summary>
internal sealed class LinearBuilder
{
    private readonly StringBuilder _modules = new();

    /// <summary>
    /// Appends a run-length pattern - "212222" means a 2-module bar, a 1-module space, a 2-module
    /// bar and so on, always starting with a bar. This is the form Code 128, Code 93 and Codabar
    /// tables are published in.
    /// </summary>
    public LinearBuilder AddRuns(string runLengths)
    {
        var dark = true;
        foreach (var digit in runLengths)
        {
            var run = digit - '0';
            _modules.Append(dark ? '1' : '0', run);
            dark = !dark;
        }
        return this;
    }

    /// <summary>
    /// Appends a straight module string of '1' (dark) and '0' (light). This is the form the EAN and
    /// UPC digit tables are published in.
    /// </summary>
    public LinearBuilder AddModules(string modules)
    {
        _modules.Append(modules);
        return this;
    }

    /// <summary>Appends a single run of one colour.</summary>
    public LinearBuilder AddRun(bool dark, int length)
    {
        _modules.Append(dark ? '1' : '0', length);
        return this;
    }

    public int Length => _modules.Length;

    public BarcodePattern Build(BarcodeSymbology symbology, string value, string? caption, int quietZone)
    {
        var columns = _modules.Length;
        var grid = new bool[columns];
        for (var i = 0; i < columns; i++)
            grid[i] = _modules[i] == '1';

        return new BarcodePattern(symbology, value, grid, columns, rows: 1, caption, quietZone);
    }
}
