using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace LabelStudio;

[SupportedOSPlatform("linux")]
public sealed class PhomemoUsbTransport : IRawTransport
{
    int fd = -1;

    public PhomemoUsbTransport(string path)
    {
        var known = LinuxDiscovery.PhomemoUsbDevices().Any(d => d.Address == path);
        var validPattern = Regex.IsMatch(path, @"\A/dev/(?:usb/lp\d+|ttyACM\d+)\z") && File.Exists(path);
        if (!known && !validPattern)
            throw new InvalidDataException("Choose a detected Phomemo USB printer (/dev/usb/lpN or /dev/ttyACMN).");

        fd = Unix.open(path, 2 | 0x800 | 0x80000);
        if (fd < 0)
            throw Unix.Error("Cannot open USB printer. Access may need the supplied udev rule");
        if (path.StartsWith("/dev/tty", StringComparison.Ordinal))
            Unix.ConfigureRawTty(fd);
    }

    public void Write(byte[] data)
    {
        for (var offset = 0; offset < data.Length; offset += 512)
        {
            if (offset > 0)
                Thread.Sleep(2);
            var piece = data.Skip(offset).Take(512).ToArray();
            var sent = 0;
            while (sent < piece.Length)
            {
                Unix.Wait(fd, 4, 5000);
                var part = piece.Skip(sent).ToArray();
                var n = Unix.write(fd, part, (nuint)part.Length);
                if (n <= 0)
                    throw Unix.Error("USB write failed");
                sent += (int)n;
            }
        }
    }

    public byte[] Read(int timeoutMs)
    {
        if (!Unix.WaitReady(fd, 1, timeoutMs))
            return [];
        var buffer = new byte[1024];
        var n = Unix.read(fd, buffer, (nuint)buffer.Length);
        if (n < 0)
        {
            var err = Marshal.GetLastPInvokeError();
            if (err is 11 or 4) // EAGAIN / EINTR
                return [];
            throw Unix.Error("USB read failed");
        }

        if (n == 0)
            return [];
        return buffer.Take((int)n).ToArray();
    }

    public void Drain(int timeoutMs = 40)
    {
        for (var i = 0; i < 16; i++)
        {
            if (Read(timeoutMs).Length == 0)
                break;
        }
    }

    public void Dispose()
    {
        if (fd >= 0)
        {
            Unix.close(fd);
            fd = -1;
        }
    }
}
