namespace LabelStudio;

public interface IRawTransport : IDisposable
{
    void Write(byte[] data);
    // Returns an empty array on timeout; throws IOException on disconnect or fatal error.
    byte[] Read(int timeoutMs);
    void Drain(int timeoutMs = 40);
}
