using System.Text;

namespace LabelStudio;

internal static class QrCodeEncoder
{
    private const string AlphanumericAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    internal readonly record struct VersionSpec(
        int Version,
        int TotalCodewords,
        int EcPerBlock,
        int G1Blocks,
        int G1Data,
        int G2Blocks,
        int G2Data,
        int RemainderBits,
        int[] AlignmentCenters)
    {
        public int DataCodewords => G1Blocks * G1Data + G2Blocks * G2Data;
    }

    // ISO/IEC 18004 Error Correction Level M, Versions 1..20.
    internal static readonly VersionSpec[] VersionsM =
    [
        new(1, 26, 10, 1, 16, 0, 0, 0, []),
        new(2, 44, 16, 1, 28, 0, 0, 7, [6, 18]),
        new(3, 70, 26, 1, 44, 0, 0, 7, [6, 22]),
        new(4, 100, 18, 2, 32, 0, 0, 7, [6, 26]),
        new(5, 134, 24, 2, 43, 0, 0, 7, [6, 30]),
        new(6, 172, 16, 4, 27, 0, 0, 7, [6, 34]),
        new(7, 196, 18, 4, 31, 0, 0, 0, [6, 22, 38]),
        new(8, 242, 22, 2, 38, 2, 39, 0, [6, 24, 42]),
        new(9, 292, 22, 3, 36, 2, 37, 0, [6, 26, 46]),
        new(10, 346, 26, 4, 43, 1, 44, 0, [6, 28, 50]),
        new(11, 404, 30, 1, 50, 4, 51, 0, [6, 30, 54]),
        new(12, 466, 22, 6, 36, 2, 37, 0, [6, 32, 58]),
        new(13, 532, 22, 8, 37, 1, 38, 0, [6, 34, 62]),
        new(14, 581, 24, 4, 40, 5, 41, 3, [6, 26, 46, 66]),
        new(15, 655, 24, 5, 41, 5, 42, 3, [6, 26, 48, 70]),
        new(16, 733, 28, 7, 45, 3, 46, 3, [6, 26, 50, 74]),
        new(17, 815, 28, 10, 46, 1, 47, 3, [6, 30, 54, 78]),
        new(18, 901, 26, 9, 43, 4, 44, 3, [6, 30, 56, 82]),
        new(19, 991, 26, 3, 44, 11, 45, 3, [6, 30, 58, 86]),
        new(20, 1085, 26, 3, 41, 13, 42, 3, [6, 34, 62, 90])
    ];

    private enum Mode
    {
        Numeric = 1, Alphanumeric = 2, Byte = 4
    }

    public static BarcodeMatrix Encode(string payload)
    {
        if (string.IsNullOrEmpty(payload))
            throw new InvalidDataException("Enter a value for the QR code.");

        var (mode, utf8) = DetectMode(payload);
        var spec = SelectVersion(mode, payload.Length, utf8.Length);
        var dataCodewords = BuildDataCodewords(mode, payload, utf8, spec);
        var streamBits = BuildFinalBitstream(dataCodewords, spec);

        int size = spec.Version * 4 + 17;
        var modules = new bool[size * size];
        var isFunction = new bool[size * size];

        PlaceFunctionPatterns(modules, isFunction, spec, size);
        PlaceDataBits(modules, isFunction, streamBits, size);

        int bestMask = 0;
        int bestPenalty = int.MaxValue;
        var candidate = new bool[size * size];
        for (int mask = 0; mask < 8; mask++)
        {
            Array.Copy(modules, candidate, modules.Length);
            ApplyMask(candidate, isFunction, size, mask);
            WriteFormatInfo(candidate, size, mask);
            int penalty = EvaluatePenalty(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = mask;
            }
        }

        ApplyMask(modules, isFunction, size, bestMask);
        WriteFormatInfo(modules, size, bestMask);
        return new BarcodeMatrix(size, size, modules, 4, true, payload);
    }

