using System.Text;

namespace Accommodation.Web.Helpers;

/// <summary>
/// Small QR Code encoder (byte mode, error correction level M, versions 1–10, ISO/IEC 18004) that renders an SVG.
/// Enough for the room labels, which carry a short URL, and it keeps the app free of a third-party package.
/// </summary>
public static class QrCode
{
    private const int MaxVersion = 10;
    // Error-correction codewords per block and number of blocks, level M, versions 1–10.
    private static readonly int[] EccPerBlock = [0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26];
    private static readonly int[] NumBlocks = [0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5];

    /// <summary>SVG markup of the code for <paramref name="text"/> with a quiet zone of <paramref name="border"/> modules.</summary>
    public static string ToSvg(string text, int border = 2, string dark = "#000000", string light = "#ffffff")
    {
        var m = Encode(text);
        var n = m.GetLength(0);
        var size = n + border * 2;
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {size} {size}\" shape-rendering=\"crispEdges\" role=\"img\">");
        sb.Append($"<rect width=\"100%\" height=\"100%\" fill=\"{light}\"/><path fill=\"{dark}\" d=\"");
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
                if (m[y, x]) sb.Append($"M{x + border},{y + border}h1v1h-1z");
        sb.Append("\"/></svg>");
        return sb.ToString();
    }

    /// <summary>The module matrix [row, column]; true = dark.</summary>
    public static bool[,] Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        var version = 1;
        while (version <= MaxVersion && data.Length > DataCapacityBytes(version)) version++;
        if (version > MaxVersion) throw new ArgumentException("Text is too long for a version-10 QR code.", nameof(text));

        // Segment: byte mode indicator, character count, data, terminator, byte alignment, pad bytes.
        var bits = new List<bool>();
        AppendBits(bits, 0b0100, 4);
        AppendBits(bits, data.Length, version < 10 ? 8 : 16);
        foreach (var b in data) AppendBits(bits, b, 8);
        var capacity = DataCodewords(version) * 8;
        AppendBits(bits, 0, Math.Min(4, capacity - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (var pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) AppendBits(bits, pad, 8);
        var codewords = new byte[bits.Count / 8];
        for (var i = 0; i < bits.Count; i++) if (bits[i]) codewords[i >> 3] |= (byte)(1 << (7 - (i & 7)));

        var all = AddErrorCorrection(codewords, version);
        var size = version * 4 + 17;
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];
        DrawFunctionPatterns(version, modules, isFunction);
        DrawCodewords(all, modules, isFunction);

        var bestMask = 0;
        var bestPenalty = long.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(mask, modules, isFunction);
            DrawFormatBits(mask, modules, isFunction);
            var penalty = Penalty(modules);
            if (penalty < bestPenalty) { bestPenalty = penalty; bestMask = mask; }
            ApplyMask(mask, modules, isFunction);   // XOR again: undo
        }
        ApplyMask(bestMask, modules, isFunction);
        DrawFormatBits(bestMask, modules, isFunction);
        return modules;
    }

    // ---- capacities -------------------------------------------------------------------------------

    private static int TotalCodewords(int version)
    {
        var result = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            var numAlign = version / 7 + 2;
            result -= (25 * numAlign - 10) * numAlign - 55;
            if (version >= 7) result -= 36;
        }
        return result / 8;
    }

    private static int DataCodewords(int version) => TotalCodewords(version) - EccPerBlock[version] * NumBlocks[version];

    private static int DataCapacityBytes(int version) => (DataCodewords(version) * 8 - 4 - (version < 10 ? 8 : 16)) / 8;

    // ---- error correction ---------------------------------------------------------------------------

    private static byte[] AddErrorCorrection(byte[] data, int version)
    {
        var numBlocks = NumBlocks[version];
        var blockEcc = EccPerBlock[version];
        var raw = TotalCodewords(version);
        var numShort = numBlocks - raw % numBlocks;
        var shortLen = raw / numBlocks;
        var divisor = ReedSolomonDivisor(blockEcc);

        var blocks = new List<byte[]>();
        var k = 0;
        for (var i = 0; i < numBlocks; i++)
        {
            var datLen = shortLen - blockEcc + (i < numShort ? 0 : 1);
            var dat = data[k..(k + datLen)];
            k += datLen;
            var ecc = ReedSolomonRemainder(dat, divisor);
            var block = new byte[shortLen + 1];
            dat.CopyTo(block, 0);
            ecc.CopyTo(block, shortLen + 1 - blockEcc);
            blocks.Add(block);
        }

        var result = new List<byte>(raw);
        for (var i = 0; i < shortLen + 1; i++)
            for (var j = 0; j < numBlocks; j++)
                if (i != shortLen - blockEcc || j >= numShort) result.Add(blocks[j][i]);
        return result.ToArray();
    }

    private static byte[] ReedSolomonDivisor(int degree)
    {
        var result = new byte[degree];
        result[^1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < degree) result[j] ^= result[j + 1];
            }
            root = Multiply(root, 2);
        }
        return result;
    }

    private static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var b in data)
        {
            var factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (var i = 0; i < result.Length; i++) result[i] ^= Multiply(divisor[i], factor);
        }
        return result;
    }

    private static byte Multiply(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 8) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    // ---- drawing ------------------------------------------------------------------------------------

    private static void DrawFunctionPatterns(int version, bool[,] m, bool[,] f)
    {
        var size = m.GetLength(0);
        for (var i = 0; i < size; i++)
        {
            Set(m, f, 6, i, i % 2 == 0);
            Set(m, f, i, 6, i % 2 == 0);
        }
        DrawFinder(m, f, 3, 3);
        DrawFinder(m, f, size - 4, 3);
        DrawFinder(m, f, 3, size - 4);

        var align = AlignmentPositions(version);
        var last = align.Count - 1;
        for (var i = 0; i < align.Count; i++)
            for (var j = 0; j < align.Count; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == last) || (i == last && j == 0)) continue;
                for (var dy = -2; dy <= 2; dy++)
                    for (var dx = -2; dx <= 2; dx++)
                        Set(m, f, align[i] + dx, align[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

        DrawFormatBits(0, m, f);
        if (version >= 7)
        {
            var rem = version;
            for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            var bits = version << 12 | rem;
            for (var i = 0; i < 18; i++)
            {
                var bit = ((bits >> i) & 1) != 0;
                var a = size - 11 + i % 3;
                var b = i / 3;
                Set(m, f, a, b, bit);
                Set(m, f, b, a, bit);
            }
        }
    }

    private static void DrawFinder(bool[,] m, bool[,] f, int x, int y)
    {
        var size = m.GetLength(0);
        for (var dy = -4; dy <= 4; dy++)
            for (var dx = -4; dx <= 4; dx++)
            {
                var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                var xx = x + dx;
                var yy = y + dy;
                if (xx >= 0 && xx < size && yy >= 0 && yy < size) Set(m, f, xx, yy, dist != 2 && dist != 4);
            }
    }

    private static List<int> AlignmentPositions(int version)
    {
        if (version == 1) return [];
        var size = version * 4 + 17;
        var numAlign = version / 7 + 2;
        var step = (version * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2) * 2;
        var result = new List<int>();
        for (int i = 0, pos = size - 7; i < numAlign - 1; i++, pos -= step) result.Insert(0, pos);
        result.Insert(0, 6);
        return result;
    }

    private static void DrawFormatBits(int mask, bool[,] m, bool[,] f)
    {
        var size = m.GetLength(0);
        var data = 0 << 3 | mask;                   // level M = 00
        var rem = data;
        for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        var bits = (data << 10 | rem) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;

        for (var i = 0; i <= 5; i++) Set(m, f, 8, i, Bit(i));
        Set(m, f, 8, 7, Bit(6));
        Set(m, f, 8, 8, Bit(7));
        Set(m, f, 7, 8, Bit(8));
        for (var i = 9; i < 15; i++) Set(m, f, 14 - i, 8, Bit(i));

        for (var i = 0; i < 8; i++) Set(m, f, size - 1 - i, 8, Bit(i));
        for (var i = 8; i < 15; i++) Set(m, f, 8, size - 15 + i, Bit(i));
        Set(m, f, 8, size - 8, true);               // the dark module
    }

    private static void DrawCodewords(byte[] data, bool[,] m, bool[,] f)
    {
        var size = m.GetLength(0);
        var i = 0;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var vert = 0; vert < size; vert++)
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? size - 1 - vert : vert;
                    if (!f[y, x] && i < data.Length * 8)
                    {
                        m[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
                }
        }
    }

    private static void ApplyMask(int mask, bool[,] m, bool[,] f)
    {
        var size = m.GetLength(0);
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                if (f[y, x]) continue;
                var invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    _ => ((x + y) % 2 + x * y % 3) % 2 == 0
                };
                m[y, x] ^= invert;
            }
    }

    private static void Set(bool[,] m, bool[,] f, int x, int y, bool dark)
    {
        m[y, x] = dark;
        f[y, x] = true;
    }

    private static void AppendBits(List<bool> bits, int value, int count)
    {
        for (var i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
    }

    // ---- mask penalty (ISO 18004 §7.8.3) ------------------------------------------------------------

    private static long Penalty(bool[,] m)
    {
        var size = m.GetLength(0);
        long result = 0;
        for (var y = 0; y < size; y++) result += RunPenalty(x => m[y, x], size);
        for (var x = 0; x < size; x++) result += RunPenalty(y => m[y, x], size);
        for (var y = 0; y < size - 1; y++)
            for (var x = 0; x < size - 1; x++)
                if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) result += 3;
        var dark = 0;
        for (var y = 0; y < size; y++) for (var x = 0; x < size; x++) if (m[y, x]) dark++;
        var total = size * size;
        var k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total;
        result += k * 10;
        return result;
    }

    private static long RunPenalty(Func<int, bool> at, int size)
    {
        long result = 0;
        var runColor = false;
        var runLength = 0;
        for (var i = 0; i < size; i++)
        {
            if (at(i) == runColor)
            {
                runLength++;
                if (runLength == 5) result += 3; else if (runLength > 5) result++;
            }
            else { runColor = at(i); runLength = 1; }
        }
        // Finder-like pattern 1011101 with 4 light modules on one side.
        for (var i = 0; i + 7 <= size; i++)
        {
            if (!(at(i) && !at(i + 1) && at(i + 2) && at(i + 3) && at(i + 4) && !at(i + 5) && at(i + 6))) continue;
            var before = i >= 4 && !at(i - 1) && !at(i - 2) && !at(i - 3) && !at(i - 4);
            var after = i + 10 < size && !at(i + 7) && !at(i + 8) && !at(i + 9) && !at(i + 10);
            if (before || after) result += 40;
        }
        return result;
    }
}
