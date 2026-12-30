namespace TFM.Barcodes.Symbologies;

/// <summary>A short run of modules, packed with the first module in the lowest bit.</summary>
/// <remarks>
/// The encoders keep their width tables as the strings the specifications publish, so they can be
/// checked against the page, and convert them to this form once.
/// </remarks>
internal readonly record struct ModuleSequence(uint Bits, int Length)
{
    /// <summary>
    /// From run lengths - "212222" means a 2-module bar, a 1-module space and so on, always
    /// starting with a bar. Code 128 and Code 93 are published this way.
    /// </summary>
    public static ModuleSequence FromRuns(string runLengths)
    {
        uint bits = 0;
        var length = 0;
        for (var i = 0; i < runLengths.Length; i++)
        {
            var run = runLengths[i] - '0';
            if (i % 2 == 0)
                bits |= ((1u << run) - 1) << length;
            length += run;
        }
        return new ModuleSequence(bits, length);
    }

    /// <summary>
    /// From narrow (n) and wide (w) elements, starting with a bar. Code 39, Codabar and
    /// Interleaved 2 of 5 are published this way.
    /// </summary>
    public static ModuleSequence FromElements(string elements, int wide) =>
        FromRuns(elements.Replace('n', '1').Replace('w', (char)('0' + wide)));

    /// <summary>From modules, '1' dark and '0' light. EAN and UPC are published this way.</summary>
    public static ModuleSequence FromModules(string modules)
    {
        uint bits = 0;
        for (var i = 0; i < modules.Length; i++)
            bits |= (uint)(modules[i] - '0') << i;
        return new ModuleSequence(bits, modules.Length);
    }

    public static ModuleSequence[] AllFromRuns(string[] table) => Array.ConvertAll(table, FromRuns);

    public static ModuleSequence[] AllFromModules(string[] table) => Array.ConvertAll(table, FromModules);

    /// <summary>The same table at both supported wide ratios, indexed by the ratio.</summary>
    public static ModuleSequence[][] AllFromElements(string[] table) =>
    [
        [], [],
        Array.ConvertAll(table, elements => FromElements(elements, 2)),
        Array.ConvertAll(table, elements => FromElements(elements, 3)),
    ];
}

/// <summary>Assembles a linear symbol from module sequences.</summary>
internal ref struct LinearBuilder(int expectedModules)
{
    private ulong[] _words = new ulong[ModuleBits.WordsFor(expectedModules)];
    private int _length;

    public void Add(ModuleSequence modules)
    {
        var word = _length >> 6;
        var shift = _length & 63;
        _length += modules.Length;

        if (ModuleBits.WordsFor(_length) > _words.Length)
            Array.Resize(ref _words, Math.Max(_words.Length * 2, ModuleBits.WordsFor(_length)));

        _words[word] |= (ulong)modules.Bits << shift;
        if (shift + modules.Length > 64)
            _words[word + 1] = (ulong)modules.Bits >> (64 - shift);
    }

    /// <summary>One light module, the gap between characters in Code 39 and Codabar.</summary>
    public void AddGap() => Add(new ModuleSequence(0, 1));

    public readonly BarcodePattern Build(BarcodeSymbology symbology, string value, string? caption, int quietZone) =>
        new(symbology, value, _words, _length, 1, caption, quietZone);
}
