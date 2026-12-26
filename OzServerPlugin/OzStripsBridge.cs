using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using vatsys;

namespace OzServerPlugin;

// What OzStrips, loaded alongside in vatSys, has on a flight's strip - through its public API only
// (MaxRumsey.OzStripsPlugin.GUI in GUI.dll, as its XML documentation describes it):
//
//   MainFormController.Instance                the open OzStrips window's controller, null when closed
//   MainFormController.GetStripByFDR(FDR)      "Gets a strip correlated for an FDR"
//   Strip.DepartureFrequency                   "Gets or sets the set departure frequency"
//
// Found by name at run time, so OzServer neither ships nor references OzStrips, and a version that
// renames any of them reads as "no strip" rather than failing. Strips exist only while the OzStrips
// window is open: a controller without it (APP alone, say) has none, and DepartureHandoff falls back
// to the aerodrome's autofill rules. On vatSys's UI thread, where OzStrips keeps its strips.
static class OzStripsBridge
{
    const string ControllerType = "MaxRumsey.OzStripsPlugin.GUI.MainFormController";

    // Looked for again while not found, in case OzStrips loads after this plugin first asks.
    static readonly TimeSpan LookAgainAfter = TimeSpan.FromMinutes(1);
    static DateTime _lookedAt = DateTime.MinValue;
    static Type? _type;
    static PropertyInfo? _instance;
    static MethodInfo? _getStrip;
    static PropertyInfo? _departureFrequency;

    static readonly Regex Frequency = new(@"\b1\d{2}\.\d{1,3}\b", RegexOptions.Compiled);

    // Whether OzStrips is loaded in this vatSys at all.
    public static bool Installed
    {
        get
        {
            Find();
            return _type != null;
        }
    }

    // The departure frequency set on the flight's strip, as "123.0", or null: OzStrips not loaded,
    // its window closed, no strip for the flight, or none set on it.
    public static string? DepartureFrequency(FDP2.FDR fdr)
    {
        Find();
        if (_instance == null || _getStrip == null || _departureFrequency == null)
            return null;

        try
        {
            var controller = _instance.GetValue(null);
            if (controller == null)
                return null;

            var strip = _getStrip.Invoke(controller, new object[] { fdr });
            if (strip == null)
                return null;

            var text = _departureFrequency.GetValue(strip) as string;
            return string.IsNullOrWhiteSpace(text) ? null : Frequency.Match(text).Value is { Length: > 0 } match ? match : null;
        }
        catch (Exception ex)
        {
            ErrorThrottle.Report("ozstrips-strip", $"Couldn't read {fdr.Callsign}'s OzStrips strip: {ex.Message}", ex);
            return null;
        }
    }

    static readonly object Gate = new();

    static void Find()
    {
        lock (Gate)
            FindLocked();
    }

    static void FindLocked()
    {
        if (_type != null || DateTime.UtcNow - _lookedAt < LookAgainAfter)
            return;
        _lookedAt = DateTime.UtcNow;

        try
        {
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(ControllerType, throwOnError: false))
                .FirstOrDefault(found => found != null);
            if (type == null)
                return;
            _type = type;

            _instance = type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            _getStrip = type.GetMethod("GetStripByFDR", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(FDP2.FDR) }, null);
            _departureFrequency = _getStrip?.ReturnType.GetProperty("DepartureFrequency", BindingFlags.Public | BindingFlags.Instance);

            ActionLog.Log("DepHandoff", _instance != null && _getStrip != null && _departureFrequency != null
                    ? "OzStrips found: departures use the frequency set on their strip"
                    : "OzStrips is loaded but its strips can't be read (a version this plugin doesn't know?): departures use the autofill rules",
                new
                {
                    action = "ozstrips_bridge",
                    found = _departureFrequency != null,
                    assembly = type.Assembly.GetName().ToString(),
                    // None means no departure is ever handed off here.
                    autofill_files = DepartureRules.FileCount()
                });
        }
        catch (Exception ex)
        {
            ErrorThrottle.Report("ozstrips-find", $"Couldn't look for OzStrips: {ex.Message}", ex);
        }
    }
}
