using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using vatsys;

namespace OzServerPlugin;

// Settles who works each departure before it takes off, so vatSys gives it to them itself.
//
// As a flight lifts off, each controller's vatSys looks at its own copy of the flight plan: if
// ControllingSector is one of the sectors controlled there, the flight is offered to that controller
// (FDP2.FDRDeparted). vatSys fills the sector in beforehand from the profile's fixed rules, or with
// the sector of whoever activated the flight plan, so with SY_APP and SY_DEP both online a departure
// of SY_DEP's went to SY_APP.
//
// Every Interval, this reports the sector each departure still on the ground should go to
// (DepartureHandoff.Receiver: the frequency on its OzStrips strip, else the aerodrome's autofill
// rules, and who holds it), and the server answers with one sector per flight, the same for
// everybody (the API's departure-authority.ts). Each client writes that sector to its own copy, and
// again whenever vatSys changes it. The answer leaves out a flight whose next controller is not
// running a plugin that does this: their vatSys would not know the flight was theirs, and nobody
// would be offered it. DepartureHandoff deals with those once they are airborne.
//
// Only flights nobody tracks, not yet departed, preactive or coordinated. Once coordinated, vatSys
// lets only the holder of the controlling sector change the flight plan, so that right goes to the
// next controller with it.
public sealed class DepartureAuthority
{
    static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    // An answer older than this, with OzServer out of reach, is not written any more. What has been
    // written stays.
    static readonly TimeSpan AnswerLasts = TimeSpan.FromSeconds(35);

    readonly OzServerOwnershipTracker _tracker;
    readonly OzServerApiClient _api = new();
    readonly System.Threading.Timer _timer;
    int _running;

    // Written whole, read from vatSys's update threads.
    volatile Dictionary<string, OzServerDepartureAuthorityDto> _answer = new();
    long _answeredAt;

    // What each flight's sector was before this changed it, to go back to when there is no answer for
    // it any more.
    readonly ConcurrentDictionary<string, (SectorsVolumes.Sector? Before, SectorsVolumes.Sector Set)> _written =
        new(StringComparer.OrdinalIgnoreCase);

    // What was last settled for each flight not yet seen to depart, and since when, for the take-off
    // log. Kept a while after the server stops naming it.
    sealed class Settled
    {
        public OzServerDepartureAuthorityDto To = null!;
        public DateTime Since;
        public DateTime LastNamed;
    }

    static readonly TimeSpan SettledKept = TimeSpan.FromMinutes(5);
    readonly ConcurrentDictionary<string, Settled> _settled = new(StringComparer.OrdinalIgnoreCase);
    DateTime _connectedAt = DateTime.MinValue;

    public DepartureAuthority(OzServerOwnershipTracker tracker)
    {
        _tracker = tracker;
        Network.Connected += (_, _) => _connectedAt = DateTime.UtcNow;
        Network.Disconnected += (_, _) =>
        {
            _answer = new();
            _written.Clear();
            _settled.Clear();
        };
        _timer = new System.Threading.Timer(_ => OnUiThread(Report), null, Interval, Interval);
    }

    static bool Off => OzServerMode.FlightFeaturesOff || !Network.IsConnected || NetworkIdentity.IsObserver
                       || NetworkServer.Current == null || NetworkIdentity.Current == null;

    static bool Waiting(FDP2.FDR fdr) =>
        !string.IsNullOrEmpty(fdr.Callsign) && fdr.ATD == DateTime.MaxValue && !fdr.IsTracked
        && fdr.State is FDP2.FDR.FDRStates.STATE_PREACTIVE or FDP2.FDR.FDRStates.STATE_COORDINATED;

    // Seen in the air without a departure time: just off the ground, or a flight that left long ago
    // and is being restored after a reconnect. Neither is settled or changed.
    static bool Airborne(FDP2.FDR fdr) => SectorLocator.LiveTrack(fdr) is { OnGround: false };

    // On the UI thread, where OzStrips keeps its strips.
    void Report()
    {
        if (Off || Interlocked.Exchange(ref _running, 1) == 1)
            return;

        try
        {
            var flights = new List<OzServerDepartureDto>();
            if (OzStripsBridge.Installed)
            {
                foreach (var fdr in FDP2.GetFDRs.ToList())
                {
                    if (!Waiting(fdr) || !DepartureRules.HasRules(fdr.DepAirport) || Airborne(fdr))
                        continue;
                    var (choice, _, source) = DepartureHandoff.Receiver(fdr, _tracker);
                    if (choice?.Sector != null)
                        flights.Add(new OzServerDepartureDto { Callsign = fdr.Callsign, Sector = choice.Sector, Source = source });
                }
            }
            _ = SendAsync(flights);
        }
        catch
        {
            Interlocked.Exchange(ref _running, 0);
            throw;
        }
    }

