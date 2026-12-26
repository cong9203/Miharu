namespace Miharu.Core.Sorting;

/// <summary>
/// Compares strings using natural numeric ordering (for example, <c>Ch 2</c> before <c>Ch 10</c>
/// and <c>Vol 1 Ch 1.5</c> before <c>Vol 1 Ch 2</c>) without integer overflow.
/// </summary>
public sealed class NaturalStringComparer : IComparer<string?>
{
    private readonly bool _ignoreCase;

    private NaturalStringComparer(bool ignoreCase)
    {
        _ignoreCase = ignoreCase;
    }

    /// <summary>
    /// Gets a case-insensitive natural string comparer.
    /// </summary>
    public static NaturalStringComparer OrdinalIgnoreCase { get; } = new(ignoreCase: true);

    /// <summary>
    /// Gets a case-sensitive natural string comparer.
    /// </summary>
    public static NaturalStringComparer Ordinal { get; } = new(ignoreCase: false);

    /// <inheritdoc />
    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var spanX = x.AsSpan();
        var spanY = y.AsSpan();
        var ix = 0;
        var iy = 0;
        var leadingZeroTieBreaker = 0;

        while (ix < spanX.Length && iy < spanY.Length)
        {
            var cx = spanX[ix];
            var cy = spanY[iy];

            if (IsAsciiDigit(cx) && IsAsciiDigit(cy))
            {
                var startX = ix;
                while (ix < spanX.Length && IsAsciiDigit(spanX[ix]))
                {
                    ix++;
                }

                var startY = iy;
                while (iy < spanY.Length && IsAsciiDigit(spanY[iy]))
                {
                    iy++;
                }

                var runX = spanX[startX..ix];
                var runY = spanY[startY..iy];

                var numComparison = CompareNumericRuns(runX, runY);
                if (numComparison != 0)
                {
                    return numComparison;
                }

                if (leadingZeroTieBreaker == 0 && runX.Length != runY.Length)
                {
                    leadingZeroTieBreaker = runX.Length.CompareTo(runY.Length);
                }

                continue;
            }

            var charComparison = CompareChars(cx, cy);
            if (charComparison != 0)
            {
                return charComparison;
            }

            ix++;
            iy++;
        }

        var remainingX = spanX.Length - ix;
        var remainingY = spanY.Length - iy;
        if (remainingX != remainingY)
        {
            return remainingX.CompareTo(remainingY);
        }

        return leadingZeroTieBreaker;
    }

    private int CompareChars(char x, char y)
    {
        if (!_ignoreCase)
        {
            return x.CompareTo(y);
        }

        if (x == y)
        {
            return 0;
        }

        return char.ToUpperInvariant(x).CompareTo(char.ToUpperInvariant(y));
    }

    private static int CompareNumericRuns(ReadOnlySpan<char> x, ReadOnlySpan<char> y)
    {
        var sigX = TrimLeadingZeros(x);
        var sigY = TrimLeadingZeros(y);

        if (sigX.Length != sigY.Length)
        {
            return sigX.Length.CompareTo(sigY.Length);
        }

        for (var i = 0; i < sigX.Length; i++)
        {
            var diff = sigX[i].CompareTo(sigY[i]);
            if (diff != 0)
            {
                return diff;
            }
        }

        return 0;
    }

    private static ReadOnlySpan<char> TrimLeadingZeros(ReadOnlySpan<char> digits)
    {
        var i = 0;
        while (i < digits.Length && digits[i] == '0')
        {
            i++;
        }

        return digits[i..];
    }

    private static bool IsAsciiDigit(char c) => (uint)(c - '0') <= 9u;
}
