using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using vatsys;

namespace OzServerPlugin;

// How many enroute positions one controller may work at once (issue #11): their own primary plus
// four extensions, or six once they have 150 hours controlling at C1 or above. Each position is one
// VSCS frequency - a primary with its sub-sectors counts once, a sub-sector held on its own counts
// once - so the limit is also what keeps the VSCS panel workable.
//
// Hours are the controller's ATC sessions at C1 and every rating above it, from VATSIM's public
// session history, fetched once per connection. Until they arrive, or if VATSIM cannot be reached, the higher limit applies: a
// slow API must never stop a controller extending.
//
// Enforced here, in the plugin, wherever this controller adds a position themselves: a transmit
// press (AfvSectorClaimer.CheckActive), the Sectors window (OzServerSectorsWindow.StageSectorChange)
// and a request (OzServerOwnershipTracker.RequestHeldSectorAsync). Never on a logon, a resume or a
// handover the controller did not ask for, and never by taking anything away.
//
// Only for a controller logged on as a CTR or FSS position: any other logon (APP, TWR and the rest)
// is not limited and its hours are never looked up.
static class ExtensionLimit
{
    const double ExperiencedHours = 150;
    const int Extensions = 4;
    const int ExperiencedExtensions = 6;

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    // Null until known for this connection.
    static double? _hours;
    static int _session;

    public static void Initialise()
    {
        Network.Connected += (_, _) =>
        {
            var session = ++_session;
            _hours = null;
            _ = FetchAsync(session);
        };
        Network.Disconnected += (_, _) => _session++;
    }

    // The logon primary included.
    public static int MaxPositions => 1 + (_hours is { } hours && hours < ExperiencedHours ? Extensions : ExperiencedExtensions);

    static async Task FetchAsync(int session)
    {
        // Network.Me lags Connected; the identity this session logged on with does not.
        var cid = 0;
        for (var i = 0; i < 20 && cid == 0; i++)
        {
            cid = NetworkIdentity.CidOrZero;
            if (cid == 0)
                await Task.Delay(500);
        }
        if (cid == 0 || session != _session || !AppliesToThisConnection)
            return;

        try
        {
            var hours = await ControllerHoursAsync(cid).ConfigureAwait(false);
            if (session != _session)
                return;
            _hours = hours;
            ActionLog.Log("Primary", $"{hours:0} hours at C1 and above - up to {MaxPositions - 1} enroute extensions",
                new { action = "extension_limit", hours, max_positions = MaxPositions });
        }
        catch (Exception ex)
        {
            ActionLog.Log("Primary", $"Couldn't read controller hours from VATSIM ({ex.Message}) - allowing {MaxPositions - 1} extensions",
                new { action = "extension_limit_unknown", max_positions = MaxPositions });
        }
    }

    // VATSIM network ratings C1 (5) to I3 (10).
    const int FirstControllerRating = 5;
    const int LastControllerRating = 10;
    const int PageSize = 1000;

    // Every ATC session at C1 and above, added up the way stats.vatsim.net does. VATSIM's
    // /members/{cid}/stats totals leave some sessions out (a 24-hour session counted on
    // stats.vatsim.net was missing from them), so they are not used.
    static async Task<double> ControllerHoursAsync(int cid)
    {
        double hours = 0;
        for (var offset = 0; ; offset += PageSize)
        {
            var body = await Http.GetStringAsync($"https://api.vatsim.net/v2/members/{cid}/atc?limit={PageSize}&offset={offset}").ConfigureAwait(false);
            var page = JObject.Parse(body);
            var items = page["items"] as JArray ?? new JArray();
            foreach (var item in items)
            {
                var connection = item["connection_id"];
                var rating = connection?.Value<int?>("rating") ?? 0;
                if (connection == null || rating < FirstControllerRating || rating > LastControllerRating)
                    continue;
                var start = connection.Value<DateTime?>("start");
                var end = connection.Value<DateTime?>("end");
                if (start is { } s && end is { } e && e > s)
                    hours += (e - s).TotalHours;
            }
            var total = page.Value<int?>("count") ?? 0;
            if (items.Count < PageSize || offset + items.Count >= total)
                return hours;
        }
    }

    public static bool IsEnroute(SectorsVolumes.Sector sector) => IsEnrouteCallsign(sector.Callsign);

    static bool IsEnrouteCallsign(string callsign) =>
        callsign != null
        && (callsign.EndsWith("_CTR", StringComparison.OrdinalIgnoreCase) || callsign.EndsWith("_FSS", StringComparison.OrdinalIgnoreCase));

    // Whether this session logged on as a CTR or FSS position, the only logons the limit applies to.
    static bool AppliesToThisConnection => IsEnrouteCallsign(Network.Callsign);

    // The enroute positions among `held`: each sector not covered by another of them.
    public static List<SectorsVolumes.Sector> Positions(IEnumerable<SectorsVolumes.Sector> held)
    {
        var list = held.Where(s => s != null && !s.IsDummy && IsEnroute(s)).Distinct().ToList();
        return list
            .Where(s => !list.Any(other => !other.Equals(s) && PrimaryPosition.CoveredBy(other).Any(c => c.Equals(s))))
            .ToList();
    }

    // Whether adding `sector` to what is `held` stays within the limit. Anything that does not add
    // a position - TMA or tower airspace, a sector already covered, a group taking in positions
    // already held - is always allowed, as is anything for a logon that is not CTR or FSS.
    public static bool Allows(SectorsVolumes.Sector sector, IEnumerable<SectorsVolumes.Sector> held)
    {
        if (!AppliesToThisConnection)
            return true;

        var before = held.ToList();
        var after = Positions(before.Append(sector)).Count;
        return after <= MaxPositions || after <= Positions(before).Count;
    }

    // "Unable to add sector XXX, Maximum of 8 ENR Sectors has already been reached." - the wording
    // issue #11 asks for, with this controller's own maximum.
    public static void ReportFull(SectorsVolumes.Sector sector)
    {
        ActionLog.Log("Primary", $"Not adding {sector.Name} - already at {MaxPositions} enroute positions",
            new { action = "extension_limit_reached", sector = sector.Name, max_positions = MaxPositions, hours = _hours });

        var message = $"Unable to add sector {sector.Name}, Maximum of {MaxPositions} ENR Sectors has already been reached."
                      + Environment.NewLine + Environment.NewLine
                      + (_hours is { } hours && hours < ExperiencedHours
                          ? $"Controllers with under {ExperiencedHours:0} hours at C1 and above may work their own position and {Extensions} extensions. Refer ATS Policy 2.13.3 for details."
                          : $"Controllers may work their own position and {ExperiencedExtensions} extensions. Refer ATS Policy 2.13.3 for details.")
                      + " Release a sector first to add another.";

        // MMI.InvokeOnGUI posts to vatSys's UI thread as it is given, so the work is contained here.
        var show = UiThread.Guard(() =>
        {
            var notice = new SectorNoticeWindow(message, "Maximum sectors reached");
            if (System.Windows.Forms.Application.OpenForms["MainForm"] is System.Windows.Forms.Form mainForm)
                notice.Show(mainForm);
            else
                notice.Show();
            notice.BringToFront();
        });
        MMI.InvokeOnGUI(() => show());
    }
}
