using System.IO.Ports;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;
using ScriptRunner.Core;

namespace ScriptRunner.Desktop.Platform;

/// <summary>
/// Finds a CircuitPython board plugged in by USB: its CIRCUITPY drive (the drive with a boot_out.txt from
/// CircuitPython) and its serial port (Windows: the COM port of an Adafruit USB device; Mac: /dev/cu.usbmodem...;
/// Linux: /dev/serial/by-id/...).
/// </summary>
internal sealed class FeatherFinder : IFeatherFinder
{
    /// <summary>Adafruit's USB vendor ID, which CircuitPython boards use.</summary>
    private const string AdafruitVendor = "239A";

    public FeatherBoard Find(string? portName)
    {
        var drives = FindDrives();
        if (0 == drives.Count)
        {
            throw new RunnerException("No CircuitPython board was found. Plug the Feather in with a USB data cable and wait until its " +
                                      "CIRCUITPY drive appears. If the drive never appears, install CircuitPython on it (circuitpython.org).");
        }
        if (1 < drives.Count)
        {
            throw new RunnerException("More than one CircuitPython board is plugged in (" + string.Join(", ", drives.Select(d => d.Path)) +
                                      "). Unplug all but one.");
        }
        string port = portName ?? FindPort();
        return new FeatherBoard(drives[0].Path, port, drives[0].Description);
    }

    public IBoardLink Open(string portName) => new SerialBoardLink(portName);

    private static List<(string Path, string Description)> FindDrives()
    {
        var roots = new List<string>();
        try
        {
            // Network drives are left out: asking whether one is ready can take a long time when it is unreachable.
            roots.AddRange(DriveInfo.GetDrives()
                .Where(drive => DriveType.Network != drive.DriveType && drive.IsReady)
                .Select(drive => drive.RootDirectory.FullName));
        }
        catch (IOException)
        {
            // fall back to the usual places below
        }
        foreach (string parent in new[] { "/Volumes", "/media/" + Environment.UserName, "/run/media/" + Environment.UserName })
        {
            if (Directory.Exists(parent))
            {
                roots.AddRange(Directory.GetDirectories(parent));
            }
        }
        var found = new List<(string, string)>();
        foreach (string root in roots.Select(root => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))).Distinct())
        {
            try
            {
                string boot = Path.Combine(root, "boot_out.txt");
                if (!File.Exists(boot))
                {
                    continue;
                }
                string first = File.ReadLines(boot).FirstOrDefault() ?? "";
                if (first.Contains("CircuitPython", StringComparison.Ordinal))
                {
                    found.Add((root, first.Trim()));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // a drive that cannot be read is not the board
            }
        }
        return found;
    }

    private static string FindPort()
    {
        List<string> ports = OperatingSystem.IsWindows() ? WindowsPorts()
                           : OperatingSystem.IsMacOS() ? Matching("/dev", "cu.usbmodem*")
                           : LinuxPorts();
        return ports.Count switch
        {
            1 => ports[0],
            0 => throw new RunnerException("The Feather's CIRCUITPY drive was found, but not its serial port. Unplug it, plug it in " +
                                           "again, and run again. If that does not help, enter the port in Settings."),
            _ => throw new RunnerException("More than one possible serial port for the Feather (" + string.Join(", ", ports) +
                                           "). Enter the right one in Settings, \"Feather serial port\"."),
        };
    }

    /// <summary>COM ports of Adafruit USB devices that are plugged in now.</summary>
    [SupportedOSPlatform("windows")]
    private static List<string> WindowsPorts()
    {
        var present = new HashSet<string>(SerialPort.GetPortNames(), StringComparer.OrdinalIgnoreCase);
        var ports = new List<string>();
        using RegistryKey? usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
        if (usb is null)
        {
            return ports;
        }
        foreach (string device in usb.GetSubKeyNames().Where(name => name.StartsWith("VID_" + AdafruitVendor, StringComparison.OrdinalIgnoreCase)))
        {
            using RegistryKey? deviceKey = usb.OpenSubKey(device);
            foreach (string instance in deviceKey?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using RegistryKey? parameters = deviceKey!.OpenSubKey(instance + @"\Device Parameters");
                if (parameters?.GetValue("PortName") is string port && present.Contains(port))
                {
                    ports.Add(port);
                }
            }
        }
        return ports.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> LinuxPorts()
    {
        List<string> named = Matching("/dev/serial/by-id", "*")
            .Where(path => path.Contains("Adafruit", StringComparison.OrdinalIgnoreCase) ||
                           path.Contains("CircuitPython", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return 0 < named.Count ? named : Matching("/dev", "ttyACM*");
    }

    private static List<string> Matching(string folder, string pattern)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern).Order(StringComparer.Ordinal).ToList() : new List<string>();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new List<string>();
        }
    }
}

/// <summary>A serial port, read on its own thread.</summary>
internal sealed class SerialBoardLink : IBoardLink
{
    private readonly SerialPort port;
    private readonly Thread reader;
    private volatile bool closing;

    public SerialBoardLink(string portName)
    {
        // USB serial ignores the speed; DTR on tells CircuitPython that a terminal is connected.
        port = new SerialPort(portName, 115200) { DtrEnable = true, RtsEnable = true, ReadTimeout = 200, WriteTimeout = 2000, Encoding = Encoding.UTF8 };
        try
        {
            port.Open();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            port.Dispose();
            string hint = error is UnauthorizedAccessException
                ? " Another program (Mu, Thonny, a terminal, or VS Code's serial monitor) may have it open; close it and run again."
                : "";
            throw new RunnerException($"Could not open the Feather's serial port {portName}: {error.Message}.{hint}", error);
        }
        reader = new Thread(Read) { IsBackground = true, Name = "Feather serial" };
        reader.Start();
    }

    public event Action<string>? Received;

    public event Action<string>? Lost;

    public void Write(string text)
    {
        try
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            port.Write(data, 0, data.Length);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException)
        {
            throw new RunnerException("Could not send to the Feather: " + error.Message, error);
        }
    }

    private void Read()
    {
        Decoder decoder = Encoding.UTF8.GetDecoder();      // keeps a character split between reads
        var bytes = new byte[4096];
        var chars = new char[4097];
        while (!closing)
        {
            int count;
            try
            {
                count = port.Read(bytes, 0, bytes.Length);
            }
            catch (TimeoutException)
            {
                continue;
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
            {
                if (!closing)
                {
                    Lost?.Invoke(error.Message);
                }
                return;
            }
            int decoded = decoder.GetChars(bytes, 0, count, chars, 0);
            if (0 < decoded)
            {
                Received?.Invoke(new string(chars, 0, decoded));
            }
        }
    }

    public void Dispose()
    {
        closing = true;
        try
        {
            port.Close();
        }
        catch (IOException)
        {
            // already gone (unplugged)
        }
        port.Dispose();
    }
}
