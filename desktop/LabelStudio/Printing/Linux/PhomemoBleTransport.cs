using System.Collections.Concurrent;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace LabelStudio;

[SupportedOSPlatform("linux")]
public sealed class PhomemoBleTransport : IRawTransport
{
    readonly BlockingCollection<byte[]> incoming = new();
    readonly Gio.SignalCallback callback;
    IntPtr bus, context;
    Thread? pump;
    volatile bool stopping;
    uint subscription;
    string device = "", writePath = "", notifyPath = "";
    bool writeWithResponse;

    public PhomemoBleTransport(string mac)
    {
        if (!Printers.IsBluetoothAddress(mac))
            throw new InvalidDataException("Enter a Bluetooth printer address.");
        callback = OnSignal;
        try
        {
            bus = Gio.g_bus_get_sync(1, IntPtr.Zero, out var error);
            Gio.Check(error);
            var tree = Call("/", "org.freedesktop.DBus.ObjectManager", "GetManagedObjects");
            device = Regex.Matches(tree, @"'(/org/bluez/[^']+/dev_[^/']+)'\s*:").Select(m => m.Groups[1].Value).FirstOrDefault(p => p.EndsWith("dev_" + mac.Replace(':', '_'), StringComparison.OrdinalIgnoreCase)) ?? throw new IOException("Bluetooth printer is not known. Use Find printer first.");
            Call(device, "org.bluez.Device1", "Connect");
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (!Call(device, "org.freedesktop.DBus.Properties", "Get", "('org.bluez.Device1', 'ServicesResolved')").Contains("true"))
            {
                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException("Bluetooth services did not become ready.");
                Thread.Sleep(100);
            }

            tree = Call("/", "org.freedesktop.DBus.ObjectManager", "GetManagedObjects");
            var paths = Regex.Matches(tree, @"'(/org/bluez/[^']+)'\s*:\s*\{").ToArray();
            var chars = new Dictionary<string, (string Path, string Data)>();
            for (var i = 0; i < paths.Length; i++)
            {
                var path = paths[i].Groups[1].Value;
                if (!path.StartsWith(device + "/"))
                    continue;
                var end = i + 1 < paths.Length ? paths[i + 1].Index : tree.Length;
                var data = tree[paths[i].Index..end];
                if (!data.Contains("org.bluez.GattCharacteristic1"))
                    continue;
                var uuid = Regex.Match(data, @"'UUID':\s*<'([^']+)'>").Groups[1].Value.ToLowerInvariant();
                if (uuid.Length > 0)
                    chars[uuid] = (path, data);
            }

            (string Notify, string Write)[] pairs = [("ff03", "ff02"), ("ae02", "ae01"), ("ffe1", "ffe2"), ("ffe1", "ffe1"), ("ff01", "ff02"), ("ffe1", "ffe9")];
            foreach (var pair in pairs)
            {
                static string Uuid(string s) => "0000" + s + "-0000-1000-8000-00805f9b34fb";
                if (!chars.TryGetValue(Uuid(pair.Notify), out var n) || !chars.TryGetValue(Uuid(pair.Write), out var w))
                    continue;
                notifyPath = n.Path;
                writePath = w.Path;
                writeWithResponse = !w.Data.Contains("'write-without-response'") && w.Data.Contains("'write'");
                break;
            }

            if (writePath.Length == 0)
                throw new IOException("Printer has no recognized Phomemo BLE service.");

            using var ready = new ManualResetEventSlim();
            pump = new Thread(() =>
            {
                context = Gio.g_main_context_new();
                Gio.g_main_context_push_thread_default(context);
                subscription = Gio.g_dbus_connection_signal_subscribe(bus, "org.bluez", "org.freedesktop.DBus.Properties", "PropertiesChanged", notifyPath, "org.bluez.GattCharacteristic1", 0, callback, IntPtr.Zero, IntPtr.Zero);
                ready.Set();
                while (!stopping)
                {
                    while (Gio.g_main_context_iteration(context, false))
                    {
                    }

                    Thread.Sleep(5);
                }

                Gio.g_dbus_connection_signal_unsubscribe(bus, subscription);
                Gio.g_main_context_pop_thread_default(context);
                Gio.g_main_context_unref(context);
            })
            {
                IsBackground = true,
                Name = "Phomemo BLE notifications"
            };
            pump.Start();
            ready.Wait();
            Call(notifyPath, "org.bluez.GattCharacteristic1", "StartNotify");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    void OnSignal(IntPtr connection, IntPtr sender, IntPtr path, IntPtr iface, IntPtr signal, IntPtr parameters, IntPtr user)
    {
        try
        {
            var text = Gio.Print(parameters);
            var value = Regex.Match(text, @"'Value':\s*<\[([^\]]*)\]>");
            if (value.Success)
            {
                var bytes = Regex.Matches(value.Groups[1].Value, @"0x([0-9a-fA-F]{2})").Select(m => Convert.ToByte(m.Groups[1].Value, 16)).ToArray();
                if (bytes.Length > 0 && !stopping)
                    incoming.Add(bytes);
            }
        }
        catch
        { /* Exceptions cannot cross a native callback boundary. */
        }
    }

    string Call(string path, string iface, string method, string? arguments = null)
    {
        IntPtr args = IntPtr.Zero;
        if (arguments != null)
        {
            args = Gio.g_variant_parse(IntPtr.Zero, arguments, IntPtr.Zero, IntPtr.Zero, out var parseError);
            Gio.Check(parseError);
            Gio.g_variant_ref_sink(args);
        }

        try
        {
            var result = Gio.g_dbus_connection_call_sync(bus, "org.bluez", path, iface, method, args, IntPtr.Zero, 0, 20000, IntPtr.Zero, out var error);
            Gio.Check(error);
            try
            {
                return Gio.Print(result);
            }
            finally
            {
                Gio.g_variant_unref(result);
            }
        }
        finally
        {
            if (args != IntPtr.Zero)
                Gio.g_variant_unref(args);
        }
    }

    public void Write(byte[] data)
    {
        // 20-byte chunks fit the minimum BLE MTU across Phomemo firmwares.
        for (var i = 0; i < data.Length; i += 20)
        {
            var bytes = string.Join(", ", data.Skip(i).Take(20).Select(b => "0x" + b.ToString("x2")));
            Call(writePath, "org.bluez.GattCharacteristic1", "WriteValue", "(@ay [" + bytes + "], {'type': <'" + (writeWithResponse ? "request" : "command") + "'>})");
            Thread.Sleep(5);
        }
    }

    public byte[] Read(int timeoutMs) => incoming.TryTake(out var data, timeoutMs) ? data : [];

    public void Drain(int timeoutMs = 40)
    {
        for (var i = 0; i < 16; i++)
        {
            if (!incoming.TryTake(out _, timeoutMs))
                break;
        }
    }

    public void Dispose()
    {
        if (bus == IntPtr.Zero)
            return;
        if (notifyPath.Length > 0)
            try
            {
                Call(notifyPath, "org.bluez.GattCharacteristic1", "StopNotify");
            }
            catch
            {
            }

        stopping = true;
        pump?.Join(2000);
        if (device.Length > 0)
            try
            {
                Call(device, "org.bluez.Device1", "Disconnect");
            }
            catch
            {
            }

        Gio.g_object_unref(bus);
        bus = IntPtr.Zero;
    }
}
