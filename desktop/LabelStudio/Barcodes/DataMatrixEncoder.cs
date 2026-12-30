using System.Text;

namespace LabelStudio;

internal static class DataMatrixEncoder
{
    internal readonly record struct SymbolSpec(
        int SymbolSize,
        int RegionDataRows,
        int RegionDataCols,
        int RegionsPerSide,
        int DataCodewords,
        int ErrorCodewords,
        int Blocks)
    {
        public int MatrixRows => RegionDataRows * RegionsPerSide;
        public int MatrixCols => RegionDataCols * RegionsPerSide;
    }

    internal static readonly SymbolSpec[] SquareSymbols =
    [
        new(10, 8, 8, 1, 3, 5, 1),
        new(12, 10, 10, 1, 5, 7, 1),
        new(14, 12, 12, 1, 8, 10, 1),
        new(16, 14, 14, 1, 12, 12, 1),
        new(18, 16, 16, 1, 18, 14, 1),
        new(20, 18, 18, 1, 22, 18, 1),
        new(22, 20, 20, 1, 30, 20, 1),
        new(24, 22, 22, 1, 36, 24, 1),
        new(26, 24, 24, 1, 44, 28, 1),
        new(32, 14, 14, 2, 62, 36, 1),
        new(36, 16, 16, 2, 86, 42, 1),
        new(40, 18, 18, 2, 114, 48, 1),
        new(44, 20, 20, 2, 144, 56, 1),
        new(48, 22, 22, 2, 174, 68, 1),
        new(52, 24, 24, 2, 204, 84, 2)
    ];

    public static BarcodeMatrix Encode(string payload)
    {
        if (string.IsNullOrEmpty(payload))
            throw new InvalidDataException("Enter a value for the Data Matrix code.");

        var rawData = EncodeAscii(Encoding.UTF8.GetBytes(payload));
        var spec = SelectSymbol(rawData.Count);
        var dataCodewords = PadCodewords(rawData, spec.DataCodewords);
        var stream = BuildInterleavedStream(dataCodewords, spec);

        int nrow = spec.MatrixRows;
        int ncol = spec.MatrixCols;
        var dataGrid = new bool[nrow, ncol];
        PlaceCodewords(dataGrid, nrow, ncol, stream);

        int size = spec.SymbolSize;
        var modules = new bool[size * size];
        AssembleSymbolWithFinders(modules, dataGrid, spec);

        return new BarcodeMatrix(size, size, modules, 2, true, payload);
    }

    internal static List<byte> EncodeAscii(byte[] bytes)
    {
        var cw = new List<byte>(bytes.Length);
        int i = 0;
        while (i < bytes.Length)
        {
            if (i + 1 < bytes.Length && IsDigit(bytes[i]) && IsDigit(bytes[i + 1]))
            {
                cw.Add((byte)(130 + (bytes[i] - '0') * 10 + (bytes[i + 1] - '0')));
                i += 2;
                continue;
            }

            byte b = bytes[i];
            if (b <= 127)
            {
                cw.Add((byte)(b + 1));
            }
            else
            {
                cw.Add(235);
                cw.Add((byte)(b - 128 + 1));
            }

            i++;
        }

        return cw;
    }

    private static bool IsDigit(byte b) => b is >= (byte)'0' and <= (byte)'9';

    private static SymbolSpec SelectSymbol(int length)
    {
        foreach (var spec in SquareSymbols)
        {
            if (length <= spec.DataCodewords)
                return spec;
        }

        throw new InvalidDataException("Data Matrix payload is too long for a thermal label.");
    }

    private static byte[] PadCodewords(List<byte> rawData, int capacity)
    {
        var cw = new byte[capacity];
        rawData.CopyTo(cw, 0);
        if (rawData.Count < capacity)
        {
            cw[rawData.Count] = 129;
            for (int i = rawData.Count + 1; i < capacity; i++)
            {
                int pos = i + 1;
                int r = ((149 * pos) % 253) + 1;
                int pad = 129 + r;
                if (pad > 254)
                    pad -= 254;
                cw[i] = (byte)pad;
            }
        }

        return cw;
    }

    internal static byte[] BuildInterleavedStream(byte[] dataCodewords, SymbolSpec spec)
    {
        int blocks = spec.Blocks;
        int dataPerBlock = spec.DataCodewords / blocks;
        int ecPerBlock = spec.ErrorCodewords / blocks;

        var dataBlocks = new byte[blocks][];
        var ecBlocks = new byte[blocks][];
        for (int b = 0; b < blocks; b++)
        {
            dataBlocks[b] = new byte[dataPerBlock];
            for (int i = 0; i < dataPerBlock; i++)
                dataBlocks[b][i] = dataCodewords[i * blocks + b];
            ecBlocks[b] = ComputeReedSolomon(dataBlocks[b], ecPerBlock);
        }

        var stream = new byte[spec.DataCodewords + spec.ErrorCodewords];
        for (int i = 0; i < dataPerBlock; i++)
            for (int b = 0; b < blocks; b++)
                stream[i * blocks + b] = dataBlocks[b][i];

        int ecOffset = spec.DataCodewords;
        for (int i = 0; i < ecPerBlock; i++)
            for (int b = 0; b < blocks; b++)
                stream[ecOffset + i * blocks + b] = ecBlocks[b][i];

        return stream;
    }

    internal static (SymbolSpec Spec, byte[] Data, byte[] Stream) EncodeCodewordsForTest(string payload)
    {
        var raw = EncodeAscii(Encoding.UTF8.GetBytes(payload));
        var spec = SelectSymbol(raw.Count);
        var data = PadCodewords(raw, spec.DataCodewords);
        var stream = BuildInterleavedStream(data, spec);
        return (spec, data, stream);
    }