    private static (Mode Mode, byte[] Utf8) DetectMode(string payload)
    {
        bool allNumeric = true;
        bool allAlpha = true;
        foreach (var ch in payload)
        {
            if (ch is < '0' or > '9')
                allNumeric = false;
            if (!AlphanumericAlphabet.Contains(ch))
            {
                allAlpha = false;
                break;
            }
        }

        if (allNumeric)
            return (Mode.Numeric, []);
        if (allAlpha)
            return (Mode.Alphanumeric, []);
        return (Mode.Byte, Encoding.UTF8.GetBytes(payload));
    }

    private static int CharacterCountBits(Mode mode, int version) => (mode, version >= 10) switch
    {
        (Mode.Numeric, false) => 10,
        (Mode.Numeric, true) => 12,
        (Mode.Alphanumeric, false) => 9,
        (Mode.Alphanumeric, true) => 11,
        (Mode.Byte, false) => 8,
        (Mode.Byte, true) => 16,
        _ => 8
    };

    private static int RequiredBits(Mode mode, int charCount, int byteCount, int version)
    {
        int header = 4 + CharacterCountBits(mode, version);
        return mode switch
        {
            Mode.Numeric => header + (charCount / 3) * 10 + (charCount % 3 == 2 ? 7 : charCount % 3 == 1 ? 4 : 0),
            Mode.Alphanumeric => header + (charCount / 2) * 11 + (charCount % 2 == 1 ? 6 : 0),
            _ => header + byteCount * 8
        };
    }

    private static VersionSpec SelectVersion(Mode mode, int charCount, int byteCount)
    {
        foreach (var spec in VersionsM)
        {
            if (RequiredBits(mode, charCount, byteCount, spec.Version) <= spec.DataCodewords * 8)
                return spec;
        }

        throw new InvalidDataException("QR payload is too long for a thermal label.");
    }

    private static byte[] BuildDataCodewords(Mode mode, string payload, byte[] utf8, VersionSpec spec)
    {
        var bits = new List<bool>(spec.DataCodewords * 8);
        AppendBits(bits, (int)mode, 4);
        int count = mode == Mode.Byte ? utf8.Length : payload.Length;
        AppendBits(bits, count, CharacterCountBits(mode, spec.Version));

        if (mode == Mode.Numeric)
        {
            for (int i = 0; i < payload.Length; i += 3)
            {
                int len = Math.Min(3, payload.Length - i);
                int val = 0;
                for (int k = 0; k < len; k++)
                    val = val * 10 + (payload[i + k] - '0');
                AppendBits(bits, val, len == 3 ? 10 : len == 2 ? 7 : 4);
            }
        }
        else if (mode == Mode.Alphanumeric)
        {
            for (int i = 0; i < payload.Length; i += 2)
            {
                int a = AlphanumericAlphabet.IndexOf(payload[i]);
                if (i + 1 < payload.Length)
                {
                    int b = AlphanumericAlphabet.IndexOf(payload[i + 1]);
                    AppendBits(bits, a * 45 + b, 11);
                }
                else
                {
                    AppendBits(bits, a, 6);
                }
            }
        }
        else
        {
            foreach (var b in utf8)
                AppendBits(bits, b, 8);
        }

        int capBits = spec.DataCodewords * 8;
        int terminator = Math.Min(4, capBits - bits.Count);
        for (int i = 0; i < terminator; i++)
            bits.Add(false);
        while (bits.Count % 8 != 0)
            bits.Add(false);

        var codewords = new byte[spec.DataCodewords];
        for (int i = 0; i < bits.Count / 8; i++)
        {
            int val = 0;
            for (int b = 0; b < 8; b++)
                val = (val << 1) | (bits[i * 8 + b] ? 1 : 0);
            codewords[i] = (byte)val;
        }

        bool alt = true;
        for (int i = bits.Count / 8; i < codewords.Length; i++)
        {
            codewords[i] = alt ? (byte)0xEC : (byte)0x11;
            alt = !alt;
        }

        return codewords;
    }