    async System.Threading.Tasks.Task SendAsync(List<OzServerDepartureDto> flights)
    {
        try
        {
            var result = await _api.ReportDeparturesAsync(flights).ConfigureAwait(false);
            var answer = new Dictionary<string, OzServerDepartureAuthorityDto>(StringComparer.OrdinalIgnoreCase);
            foreach (var departure in result.Departures)
                answer[departure.Callsign] = departure;
            Remember(answer.Values);
            Interlocked.Exchange(ref _answeredAt, DateTime.UtcNow.Ticks);
            _answer = answer;
            OnUiThread(ApplyAll);
        }
        catch (Exception ex)
        {
            // Nothing the controller can do about it, and departures go as vatSys sends them. Also an
            // OzServer older than this plugin, which has no such address.
            ActionLog.Log("DepHandoff", $"Couldn't settle who departures go to: {ex.Message}", new { action = "departure_authority_failed" });
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    void Remember(IEnumerable<OzServerDepartureAuthorityDto> departures)
    {
        var now = DateTime.UtcNow;
        foreach (var to in departures)
        {
            var same = _settled.TryGetValue(to.Callsign, out var last) && last.To.Sector == to.Sector && last.To.ControllerCallsign == to.ControllerCallsign;
            _settled[to.Callsign] = new Settled { To = to, Since = same ? last!.Since : now, LastNamed = now };
        }
        foreach (var old in _settled.Where(s => now - s.Value.LastNamed > SettledKept).ToList())
            _settled.TryRemove(old.Key, out _);
    }

    void ApplyAll()
    {
        if (Off)
            return;

        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var fdr in FDP2.GetFDRs.ToList())
        {
            if (!Waiting(fdr))
                continue;
            present.Add(fdr.Callsign);
            Apply(fdr);
        }

        // Departed, cancelled or gone.
        foreach (var callsign in _written.Keys.Where(c => !present.Contains(c)).ToList())
            _written.TryRemove(callsign, out _);
    }

    // vatSys sets the sector again as a flight plan is activated or its data changes. Raised on pool
    // threads.
    public void OnFdrUpdate(FDP2.FDR fdr)
    {
        if (fdr.ATD != DateTime.MaxValue)
        {
            if (!Off && !string.IsNullOrEmpty(fdr.Callsign) && _settled.TryRemove(fdr.Callsign, out var settled)
                && DepartureWatch.IsTakeOff(fdr.ATD, _connectedAt, DateTime.UtcNow))
            {
                var takeOff = new TakeOff(settled, fdr.ControllingSector?.Name, DateTime.UtcNow);
                OnUiThread(() => Departed(fdr, takeOff));
            }
            return;
        }

        if (Off || !Waiting(fdr) || !_answer.TryGetValue(fdr.Callsign, out var next)
            || string.Equals(fdr.ControllingSector?.Name, next.Sector, StringComparison.OrdinalIgnoreCase))
            return;
        OnUiThread(() => Apply(fdr));
    }

    // ---- the take-off log ---------------------------------------------------------------------
    //
    // One line for each departure that was settled for this controller, or came to them all the same:
    // whether it did, how long they took to accept it, and whether what was settled was out of date -
    // worked out afresh at that moment, somebody else's. That last is what the interval between
    // reports costs. The server logs the rest, for every controller, under "Departure".

    sealed class TakeOff
    {
        public readonly Settled Settled;
        public readonly string? SectorAtTakeOff;
        public readonly DateTime At;
        public bool Asked;
        public bool Offered;
        public string? FreshSector;
        public string? FreshController;

        public TakeOff(Settled settled, string? sectorAtTakeOff, DateTime at)
        {
            Settled = settled;
            SectorAtTakeOff = sectorAtTakeOff;
            At = at;
        }
    }

    // On the UI thread, every couple of seconds until the flight is somebody's or the offer lapses.
    void Departed(FDP2.FDR fdr, TakeOff takeOff)
    {
        if (Off || takeOff.At < _connectedAt || fdr.ATD == DateTime.MaxValue)
            return;

        if (!takeOff.Asked)
        {
            takeOff.Asked = true;
            if (OzStripsBridge.Installed && DepartureRules.HasRules(fdr.DepAirport))
            {
                var fresh = DepartureHandoff.Receiver(fdr, _tracker).Choice;
                takeOff.FreshSector = fresh?.Sector;
                takeOff.FreshController = fresh?.Callsign;
            }
        }

        var offered = fdr.State == FDP2.FDR.FDRStates.STATE_HANDOVER_FIRST;
        takeOff.Offered |= offered;
        var waited = DateTime.UtcNow - takeOff.At;
        var step = DepartureWatch.Next(fdr.IsTrackedByMe, fdr.IsTracked && !fdr.IsTrackedByMe, offered, waited);
        if (step == DepartureWatch.Step.Wait)
        {
            System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(1)).ContinueWith(_ => OnUiThread(() => Departed(fdr, takeOff)));
            return;
        }

        var to = takeOff.Settled.To;
        var forMe = string.Equals(to.ControllerCallsign, Network.Callsign, StringComparison.OrdinalIgnoreCase);
        var mine = step == DepartureWatch.Step.HandOff;
        if (!forMe && !mine && !takeOff.Offered)
            return;

        var outOfDate = takeOff.FreshController != null
                        && !string.Equals(takeOff.FreshController, to.ControllerCallsign, StringComparison.OrdinalIgnoreCase);
        var result = mine ? "accepted" : fdr.IsTracked ? "taken_by_other" : takeOff.Offered ? "not_accepted" : "not_offered";
        ActionLog.Log("DepHandoff",
            $"{fdr.Callsign} departed {fdr.DepAirport}, settled for {to.ControllerCallsign} ({to.Sector}): "
            + result switch
            {
                "accepted" => $"accepted here after {waited.TotalSeconds:0}s",
                "taken_by_other" => $"taken by {fdr.ControllerTracking?.Callsign} after {waited.TotalSeconds:0}s",
                "not_accepted" => "offered here and not accepted",
                _ => "not offered here"
            }
            + (outOfDate ? $" - out of date, by then it was {takeOff.FreshController}'s ({takeOff.FreshSector})" : ""),
            new
            {
                action = "departure_take_off",
                result,
                fdr_callsign = fdr.Callsign,
                dep_airport = fdr.DepAirport,
                settled_for_me = forMe,
                settled_controller = to.ControllerCallsign,
                settled_sector = to.Sector,
                settled_seconds_before = Math.Round((takeOff.At - takeOff.Settled.Since).TotalSeconds),
                sector_at_take_off = takeOff.SectorAtTakeOff,
                offered = takeOff.Offered,
                waited_seconds = Math.Round(waited.TotalSeconds),
                tracked_by = fdr.ControllerTracking?.Callsign,
                fresh_controller = takeOff.FreshController,
                fresh_sector = takeOff.FreshSector,
                out_of_date = outOfDate
            });
    }

