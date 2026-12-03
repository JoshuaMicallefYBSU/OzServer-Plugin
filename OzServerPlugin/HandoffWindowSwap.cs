using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using vatsys;

namespace OzServerPlugin;

// Opens SectorHandoffWindow wherever vatSys would open its own Handoff window.
//
// vatSys opens that window from one place, MMI.OpenHandoffMenu - reached from the strip's
// controller field, the label's Handoff item, the Flight Plan window's Handoff button and the
// handoff key - which builds a vatsys.HandoffWindow at the cursor and shows it modally. Nothing in
// that is a plugin hook, and the method itself cannot be replaced without rewriting vatSys's code
// in memory. So the window is swapped as it appears, with a thread-local CBT hook on vatSys's UI
// thread (SetWindowsHookEx(WH_CBT)), which Windows calls as each window is created and activated:
//
//   1. Created: a top-level window titled "Handoff" is moved off screen before it is ever drawn,
//      and where it was meant to be is remembered. Only the title can be checked this early - the
//      window has no WinForms object yet.
//   2. Activated: now it has one. If it is vatsys.HandoffWindow, the FDR it is for is read from its
//      private _fdr, it is closed (which ends vatSys's ShowDialog as a cancel would), and
//      SectorHandoffWindow opens where it would have been. Anything else titled "Handoff" is put
//      back where it was meant to be.
//
// Any surprise - a field that is not there, an exception - puts vatSys's own window back on screen
// and logs why, once: the controller always gets a Handoff window. Nothing is swapped while
// OzServer is disabled.
public static class HandoffWindowSwap
{
    const int WH_CBT = 5;
    const int HCBT_CREATEWND = 3;
    const int HCBT_DESTROYWND = 4;
    const int HCBT_ACTIVATE = 5;
    const int WS_CHILD = 0x40000000;
    const string VatSysWindowType = "vatsys.HandoffWindow";
    const string VatSysWindowTitle = "Handoff";
    // Where a window waits off screen between being created and activated.
    const int OffScreen = -32000;

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct CbtCreateWnd
    {
        public IntPtr lpcs;
        public IntPtr hwndInsertAfter;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CreateStruct
    {
        public IntPtr lpCreateParams;
        public IntPtr hInstance;
        public IntPtr hMenu;
        public IntPtr hwndParent;
        public int cy;
        public int cx;
        public int y;
        public int x;
        public int style;
        public IntPtr lpszName;
        public IntPtr lpszClass;
        public int dwExStyle;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, int dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    static extern int GetCurrentThreadId();

    // Held for as long as the hook is installed: Windows keeps only a pointer to it.
    static HookProc? _proc;
    static IntPtr _hook;
    static Func<FDP2.FDR, System.Drawing.Point, Form?>? _open;
    static bool _reportedFailure;

    // Windows parked off screen at creation, with where they were meant to go. UI thread only.
    static readonly Dictionary<IntPtr, System.Drawing.Point> Parked = new();

    // Set while SectorHandoffWindow itself is being shown: it is titled "Handoff" too.
    static bool _openingOurs;

    // Installs the hook on the calling thread, which must be vatSys's UI thread. open builds (but
    // does not show) the window to use instead, or returns null to keep vatSys's.
    public static void Install(Func<FDP2.FDR, System.Drawing.Point, Form?> open)
    {
        if (_hook != IntPtr.Zero)
            return;

        _open = open;
        _proc = Hook;
        _hook = SetWindowsHookEx(WH_CBT, _proc, IntPtr.Zero, GetCurrentThreadId());
        if (_hook == IntPtr.Zero)
        {
            ActionLog.Log("Ui", $"OzServer's Handoff window couldn't take the place of vatSys's (SetWindowsHookEx failed, error {Marshal.GetLastWin32Error()}) - vatSys's own is used",
                new { action = "handoff_swap_unavailable" });
            return;
        }

        ActionLog.Log("Ui", "OzServer's Handoff window opens in place of vatSys's", new { action = "handoff_swap_installed" });
    }

    public static void Uninstall()
    {
        if (_hook == IntPtr.Zero)
            return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        Parked.Clear();
    }

    // Shows SectorHandoffWindow without the hook taking it for vatSys's.
    public static void ShowOurs(Form window, IWin32Window? owner)
    {
        _openingOurs = true;
        try
        {
            if (owner != null)
                window.Show(owner);
            else
                window.Show();
        }
        finally
        {
            _openingOurs = false;
        }
    }

    static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code == HCBT_CREATEWND)
                OnCreate(wParam, lParam);
            else if (code == HCBT_ACTIVATE)
                OnActivate(wParam);
            else if (code == HCBT_DESTROYWND)
                Parked.Remove(wParam);
        }
        catch (Exception ex)
        {
            ReportOnce($"the window hook failed: {ex.Message}");
        }

        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    static void OnCreate(IntPtr hwnd, IntPtr lParam)
    {
        if (_openingOurs || OzServerMode.Disabled || lParam == IntPtr.Zero)
            return;

        var cbt = Marshal.PtrToStructure<CbtCreateWnd>(lParam);
        if (cbt.lpcs == IntPtr.Zero)
            return;

        var cs = Marshal.PtrToStructure<CreateStruct>(cbt.lpcs);
        // A control inside some window ("Handoff" is also the Flight Plan window's button) is not it.
        if ((cs.style & WS_CHILD) != 0)
            return;
        // A window name is a string pointer; anything below 64K is an atom, not a title.
        if ((long)cs.lpszName < 0x10000 || Marshal.PtrToStringUni(cs.lpszName) != VatSysWindowTitle)
            return;

        Parked[hwnd] = new System.Drawing.Point(cs.x, cs.y);
        cs.x = OffScreen;
        cs.y = OffScreen;
        Marshal.StructureToPtr(cs, cbt.lpcs, false);
    }