    private static List<bool> BuildFinalBitstream(byte[] dataCodewords, VersionSpec spec)
    {
        var blocks = SplitAndComputeEc(dataCodewords, spec);
        var stream = new List<bool>(spec.TotalCodewords * 8 + spec.RemainderBits);

        int maxData = Math.Max(spec.G1Data, spec.G2Data);
        for (int i = 0; i < maxData; i++)
        {
            foreach (var (data, _) in blocks)
            {
                if (i < data.Length)
                    AppendBits(stream, data[i], 8);
            }
        }

        for (int i = 0; i < spec.EcPerBlock; i++)
        {
            foreach (var (_, ec) in blocks)
                AppendBits(stream, ec[i], 8);
        }

        for (int i = 0; i < spec.RemainderBits; i++)
            stream.Add(false);
        return stream;
    }

    internal static List<(byte[] Data, byte[] Ec)> SplitAndComputeEc(byte[] dataCodewords, VersionSpec spec)
    {
        var blocks = new List<(byte[] Data, byte[] Ec)>(spec.G1Blocks + spec.G2Blocks);
        int offset = 0;
        for (int b = 0; b < spec.G1Blocks; b++)
        {
            var chunk = dataCodewords.AsSpan(offset, spec.G1Data).ToArray();
            blocks.Add((chunk, ComputeReedSolomon(chunk, spec.EcPerBlock)));
            offset += spec.G1Data;
        }

        for (int b = 0; b < spec.G2Blocks; b++)
        {
            var chunk = dataCodewords.AsSpan(offset, spec.G2Data).ToArray();
            blocks.Add((chunk, ComputeReedSolomon(chunk, spec.EcPerBlock)));
            offset += spec.G2Data;
        }

        return blocks;
    }

    internal static List<(byte[] Data, byte[] Ec)> EncodeBlocksForTest(string payload)
    {
        var (mode, utf8) = DetectMode(payload);
        var spec = SelectVersion(mode, payload.Length, utf8.Length);
        var data = BuildDataCodewords(mode, payload, utf8, spec);
        return SplitAndComputeEc(data, spec);
    }

    // GF(256) with primitive polynomial 0x11D and generator roots alpha^0 .. alpha^(ecCount - 1).
    internal static byte[] ComputeReedSolomon(byte[] data, int ecCount)
    {
        var gen = BuildGenerator(ecCount);
        var rem = new byte[ecCount];
        foreach (var d in data)
        {
            byte factor = (byte)(d ^ rem[0]);
            Buffer.BlockCopy(rem, 1, rem, 0, ecCount - 1);
            rem[ecCount - 1] = 0;
            if (factor == 0)
                continue;
            for (int i = 0; i < ecCount; i++)
                rem[i] ^= GfMul(gen[i + 1], factor);
        }

        return rem;
    }

    internal static byte[] EvaluateSyndrome(byte[] data, byte[] ec)
    {
        var codeword = new byte[data.Length + ec.Length];
        data.CopyTo(codeword, 0);
        ec.CopyTo(codeword, data.Length);
        var syndromes = new byte[ec.Length];
        for (int i = 0; i < ec.Length; i++)
        {
            byte root = GfPow(2, i);
            byte sum = 0;
            foreach (var c in codeword)
                sum = (byte)(GfMul(sum, root) ^ c);
            syndromes[i] = sum;
        }

        return syndromes;
    }

    private static byte[] BuildGenerator(int degree)
    {
        var g = new byte[degree + 1];
        g[0] = 1;
        for (int i = 0; i < degree; i++)
        {
            byte root = GfPow(2, i);
            for (int j = i + 1; j >= 1; j--)
                g[j] = (byte)(g[j] ^ GfMul(g[j - 1], root));
        }

        return g;
    }

    private static byte GfMul(byte a, byte b)
    {
        int res = 0;
        int aa = a;
        int bb = b;
        for (int i = 0; i < 8; i++)
        {
            if ((bb & 1) != 0)
                res ^= aa;
            bool hi = (aa & 0x80) != 0;
            aa = (aa << 1) & 0xFF;
            if (hi)
                aa ^= 0x1D;
            bb >>= 1;
        }

        return (byte)res;
    }

    private static byte GfPow(byte baseVal, int exp)
    {
        byte result = 1;
        for (int i = 0; i < exp; i++)
            result = GfMul(result, baseVal);
        return result;
    }

