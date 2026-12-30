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
    private readonly ulong[] _rows;
    private readonly int _wordsPerRow;

    /// <summary>Takes ownership of <paramref name="rows"/>, packed as <see cref="ModuleBits"/> describes.</summary>
    internal BarcodePattern(BarcodeSymbology symbology, string value, ulong[] rows,
        int columns, int rowCount, string? caption, int quietZoneModules)
    {
        Symbology = symbology;
        Value = value;
        _rows = rows;
        _wordsPerRow = ModuleBits.WordsFor(columns);
        ModuleCount = columns;
        RowCount = rowCount;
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

            return ModuleBits.Get(Row(row), column);
        }
    }

    /// <summary>One row, packed as <see cref="ModuleBits"/> describes.</summary>
    internal ReadOnlySpan<ulong> Row(int row) => _rows.AsSpan(row * _wordsPerRow, _wordsPerRow);

    /// <summary>
    /// The row as a string of '1' (dark) and '0' (light), the form every published symbology
    /// reference uses. For the tests.
    /// </summary>
    internal string ToModuleString(int row = 0) => string.Create(ModuleCount, (Pattern: this, row), static (span, state) =>
    {
        var bits = state.Pattern.Row(state.row);
        for (var i = 0; i < span.Length; i++)
            span[i] = ModuleBits.Get(bits, i) ? '1' : '0';
    });

    /// <summary>
    /// The symbology and size, for logs. The value is left out on purpose: QR content is often a
    /// link with a token in it or a Wi-Fi password.
    /// </summary>
    public override string ToString() => IsMatrix
        ? $"{Symbology} {ModuleCount}x{RowCount}, quiet zone {QuietZoneModules}"
        : $"{Symbology} {ModuleCount} modules, quiet zone {QuietZoneModules}";
}
