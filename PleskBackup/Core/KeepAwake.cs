using System.Runtime.InteropServices;

namespace PleskBackup.Core;

/// Stops the PC from going to sleep while a backup is running: after a wake-up by Task Scheduler
/// Windows sleeps again within about two minutes unless something resets the idle timer.
public sealed class KeepAwake : IDisposable
{
    const uint ES_SYSTEM_REQUIRED = 1;
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

    readonly System.Threading.Timer _timer = new(_ => SetThreadExecutionState(ES_SYSTEM_REQUIRED), null, 0, 30_000);
    public void Dispose() => _timer.Dispose();
}
