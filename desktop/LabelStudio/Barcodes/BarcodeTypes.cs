namespace LabelStudio;

public readonly record struct BarcodeMatrix(int Width, int Height, bool[] Modules, int QuietZone, bool Is2D, string DisplayText);

public readonly record struct BarcodeSpec(string Id, string Label, bool Is2D, string DefaultPayload, string Hint)
{
    public override string ToString() => Label;
}

public static class BarcodeSymbologies
{
    public static IReadOnlyList<BarcodeSpec> All
    {
        get;
    } =
    [
        new("qr", "QR Code", true, "https://example.com", "Text, URL, or Wi-Fi payload"),
        new("datamatrix", "Data Matrix", true, "ITEM-001", "ASCII text or serial number"),
        new("code128", "Code 128", false, "ITEM-001", "ASCII letters, digits, symbols"),
        new("code39", "Code 39", false, "ITEM-001", "A–Z, 0–9, space, - . $ / + %"),
        new("ean13", "EAN-13", false, "5901234123457", "12 or 13 digits (check digit auto-computed for 12)"),
        new("ean8", "EAN-8", false, "96385074", "7 or 8 digits (check digit auto-computed for 7)"),
        new("upca", "UPC-A", false, "036000291452", "11 or 12 digits (check digit auto-computed for 11)")
    ];

    public static bool IsKnown(string? id) => id is not null && All.Any(spec => spec.Id == id);

    public static BarcodeSpec Get(string? id) => All.FirstOrDefault(spec => spec.Id == id) is { Id.Length: > 0 } found ? found : All[0];
}

public static class BarcodeEncoder
{
    public static BarcodeMatrix Encode(string symbology, string payload) => symbology switch
    {
        "qr" => QrCodeEncoder.Encode(payload),
        "datamatrix" => DataMatrixEncoder.Encode(payload),
        "code128" => LinearBarcodes.EncodeCode128(payload),
        "code39" => LinearBarcodes.EncodeCode39(payload),
        "ean13" => LinearBarcodes.EncodeEan13(payload),
        "ean8" => LinearBarcodes.EncodeEan8(payload),
        "upca" => LinearBarcodes.EncodeUpcA(payload),
        _ => throw new InvalidDataException("Unsupported barcode symbology.")
    };

    public static bool TryEncode(string symbology, string payload, out BarcodeMatrix matrix, out string? error)
    {
        try
        {
            matrix = Encode(symbology, payload);
            error = null;
            return true;
        }
        catch (InvalidDataException ex)
        {
            matrix = default;
            error = ex.Message;
            return false;
        }
    }
}