    // On the UI thread.
    void Apply(FDP2.FDR fdr)
    {
        if (Off || !Waiting(fdr) || Airborne(fdr))
            return;
        if (DateTime.UtcNow.Ticks - Interlocked.Read(ref _answeredAt) > AnswerLasts.Ticks)
            return;

        if (!_answer.TryGetValue(fdr.Callsign, out var next))
        {
            // No longer settled - the next controller has logged off, say. Put back only if it is
            // still what was written here.
            if (_written.TryRemove(fdr.Callsign, out var written) && written.Set.Equals(fdr.ControllingSector))
                Write(fdr, written.Before);
            return;
        }

        if (string.Equals(fdr.ControllingSector?.Name, next.Sector, StringComparison.OrdinalIgnoreCase))
            return;
        var sector = SectorsVolumes.Sectors.FirstOrDefault(s => !s.IsDummy && string.Equals(s.Name, next.Sector, StringComparison.OrdinalIgnoreCase));
        if (sector == null)
            return;

        var from = fdr.ControllingSector;
        var known = _written.TryGetValue(fdr.Callsign, out var last);
        _written[fdr.Callsign] = (from, sector);
        Write(fdr, sector);

        // Once per flight and sector, not each time vatSys has to be put right.
        if (!known || !last.Set.Equals(sector))
        {
            ActionLog.Log("DepHandoff", $"{fdr.Callsign} goes to {next.ControllerCallsign} ({sector.Name}) when it departs {fdr.DepAirport}", new
            {
                action = "departure_authority_set",
                fdr_callsign = fdr.Callsign,
                dep_airport = fdr.DepAirport,
                sector = sector.Name,
                from_sector = from?.Name,
                to_callsign = next.ControllerCallsign,
                state = fdr.State.ToString()
            });
        }
    }

    static void Write(FDP2.FDR fdr, SectorsVolumes.Sector? sector)
    {
        fdr.ControllingSector = sector;
        // Its colour on the scope follows the sector.
        if (MMI.FindTrack(fdr) is { } track)
            MMI.SetTrackState(track);
    }

    static void OnUiThread(Action action) => MMI.InvokeOnGUI(() => UiThread.Guard(action)());
}