    static void OnActivate(IntPtr hwnd)
    {
        if (!Parked.TryGetValue(hwnd, out var meantFor))
            return;
        Parked.Remove(hwnd);

        if (Control.FromHandle(hwnd) is not Form form)
            return;

        // Acted on after the activation, not inside the hook, which must not close the window it is
        // being asked about.
        form.BeginInvoke(new Action(() => Swap(form, meantFor)));
    }

    static void Swap(Form theirs, System.Drawing.Point meantFor)
    {
        if (theirs.IsDisposed)
            return;

        Form? ours = null;
        try
        {
            if (theirs.GetType().FullName == VatSysWindowType && !OzServerMode.Disabled && _open != null)
            {
                var field = theirs.GetType().GetField("_fdr", BindingFlags.Instance | BindingFlags.NonPublic);
                if (field?.GetValue(theirs) is FDP2.FDR fdr)
                    ours = _open(fdr, meantFor);
                else
                    ReportOnce("vatSys's Handoff window no longer carries its flight plan where it used to (_fdr)");
            }
        }
        catch (Exception ex)
        {
            ReportOnce($"OzServer's Handoff window failed to open: {ex.Message}");
            ours?.Dispose();
            ours = null;
        }

        if (ours == null)
        {
            // Not vatSys's Handoff window, or ours could not be made: it goes back where it belongs.
            theirs.Location = meantFor;
            return;
        }

        // Ends vatSys's ShowDialog as a cancel would; vatSys disposes it. Ours is shown once that
        // modal loop has unwound - shown inside it, the loop's ending would take focus straight back
        // off it.
        theirs.Close();
        var owner = Application.OpenForms["MainForm"];
        var show = new Action(() =>
        {
            try
            {
                ShowOurs(ours, owner);
                ours.Activate();
            }
            catch (Exception ex)
            {
                ReportOnce($"OzServer's Handoff window failed to show: {ex.Message}");
            }
        });
        if (owner is { IsHandleCreated: true, IsDisposed: false })
            owner.BeginInvoke(show);
        else
            show();
    }

    static void ReportOnce(string reason)
    {
        if (_reportedFailure)
            return;
        _reportedFailure = true;
        OzErrors.Add(new Exception($"vatSys's own Handoff window is shown instead of OzServer's: {reason}."), "OzServer");
    }
}
