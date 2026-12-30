namespace LabelStudio;

internal static class LinearBarcodes
{
    private static readonly string[] Code128Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112"
    ];

    private static readonly Dictionary<char, string> Code39Patterns = new()
    {
        ['0'] = "nnnwwnwnn",
        ['1'] = "wnnwnnnnw",
        ['2'] = "nnwwnnnnw",
        ['3'] = "wnwwnnnnn",
        ['4'] = "nnnwwnnnw",
        ['5'] = "wnnwwnnnn",
        ['6'] = "nnwwwnnnn",
        ['7'] = "nnnwnnwnw",
        ['8'] = "wnnwnnwnn",
        ['9'] = "nnwwnnwnn",
        ['A'] = "wnnnnwnnw",
        ['B'] = "nnwnnwnnw",
        ['C'] = "wnwnnwnnn",
        ['D'] = "nnnnwwnnw",
        ['E'] = "wnnnwwnnn",
        ['F'] = "nnwnwwnnn",
        ['G'] = "nnnnnwwnw",
        ['H'] = "wnnnnwwnn",
        ['I'] = "nnwnnwwnn",
        ['J'] = "nnnnwwwnn",
        ['K'] = "wnnnnnnww",
        ['L'] = "nnwnnnnww",
        ['M'] = "wnwnnnnwn",
        ['N'] = "nnnnwnnww",
        ['O'] = "wnnnwnnwn",
        ['P'] = "nnwnwnnwn",
        ['Q'] = "nnnnnnwww",
        ['R'] = "wnnnnnwwn",
        ['S'] = "nnwnnnwwn",
        ['T'] = "nnnnwnwwn",
        ['U'] = "wwnnnnnnw",
        ['V'] = "nwwnnnnnw",
        ['W'] = "wwwnnnnnn",
        ['X'] = "nwnnwnnnw",
        ['Y'] = "wwnnwnnnn",
        ['Z'] = "nwwnwnnnn",
        ['-'] = "nwnnnnwnw",
        ['.'] = "wwnnnnwnn",
        [' '] = "nwwnnnwnn",
        ['$'] = "nwnwnwnnn",
        ['/'] = "nwnwnnnwn",
        ['+'] = "nwnnnwnwn",
        ['%'] = "nnnwnwnwn",
        ['*'] = "nwnnwnwnn"
    };

    private static readonly string[] EanL =
    [
        "0001101", "0011001", "0010011", "0111101", "0100011",
        "0110001", "0101111", "0111011", "0110111", "0001011"
    ];

    private static readonly string[] EanG =
    [
        "0100111", "0110011", "0011011", "0100001", "0011101",
        "0111001", "0000101", "0010001", "0001001", "0010111"
    ];

    private static readonly string[] EanR =
    [
        "1110010", "1100110", "1101100", "1000010", "1011100",
        "1001110", "1010000", "1000100", "1001000", "1110100"
    ];

    private static readonly string[] Ean13Parity =
    [
        "LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG",
        "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"
    ];

    public static BarcodeMatrix EncodeCode128(string payload)
    {
        if (string.IsNullOrEmpty(payload))
            throw new InvalidDataException("Enter a value for the Code 128 barcode.");
        foreach (var ch in payload)
        {
            if (ch > 127)
                throw new InvalidDataException("Code 128 supports ASCII characters (0–127) only.");
        }

        var codewords = new List<int>();
        int i = 0;
        int n = payload.Length;

        int CountDigits(int index)
        {
            int count = 0;
            while (index + count < n && payload[index + count] is >= '0' and <= '9')
                count++;
            return count;
        }

        int mode;
        int startDigits = CountDigits(0);
        if (startDigits >= 4 || (startDigits >= 2 && startDigits == n && startDigits % 2 == 0))
        {
            mode = 'C';
            codewords.Add(105);
        }
        else if (payload[0] < 32)
        {
            mode = 'A';
            codewords.Add(103);
        }
        else
        {
            mode = 'B';
            codewords.Add(104);
        }

        while (i < n)
        {
            if (mode == 'C')
            {
                if (i + 1 < n && payload[i] is >= '0' and <= '9' && payload[i + 1] is >= '0' and <= '9')
                {
                    codewords.Add((payload[i] - '0') * 10 + (payload[i + 1] - '0'));
                    i += 2;
                    continue;
                }

                if (payload[i] < 32)
                {
                    mode = 'A';
                    codewords.Add(101);
                }
                else
                {
                    mode = 'B';
                    codewords.Add(100);
                }
            }

            int digits = CountDigits(i);
            if (digits >= 4 && (digits % 2 == 0 || digits >= 5))
            {
                if (digits % 2 == 1)
                {
                    codewords.Add(payload[i] - 32);
                    i++;
                }

                mode = 'C';
                codewords.Add(99);
                continue;
            }

            char ch = payload[i];
            if (mode == 'B' && ch < 32)
            {
                if (i + 1 < n && payload[i + 1] < 32)
                {
                    mode = 'A';
                    codewords.Add(101);
                }
                else
                {
                    codewords.Add(98);
                    codewords.Add(ch + 64);
                    i++;
                    continue;
                }
            }
            else if (mode == 'A' && ch >= 96)
            {
                if (i + 1 < n && payload[i + 1] >= 96)
                {
                    mode = 'B';
                    codewords.Add(100);
                }
                else
                {
                    codewords.Add(98);
                    codewords.Add(ch - 32);
                    i++;
                    continue;
                }
            }

            codewords.Add(ch < 32 ? ch + 64 : ch - 32);
            i++;
        }

        int checksum = codewords[0];
        for (int k = 1; k < codewords.Count; k++)
            checksum += k * codewords[k];
        codewords.Add(checksum % 103);
        codewords.Add(106);

        var modules = new List<bool>(codewords.Count * 11 + 2);
        foreach (var cw in codewords)
        {
            var pattern = Code128Patterns[cw];
            bool bar = true;
            foreach (var w in pattern)
            {
                int width = w - '0';
                for (int r = 0; r < width; r++)
                    modules.Add(bar);
                bar = !bar;
            }
        }

        return new BarcodeMatrix(modules.Count, 1, modules.ToArray(), 10, false, payload);
    }

    public static BarcodeMatrix EncodeCode39(string payload)
    {
        if (string.IsNullOrEmpty(payload))
            throw new InvalidDataException("Enter a value for the Code 39 barcode.");
        foreach (var ch in payload)
        {
            if (ch == '*' || !Code39Patterns.ContainsKey(ch))
                throw new InvalidDataException("Code 39 supports uppercase A–Z, 0–9, space, and - . $ / + %.");
        }

        var framed = "*" + payload + "*";
        var modules = new List<bool>(framed.Length * 13);
        for (int c = 0; c < framed.Length; c++)
        {
            if (c > 0)
                modules.Add(false);
            var pattern = Code39Patterns[framed[c]];
            for (int e = 0; e < pattern.Length; e++)
            {
                bool bar = e % 2 == 0;
                int width = pattern[e] == 'w' ? 2 : 1;
                for (int r = 0; r < width; r++)
                    modules.Add(bar);
            }
        }

        return new BarcodeMatrix(modules.Count, 1, modules.ToArray(), 10, false, payload);
    }

    public static BarcodeMatrix EncodeEan13(string payload)
    {
        var digits = NormalizeDigits("EAN-13", payload, 12, d =>
        {
            int sum = 0;
            for (int i = 0; i < 12; i++)
                sum += (d[i] - '0') * (i % 2 == 0 ? 1 : 3);
            return (10 - sum % 10) % 10;
        });

        var bits = new List<bool>(95);
        AppendBits(bits, "101");
        var parity = Ean13Parity[digits[0] - '0'];
        for (int i = 0; i < 6; i++)
        {
            int d = digits[i + 1] - '0';
            AppendBits(bits, parity[i] == 'L' ? EanL[d] : EanG[d]);
        }
        AppendBits(bits, "01010");
        for (int i = 7; i < 13; i++)
            AppendBits(bits, EanR[digits[i] - '0']);
        AppendBits(bits, "101");

        return new BarcodeMatrix(bits.Count, 1, bits.ToArray(), 11, false, digits);
    }

    public static BarcodeMatrix EncodeEan8(string payload)
    {
        var digits = NormalizeDigits("EAN-8", payload, 7, d =>
        {
            int sum = 0;
            for (int i = 0; i < 7; i++)
                sum += (d[i] - '0') * (i % 2 == 0 ? 3 : 1);
            return (10 - sum % 10) % 10;
        });

        var bits = new List<bool>(67);
        AppendBits(bits, "101");
        for (int i = 0; i < 4; i++)
            AppendBits(bits, EanL[digits[i] - '0']);
        AppendBits(bits, "01010");
        for (int i = 4; i < 8; i++)
            AppendBits(bits, EanR[digits[i] - '0']);
        AppendBits(bits, "101");

        return new BarcodeMatrix(bits.Count, 1, bits.ToArray(), 7, false, digits);
    }

    public static BarcodeMatrix EncodeUpcA(string payload)
    {
        var digits = NormalizeDigits("UPC-A", payload, 11, d =>
        {
            int sum = 0;
            for (int i = 0; i < 11; i++)
                sum += (d[i] - '0') * (i % 2 == 0 ? 3 : 1);
            return (10 - sum % 10) % 10;
        });

        var bits = new List<bool>(95);
        AppendBits(bits, "101");
        for (int i = 0; i < 6; i++)
            AppendBits(bits, EanL[digits[i] - '0']);
        AppendBits(bits, "01010");
        for (int i = 6; i < 12; i++)
            AppendBits(bits, EanR[digits[i] - '0']);
        AppendBits(bits, "101");

        return new BarcodeMatrix(bits.Count, 1, bits.ToArray(), 9, false, digits);
    }

    private static string NormalizeDigits(string name, string payload, int dataLength, Func<string, int> checkDigit)
    {
        var clean = payload.Trim();
        if (clean.Length != dataLength && clean.Length != dataLength + 1)
            throw new InvalidDataException($"{name} requires {dataLength} or {dataLength + 1} digits.");
        foreach (var ch in clean)
        {
            if (ch is < '0' or > '9')
                throw new InvalidDataException($"{name} supports digits (0–9) only.");
        }

        int expected = checkDigit(clean);
        if (clean.Length == dataLength)
            return clean + (char)('0' + expected);

        if (clean[dataLength] - '0' != expected)
            throw new InvalidDataException($"Invalid {name} check digit (expected {expected}).");
        return clean;
    }

    private static void AppendBits(List<bool> target, string bits)
    {
        foreach (var ch in bits)
            target.Add(ch == '1');
    }
}