    private static void PlaceFunctionPatterns(bool[] m, bool[] f, VersionSpec spec, int size)
    {
        void Set(int r, int c, bool dark)
        {
            if ((uint)r >= (uint)size || (uint)c >= (uint)size)
                return;
            m[r * size + c] = dark;
            f[r * size + c] = true;
        }

        void PlaceFinder(int r0, int c0)
        {
            for (int dr = -1; dr <= 7; dr++)
            {
                for (int dc = -1; dc <= 7; dc++)
                {
                    bool dark = dr >= 0 && dr <= 6 && dc >= 0 && dc <= 6 &&
                                (dr is 0 or 6 || dc is 0 or 6 || (dr is >= 2 and <= 4 && dc is >= 2 and <= 4));
                    Set(r0 + dr, c0 + dc, dark);
                }
            }
        }

        PlaceFinder(0, 0);
        PlaceFinder(0, size - 7);
        PlaceFinder(size - 7, 0);

        for (int i = 8; i < size - 8; i++)
        {
            bool dark = i % 2 == 0;
            Set(6, i, dark);
            Set(i, 6, dark);
        }

        Set(4 * spec.Version + 9, 8, true);

        var centers = spec.AlignmentCenters;
        foreach (int cr in centers)
        {
            foreach (int cc in centers)
            {
                if ((cr <= 8 && cc <= 8) || (cr <= 8 && cc >= size - 9) || (cr >= size - 9 && cc <= 8))
                    continue;
                for (int dr = -2; dr <= 2; dr++)
                {
                    for (int dc = -2; dc <= 2; dc++)
                        Set(cr + dr, cc + dc, Math.Abs(dr) == 2 || Math.Abs(dc) == 2 || (dr == 0 && dc == 0));
                }
            }
        }

        // Reserve format information areas (populated after mask selection).
        for (int i = 0; i <= 8; i++)
        {
            if (i != 6)
            {
                Set(8, i, false);
                Set(i, 8, false);
            }
        }

        for (int i = 0; i < 8; i++)
            Set(8, size - 1 - i, false);
        for (int i = 0; i < 7; i++)
            Set(size - 1 - i, 8, false);

        if (spec.Version >= 7)
        {
            int vbits = ComputeBch(spec.Version, 12, 0x1F25);
            for (int i = 0; i < 18; i++)
            {
                bool dark = ((vbits >> i) & 1) != 0;
                int a = i / 3;
                int b = size - 11 + i % 3;
                Set(a, b, dark);
                Set(b, a, dark);
            }
        }
    }