    // GF(256) with primitive polynomial 0x12D (301) and generator roots alpha^1 .. alpha^ecCount.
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
            byte root = GfPow(2, i + 1);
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
        for (int i = 1; i <= degree; i++)
        {
            byte root = GfPow(2, i);
            for (int j = i; j >= 1; j--)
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
                aa ^= 0x2D;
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

    internal static int PlaceCodewords(bool[,] grid, int nrow, int ncol, byte[] stream)
    {
        var placed = new bool[nrow, ncol];

        void Module(int r, int c, byte cw, int bit)
        {
            if (r < 0)
            {
                r += nrow;
                c += 4 - ((nrow + 4) % 8);
            }

            if (c < 0)
            {
                c += ncol;
                r += 4 - ((ncol + 4) % 8);
            }

            placed[r, c] = true;
            grid[r, c] = ((cw >> (8 - bit)) & 1) != 0;
        }

        void Utah(int r, int c, byte cw)
        {
            Module(r - 2, c - 2, cw, 1);
            Module(r - 2, c - 1, cw, 2);
            Module(r - 1, c - 2, cw, 3);
            Module(r - 1, c - 1, cw, 4);
            Module(r - 1, c, cw, 5);
            Module(r, c - 2, cw, 6);
            Module(r, c - 1, cw, 7);
            Module(r, c, cw, 8);
        }

        void Corner1(byte cw)
        {
            Module(nrow - 1, 0, cw, 1);
            Module(nrow - 1, 1, cw, 2);
            Module(nrow - 1, 2, cw, 3);
            Module(0, ncol - 2, cw, 4);
            Module(0, ncol - 1, cw, 5);
            Module(1, ncol - 1, cw, 6);
            Module(2, ncol - 1, cw, 7);
            Module(3, ncol - 1, cw, 8);
        }

        void Corner2(byte cw)
        {
            Module(nrow - 3, 0, cw, 1);
            Module(nrow - 2, 0, cw, 2);
            Module(nrow - 1, 0, cw, 3);
            Module(0, ncol - 4, cw, 4);
            Module(0, ncol - 3, cw, 5);
            Module(0, ncol - 2, cw, 6);
            Module(0, ncol - 1, cw, 7);
            Module(1, ncol - 1, cw, 8);
        }

        void Corner3(byte cw)
        {
            Module(nrow - 3, 0, cw, 1);
            Module(nrow - 2, 0, cw, 2);
            Module(nrow - 1, 0, cw, 3);
            Module(0, ncol - 2, cw, 4);
            Module(0, ncol - 1, cw, 5);
            Module(1, ncol - 1, cw, 6);
            Module(2, ncol - 1, cw, 7);
            Module(3, ncol - 1, cw, 8);
        }

        void Corner4(byte cw)
        {
            Module(nrow - 1, 0, cw, 1);
            Module(nrow - 1, ncol - 1, cw, 2);
            Module(0, ncol - 3, cw, 3);
            Module(0, ncol - 2, cw, 4);
            Module(0, ncol - 1, cw, 5);
            Module(1, ncol - 3, cw, 6);
            Module(1, ncol - 2, cw, 7);
            Module(1, ncol - 1, cw, 8);
        }

        int pos = 0;
        int row = 4;
        int col = 0;
        do
        {
            if (row == nrow && col == 0)
                Corner1(stream[pos++]);
            if (row == nrow - 2 && col == 0 && ncol % 4 != 0)
                Corner2(stream[pos++]);
            if (row == nrow - 2 && col == 0 && ncol % 8 == 4)
                Corner3(stream[pos++]);
            if (row == nrow + 4 && col == 2 && ncol % 8 == 0)
                Corner4(stream[pos++]);

            do
            {
                if (row < nrow && col >= 0 && !placed[row, col])
                    Utah(row, col, stream[pos++]);
                row -= 2;
                col += 2;
            } while (row >= 0 && col < ncol);

            row += 1;
            col += 3;

            do
            {
                if (row >= 0 && col < ncol && !placed[row, col])
                    Utah(row, col, stream[pos++]);
                row += 2;
                col -= 2;
            } while (row < nrow && col >= 0);

            row += 3;
            col += 1;
        } while (row < nrow || col < ncol);

        if (!placed[nrow - 1, ncol - 1])
        {
            grid[nrow - 1, ncol - 1] = true;
            grid[nrow - 2, ncol - 2] = true;
        }

        return pos;
    }

    private static void AssembleSymbolWithFinders(bool[] modules, bool[,] dataGrid, SymbolSpec spec)
    {
        int size = spec.SymbolSize;
        int regR = spec.RegionDataRows + 2;
        int regC = spec.RegionDataCols + 2;

        for (int rr = 0; rr < spec.RegionsPerSide; rr++)
        {
            for (int rc = 0; rc < spec.RegionsPerSide; rc++)
            {
                int top = rr * regR;
                int left = rc * regC;

                for (int c = 0; c < regC; c++)
                {
                    modules[top * size + left + c] = c % 2 == 0;
                    modules[(top + regR - 1) * size + left + c] = true;
                }

                for (int r = 0; r < regR; r++)
                {
                    modules[(top + r) * size + left] = true;
                    modules[(top + r) * size + left + regC - 1] = (regR - 1 - r) % 2 == 0;
                }

                for (int dr = 0; dr < spec.RegionDataRows; dr++)
                {
                    for (int dc = 0; dc < spec.RegionDataCols; dc++)
                    {
                        bool bit = dataGrid[rr * spec.RegionDataRows + dr, rc * spec.RegionDataCols + dc];
                        modules[(top + 1 + dr) * size + left + 1 + dc] = bit;
                    }
                }
            }
        }
    }
}
