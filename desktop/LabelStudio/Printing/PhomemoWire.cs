namespace LabelStudio;

public sealed class PhomemoWire(IRawTransport transport) : IWire
{
    internal IRawTransport Transport { get; } = transport;

    public PrinterStatus Status() => PhomemoProtocol.QueryStatus(Transport);

    public byte[] Send(byte code, int param = 0, int count = 0)
        => throw new NotSupportedException("Phomemo printers do not use Katasymbol framed commands.");

    public void Upload(byte[] stream, int speed, bool modern)
        => throw new NotSupportedException("Phomemo printers do not use Katasymbol LZMA uploads.");

    public void Dispose() => Transport.Dispose();
}
