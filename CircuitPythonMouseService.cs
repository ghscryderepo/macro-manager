using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsMacroManager;

/// <summary>Exchanges acknowledged mouse commands with CircuitPython's data CDC port.</summary>
internal sealed class CircuitPythonMouseService : IDisposable
{
    internal enum Button { Left, Right }
    private const string Version = "PICO-MOUSE-1";
    private readonly object sync = new();
    private readonly StringBuilder received = new();
    private SerialPort? port;
    private string? selectedPort;
    private bool disposed;

    internal static string[] AvailablePorts() => SerialPort.GetPortNames()
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();

    internal void Configure(string? portName)
    {
        if (portName is not null && !Regex.IsMatch(portName, @"^COM[1-9][0-9]*$", RegexOptions.IgnoreCase))
            throw new ArgumentException("Select a valid COM port.", nameof(portName));

        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (string.Equals(selectedPort, portName, StringComparison.OrdinalIgnoreCase)) return;
            ClosePort();
            selectedPort = portName;
        }
    }

    internal void SendClick(Button button, int holdMilliseconds, nint expectedForeground, CancellationToken token)
    {
        if (holdMilliseconds is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(holdMilliseconds));
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (selectedPort is null) throw new InvalidOperationException("Select a CircuitPython COM port first.");
            token.ThrowIfCancellationRequested();
            try
            {
                EnsureOpen();
                if (Native.GetForegroundWindow()!=expectedForeground)
                    throw new OperationCanceledException("Focus changed before the click.");
                port!.WriteLine($"CLICK {button.ToString().ToUpperInvariant()} {holdMilliseconds}");
                var response = ReadResponse(holdMilliseconds + 1000, token, expectedForeground);
                if (response != "OK") throw new IOException($"CIRCUITPY rejected mouse click: {response}");
            }
            catch (OperationCanceledException) { ReleaseMouse(); ClosePort(); throw; }
            catch
            {
                ReleaseMouse();
                ClosePort();
                throw;
            }
        }
    }

    private void EnsureOpen()
    {
        if (port is not null) return;
        port = new SerialPort(selectedPort!, 115200)
        {
            Encoding = Encoding.ASCII,
            NewLine = "\n",
            DtrEnable = true,
            WriteTimeout = 500,
            Handshake = Handshake.None
        };
        port.Open();
        received.Clear();
        port.DiscardInBuffer();
        port.WriteLine("MOUSE_VERSION");
        var response = ReadResponse(1000, CancellationToken.None);
        if (response != Version)
            throw new InvalidOperationException($"CIRCUITPY returned '{response}'. Select the data COM port and install the supplied code.py (expected {Version}).");
    }

    private string ReadResponse(int timeoutMilliseconds, CancellationToken token, nint? expectedForeground = null)
    {
        long deadline = Environment.TickCount64 + timeoutMilliseconds;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (expectedForeground.HasValue && Native.GetForegroundWindow()!=expectedForeground.Value)
                throw new OperationCanceledException("Focus changed during the click.");
            int newline = received.ToString().IndexOf('\n');
            if (newline >= 0)
            {
                var line = received.ToString(0, newline).Trim();
                received.Remove(0, newline + 1);
                return line;
            }
            if (port!.BytesToRead > 0)
            {
                received.Append(port.ReadExisting());
                if (received.Length > 128) throw new IOException("CIRCUITPY response is too long.");
                continue;
            }
            if (Environment.TickCount64 >= deadline) throw new TimeoutException("CIRCUITPY did not respond in time.");
            if (token.WaitHandle.WaitOne(5)) token.ThrowIfCancellationRequested();
        }
    }

    private void ReleaseMouse()
    {
        if (port is null || !port.IsOpen) return;
        try
        {
            port.WriteLine("RELEASE");
            long deadline = Environment.TickCount64 + 500;
            while (Environment.TickCount64 < deadline)
            {
                try
                {
                    var response = ReadResponse(50, CancellationToken.None);
                    if (response == "RELEASED") return;
                }
                catch (TimeoutException) { }
            }
        }
        catch { /* best effort during cancellation or disconnect */ }
    }

    private void ClosePort()
    {
        try { port?.Dispose(); }
        finally { port = null; received.Clear(); }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            ReleaseMouse();
            ClosePort();
        }
    }
}
