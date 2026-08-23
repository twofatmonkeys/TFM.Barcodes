namespace TFM.Barcodes;

/// <summary>
/// An encoded symbol: a grid of dark and light modules, plus what a renderer needs to lay it out.
/// </summary>
/// <remarks>
/// <para>
/// <b>The grid excludes quiet zones.</b> <see cref="ModuleCount"/>, <see cref="RowCount"/> and the
/// indexer cover the symbol itself; a renderer adds <see cref="QuietZoneModules"/> on every side.
/// Getting this wrong in either direction is the classic barcode bug - double-counted quiet zones
/// make the symbol too wide, missing ones make it unscannable - so it is stated here rather than
/// left to be inferred.
/// </para>
/// <para>
/// A module is a unit of the symbol, not a length. The renderer chooses how many device units a
/// module is worth; for linear symbologies that is the X-dimension.
/// </para>
/// </remarks>
public sealed class BarcodePattern
{
    private readonly bool[] _modules;

    internal BarcodePattern(BarcodeSymbology symbology, string value, bool[] modules,
        int columns, int rows, string? caption, int quietZoneModules)
    {
        Symbology = symbology;
        Value = value;
        _modules = modules;
        ModuleCount = columns;
        RowCount = rows;
        Caption = caption;
        QuietZoneModules = quietZoneModules;
    }

    /// <summary>The symbology this was encoded as.</summary>
    public BarcodeSymbology Symbology { get; }

    /// <summary>
    /// The value actually encoded, after normalisation - a UPC-A given eleven digits comes back
    /// with its check digit appended, a Codabar without start/stop characters comes back with them.
    /// </summary>
    public string Value { get; }

    /// <summary>True for a two-dimensional symbol (QR), false for a linear one.</summary>
    public bool IsMatrix => RowCount > 1;

    /// <summary>Columns of modules, excluding quiet zones.</summary>
    public int ModuleCount { get; }

    /// <summary>Rows of modules, excluding quiet zones. Always 1 for a linear symbology.</summary>
    public int RowCount { get; }

    /// <summary>
    /// The human-readable text to print with the symbol, already grouped the way the symbology
    /// expects (EAN-13 as "5 901234 123457"). Null when this symbology prints no caption, or when
    /// the caller switched it off.
    /// </summary>
    public string? Caption { get; }

    /// <summary>Modules of clear space this symbology needs on each side of the symbol.</summary>
    public int QuietZoneModules { get; }

    /// <summary>True when the module at this position is dark.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is outside the grid.</exception>
    public bool this[int column, int row]
    {
        get
        {
            if (column < 0 || column >= ModuleCount)
                throw new ArgumentOutOfRangeException(nameof(column), column,
                    $"Column must be between 0 and {ModuleCount - 1}.");
            if (row < 0 || row >= RowCount)
                throw new ArgumentOutOfRangeException(nameof(row), row,
                    $"Row must be between 0 and {RowCount - 1}.");

            return _modules[(row * ModuleCount) + column];
        }
    }

    /// <summary>
    /// The row as a string of '1' (dark) and '0' (light). Test-friendly, and the form every
    /// published symbology reference uses.
    /// </summary>
    public string ToModuleString(int row = 0)
    {
        if (row < 0 || row >= RowCount)
            throw new ArgumentOutOfRangeException(nameof(row), row,
                $"Row must be between 0 and {RowCount - 1}.");

        return string.Create(ModuleCount, (_modules, row, ModuleCount), static (span, state) =>
        {
            var (modules, r, columns) = state;
            for (var i = 0; i < columns; i++)
                span[i] = modules[(r * columns) + i] ? '1' : '0';
        });
    }
}
