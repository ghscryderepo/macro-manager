namespace WindowsMacroManager;

internal sealed class MacroEngine : IDisposable
{
    private readonly object sync=new();
    private readonly CircuitPythonMouseService circuitPython=new();
    private Settings settings;
    private int activeButton;
    private CancellationTokenSource? cancellation;
    private Task? running;
    private bool disposed;
    internal event Action<string>? Status;
    internal MacroEngine(Settings initial) => settings=initial;

    internal bool ShouldSuppress(int button) { lock(sync) return settings.Enabled && settings.SuppressButtons && (button==1 ? settings.Mouse4 : settings.Mouse5)!=MacroKind.None; }
    internal void HandleButton(int button, bool down, Native.Point point)
    {
        lock(sync)
        {
            if (disposed) return;
            if (!down)
            {
                if (activeButton==button) StopLocked();
                return;
            }
            if (!settings.Enabled || activeButton!=0) return;
            var kind=button==1 ? settings.Mouse4 : settings.Mouse5;
            if (kind==MacroKind.None) return;
            activeButton=button;
            cancellation=new CancellationTokenSource();
            var source=cancellation;
            var token=source.Token;
            var current=settings;
            var foreground=Native.GetForegroundWindow();
            running=Task.Run(async () =>
            {
                try
                {
                    circuitPython.Configure(current.CircuitPythonPort);
                    if (kind==MacroKind.MoveClickRestore) await MoveClickRestore(current, point, foreground, token);
                    else if (kind==MacroKind.AltAutoClick) AutoClick(current, foreground, token);
                    else RightAutoRepeat(current, foreground, token);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Report($"Macro error: {ex.Message}"); }
                finally
                {
                    lock(sync)
                    {
                        if (activeButton==button && ReferenceEquals(cancellation, source))
                        {
                            activeButton=0;
                            cancellation=null;
                        }
                    }
                    source.Dispose();
                }
            });
        }
    }

    private async Task MoveClickRestore(Settings config, Native.Point original, nint foreground, CancellationToken token)
    {
        bool moved=false;
        try
        {
            if (Native.GetForegroundWindow()!=foreground) return;
            var target=config.TargetX.HasValue ? new Native.Point(config.TargetX.Value, config.TargetY!.Value) : Native.LogitechTarget();
            if (!Native.SetCursorPos(target.X, target.Y)) throw new InvalidOperationException("Could not move cursor.");
            moved=true;
            if (Native.GetForegroundWindow()!=foreground) return;
            // A short press still performs its one click before restoring.
            circuitPython.SendClick(CircuitPythonMouseService.Button.Left, 1, foreground, CancellationToken.None);
            await Task.Delay(Timeout.Infinite, token);
        }
        finally
        {
            if (moved && !Native.SetCursorPos(original.X, original.Y)) Report("Could not restore cursor position.");
        }
    }

    private void AutoClick(Settings config, nint foreground, CancellationToken token)
    {
        bool syntheticAlt=false;
        bool timerRaised=Native.timeBeginPeriod(1)==0;
        int completedClicks=0;
        string stopReason="button released or macro disabled";
        try
        {
            Report("Alt + AutoClick started; no click sent yet.");
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (Native.GetForegroundWindow()!=foreground) { stopReason="focus changed"; return; }
                // G HUB's recorded sequence presses Alt once, clicks 17 times,
                // then releases Alt. Repeat While Holding repeats that sequence.
                if (!Native.AltPhysicallyDown()) { Native.SendKey(Native.VkLAlt, false); syntheticAlt=true; }
                Wait(config.BetweenClicksMs, token);
                for (int click=0; click<config.ClicksPerCycle; click++)
                {
                    token.ThrowIfCancellationRequested();
                    if (Native.GetForegroundWindow()!=foreground) { stopReason="focus changed"; return; }
                    circuitPython.SendClick(CircuitPythonMouseService.Button.Left, config.DownUpMs, foreground, token);
                    completedClicks++;
                    if (completedClicks==1) Report("Alt + AutoClick sent its first click.");
                    Wait(config.BetweenClicksMs, token);
                }
                if (syntheticAlt) { Native.SendKey(Native.VkLAlt, true); syntheticAlt=false; }
                Report($"Alt + AutoClick running: {completedClicks} clicks sent.");
            }
        }
        catch (OperationCanceledException ex) when (ex.Message.StartsWith("Focus changed", StringComparison.Ordinal))
        {
            stopReason="focus changed";
            throw;
        }
        finally
        {
            if (syntheticAlt) try { Native.SendKey(Native.VkLAlt, true); } catch (Exception ex) { Report($"Alt release failed: {ex.Message}"); }
            if (timerRaised) Native.timeEndPeriod(1);
            Report($"Alt + AutoClick stopped ({stopReason}): {completedClicks} clicks sent.");
        }
    }

    private void RightAutoRepeat(Settings config, nint foreground, CancellationToken token)
    {
        bool timerRaised=Native.timeBeginPeriod(1)==0;
        long clicks=0, lastStatus=Environment.TickCount64;
        string stopReason="button released or macro disabled";
        try
        {
            Report("CIRCUITPY right repeat started.");
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (Native.GetForegroundWindow()!=foreground) { stopReason="focus changed"; return; }
                circuitPython.SendClick(CircuitPythonMouseService.Button.Right, 1, foreground, token);
                clicks++;
                if (Environment.TickCount64-lastStatus>=1000)
                {
                    Report($"CIRCUITPY right repeat: {clicks} clicks.");
                    lastStatus=Environment.TickCount64;
                }
                Wait(config.RightClickIntervalMs, token);
            }
        }
        catch (OperationCanceledException ex) when (ex.Message.StartsWith("Focus changed", StringComparison.Ordinal))
        {
            stopReason="focus changed";
            throw;
        }
        finally
        {
            if (timerRaised) Native.timeEndPeriod(1);
            Report($"CIRCUITPY right repeat stopped ({stopReason}): {clicks} clicks.");
        }
    }

    private static void Wait(int milliseconds, CancellationToken token)
    {
        if (token.WaitHandle.WaitOne(milliseconds)) token.ThrowIfCancellationRequested();
    }

    internal void Apply(Settings updated)
    {
        updated.Validate();
        lock(sync) { StopLocked(); settings=updated; }
        Report(updated.Enabled ? "Enabled" : "Disabled");
    }
    internal void Disable()
    {
        lock(sync) { StopLocked(); settings=settings with { Enabled=false }; }
        Report("Disabled (panic)");
    }
    private void StopLocked()
    {
        cancellation?.Cancel();
        // The task owns and disposes its token source after releasing synthetic input.
    }
    private void Report(string message) => Status?.Invoke(message);
    public void Dispose()
    {
        Task? task;
        lock(sync) { disposed=true; StopLocked(); task=running; }
        try { task?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        circuitPython.Dispose();
    }
}