    private static void PlaceDataBits(bool[] m, bool[] f, List<bool> bits, int size)
    {
        int bitIndex = 0;
        bool upward = true;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
                right = 5;
            for (int step = 0; step < size; step++)
            {
                int r = upward ? size - 1 - step : step;
                for (int dx = 0; dx < 2; dx++)
                {
                    int c = right - dx;
                    if (f[r * size + c])
                        continue;
                    m[r * size + c] = bitIndex < bits.Count && bits[bitIndex];
                    bitIndex++;
                }
            }

            upward = !upward;
        }
    }

    private static void ApplyMask(bool[] m, bool[] f, int size, int mask)
    {
        for (int r = 0; r < size; r++)
        {
            for (int c = 0; c < size; c++)
            {
                if (f[r * size + c])
                    continue;
                bool flip = mask switch
                {
                    0 => (r + c) % 2 == 0,
                    1 => r % 2 == 0,
                    2 => c % 3 == 0,
                    3 => (r + c) % 3 == 0,
                    4 => (r / 2 + c / 3) % 2 == 0,
                    5 => (r * c) % 2 + (r * c) % 3 == 0,
                    6 => ((r * c) % 2 + (r * c) % 3) % 2 == 0,
                    _ => ((r + c) % 2 + (r * c) % 3) % 2 == 0
                };
                if (flip)
                    m[r * size + c] = !m[r * size + c];
            }
        }
    }

    private static void WriteFormatInfo(bool[] m, int size, int mask)
    {
        // Level M indicator = 0b00.
        int data = mask & 0x7;
        int format = ComputeBch(data, 10, 0x537) ^ 0x5412;

        bool Bit(int idx) => ((format >> idx) & 1) != 0;

        for (int i = 0; i <= 5; i++)
            m[8 * size + i] = Bit(14 - i);
        m[8 * size + 7] = Bit(8);
        m[8 * size + 8] = Bit(7);
        m[7 * size + 8] = Bit(6);
        for (int i = 0; i <= 5; i++)
            m[(5 - i) * size + 8] = Bit(5 - i);

        for (int i = 0; i <= 6; i++)
            m[(size - 1 - i) * size + 8] = Bit(14 - i);
        for (int i = 0; i <= 7; i++)
            m[8 * size + (size - 8 + i)] = Bit(7 - i);
    }

    private static int ComputeBch(int data, int shift, int generator)
    {
        int d = data << shift;
        int genBits = 31 - int.LeadingZeroCount(generator);
        while (31 - int.LeadingZeroCount(d) >= genBits)
        {
            int top = 31 - int.LeadingZeroCount(d);
            d ^= generator << (top - genBits);
        }

        return (data << shift) | d;
    }

    private static int EvaluatePenalty(bool[] m, int size)
    {
        int penalty = 0;

        // Rule 1: 5+ consecutive same-color modules in rows and columns.
        for (int r = 0; r < size; r++)
        {
            int runLen = 1;
            bool runColor = m[r * size];
            for (int c = 1; c < size; c++)
            {
                bool cur = m[r * size + c];
                if (cur == runColor)
                    runLen++;
                else
                {
                    if (runLen >= 5)
                        penalty += 3 + (runLen - 5);
                    runColor = cur;
                    runLen = 1;
                }
            }

            if (runLen >= 5)
                penalty += 3 + (runLen - 5);
        }

        for (int c = 0; c < size; c++)
        {
            int runLen = 1;
            bool runColor = m[c];
            for (int r = 1; r < size; r++)
            {
                bool cur = m[r * size + c];
                if (cur == runColor)
                    runLen++;
                else
                {
                    if (runLen >= 5)
                        penalty += 3 + (runLen - 5);
                    runColor = cur;
                    runLen = 1;
                }
            }

            if (runLen >= 5)
                penalty += 3 + (runLen - 5);
        }

        // Rule 2: 2x2 same-color blocks.
        for (int r = 0; r < size - 1; r++)
        {
            for (int c = 0; c < size - 1; c++)
            {
                bool v = m[r * size + c];
                if (m[r * size + c + 1] == v && m[(r + 1) * size + c] == v && m[(r + 1) * size + c + 1] == v)
                    penalty += 3;
            }
        }

        // Rule 3: finder-like 1:1:3:1:1 patterns with 4 light modules on either side.
        bool MatchesFinderPattern(Func<int, bool> at, int start)
        {
            bool[] p = [true, false, true, true, true, false, true];
            for (int i = 0; i < 7; i++)
                if (at(start + i) != p[i])
                    return false;
            bool leftWhite = start >= 4 && !at(start - 1) && !at(start - 2) && !at(start - 3) && !at(start - 4);
            bool rightWhite = start + 10 < size && !at(start + 7) && !at(start + 8) && !at(start + 9) && !at(start + 10);
            return leftWhite || rightWhite;
        }

        for (int r = 0; r < size; r++)
        {
            int rowBase = r * size;
            for (int c = 0; c <= size - 7; c++)
                if (MatchesFinderPattern(idx => m[rowBase + idx], c))
                    penalty += 40;
        }

        for (int c = 0; c < size; c++)
        {
            int col = c;
            for (int r = 0; r <= size - 7; r++)
                if (MatchesFinderPattern(idx => m[idx * size + col], r))
                    penalty += 40;
        }

        // Rule 4: dark module proportion deviation from 50%.
        int dark = 0;
        foreach (var cell in m)
            if (cell)
                dark++;
        int percent = dark * 100 / m.Length;
        int prev5 = Math.Abs(percent / 5 * 5 - 50) / 5;
        int next5 = Math.Abs((percent / 5 * 5 + 5) - 50) / 5;
        penalty += Math.Min(prev5, next5) * 10;

        return penalty;
    }

    private static void AppendBits(List<bool> target, int value, int bitCount)
    {
        for (int i = bitCount - 1; i >= 0; i--)
            target.Add(((value >> i) & 1) != 0);
    }
}
