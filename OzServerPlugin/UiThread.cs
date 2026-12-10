using System;
using System.Reflection;
using System.Threading;

namespace OzServerPlugin;

// vatSys runs with UnhandledExceptionMode.ThrowException and does not guard Application.Run, so an
// exception escaping a delegate posted to its UI thread - or thrown back into one of its own event
// raises - ends the whole process. Everything this plugin runs there goes through Guard, which
// turns such an exception into an entry in the Errors window instead.
static class UiThread
{
    //
    // Guard also times what it runs, for the Perf line that totals the plugin's share of the UI
    // thread (PluginWork). A piece run inline from a thread that is not the UI thread - before
    // the main form exists - is counted with the rest; there are few.
    public static Action Guard(Action action) => () =>
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        long allocated = 0;
        SynchronizationContext? restore = null;
        try
        {
            allocated = PluginWork.Allocated();
            restore = EnterVatSysContext();
            action();
        }
        catch (Exception ex)
        {
            // Keyed on where it was thrown, so one recurring fault is reported once per window
            // without hiding a different one.
            var site = ex.TargetSite is { } method ? $"{method.DeclaringType?.Name}.{method.Name}" : "unknown";
            ErrorThrottle.Report("ui:" + site, $"Something went wrong in OzServer ({site}): {ex.Message}", ex);
        }
        finally
        {
            if (restore != null)
                SynchronizationContext.SetSynchronizationContext(restore);

            // The measuring must not be the thing that lets an exception out of here.
            try
            {
                PluginWork.Ui(action,
                    (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency,
                    PluginWork.Allocated() - allocated);
            }
            catch (Exception)
            {
            }
        }
    };

    // vatSys's AFV.UpdateTransceivers (run on every VSCS Transmit/Receive write) re-sends itself
    // through the SynchronizationContext it captured at start-up whenever Current is not that same
    // instance. Inside a WPF event - a click in one of the plugin's ElementHost views - Current is
    // WPF's DispatcherSynchronizationContext, and the re-send runs inline on the same thread with
    // the same Current, so it recurses until the stack overflows and vatSys dies (10 Dec: Reject on
    // the "request SAS from SY_APP?" prompt put the line back on Receive from the click).
    //
    // So while plugin code runs under WPF's context, vatSys's own context stands in for it. Returns
    // the context to put back, or null when nothing was changed. Async handlers started here
    // capture vatSys's context too, so their continuations come back on the WinForms message loop.
    static SynchronizationContext? EnterVatSysContext()
    {
        var current = SynchronizationContext.Current;
        if (current is not System.Windows.Threading.DispatcherSynchronizationContext)
            return null;

        var vatSys = VatSysContext();
        if (vatSys == null || ReferenceEquals(vatSys, current))
            return null;

        SynchronizationContext.SetSynchronizationContext(vatSys);
        return current;
    }

    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly FieldInfo? AfvInstance = typeof(vatsys.AFV).GetField("instance", Private);
    static readonly FieldInfo? AfvContext = typeof(vatsys.AFV).GetField("syncContext", Private);
    static readonly FieldInfo? AudioInstance = typeof(vatsys.Audio).GetField("Instance", Private);
    static readonly FieldInfo? AudioContext = typeof(vatsys.Audio).GetField("syncContext", Private);

    static SynchronizationContext? VatSysContext()
    {
        try
        {
            if (AfvInstance?.GetValue(null) is { } afv && AfvContext?.GetValue(afv) is SynchronizationContext afvContext)
                return afvContext;
            if (AudioInstance?.GetValue(null) is { } audio && AudioContext?.GetValue(audio) is SynchronizationContext audioContext)
                return audioContext;
        }
        catch (Exception)
        {
        }
        return null;
    }

    // For a WPF event handler: runs it guarded and under vatSys's context (see EnterVatSysContext).
    public static void FromWpf(Action action) => Guard(action)();
}
