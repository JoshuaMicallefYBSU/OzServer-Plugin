using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using vatsys;

namespace OzServerPlugin;

// Hands a departure to the controller who works it as it gets airborne (issue #17).
//
// The second line. DepartureAuthority settles who that is before take-off, and vatSys then offers the
// flight to them alone; this passes on one that came to this controller all the same, because the
// controller it belongs with is not running a plugin that takes part.
//
// Which controller is DepartureReceiver's: whoever holds its departure frequency, or, with only
// enroute online, whoever owns the TMA above the aerodrome. The frequency is the one on the
// flight's OzStrips strip when one is set there (OzStripsBridge). With none set - no OzStrips window
// open, as for APP working alone - it is those OzStrips would autofill from, in the order the
// aerodrome's autofill file lists them for this flight (DepartureRules). "Holds" is -
//
//   - a sector with that frequency held on OzServer: its owner, whoever is extended into it;
//   - otherwise a controller on the network with that frequency primed (OzStrips' own test), for
//     a controller without the plugin.
//
// The handoff goes to that controller's own sector (PositionCallsign.SectorOf), as SectorTagHandoff
// addresses one: vatSys sends a handoff to a sector somebody is logged on to.
//
// Only a flight this session tracks, or is offered as it departs and accepts, seen on the ground and
// then departed while this session was watching - a resumed or reloaded flight that departed earlier
// is not handed off again (DepartureWatch) - and only once per departure, and only as it gets
// airborne: a departure time entered by hand while the aircraft is still on the ground is vatSys's
// to handle as always. Nothing happens, and vatSys
// behaves as it always has, when OzStrips is not installed, the aerodrome has no autofill file,
// neither the frequency nor the TMA is held, it is this controller's own, the flight is already being
// handed to somebody, or the receiving controller is not yet visible on the network
// (MMI.HandoffJurisdiction would drop the tag to nobody instead - see SectorTagHandoff).
//
// A tower or ground controller has nothing to hand off: vatSys never starts tracking a departure for
// one (FDP2.FDRDeparted), and offers it to the controller of the airspace it is in on their own client.
//
// Decided on vatSys's UI thread, where OzStrips keeps its strips and vatSys's handoff menu runs.
public sealed class DepartureHandoff
{
    readonly OzServerOwnershipTracker _tracker;
    readonly FdrSync _fdrSync;

    // Flights last seen on the ground: departing from this list is what is acted on. vatSys
    // dispatches OnFDRUpdate on pool threads, one task per update.
    readonly ConcurrentDictionary<string, byte> _onGround = new(StringComparer.OrdinalIgnoreCase);

    // vatSys stamps the departure time as the aircraft lifts off, and the radar track can say
    // "airborne" a moment later; a time entered by hand comes with the aircraft still on the ground.
    // So a departure is given this long to be seen airborne before it is taken to be a hand entry.
    static readonly TimeSpan AirborneGrace = TimeSpan.FromSeconds(10);
    static readonly TimeSpan Recheck = TimeSpan.FromSeconds(2);

    // When this session connected: a flight that departed before it was not seen departing.
    DateTime _connectedAt = DateTime.MinValue;

    public DepartureHandoff(OzServerOwnershipTracker tracker, FdrSync fdrSync)
    {
        _tracker = tracker;
        _fdrSync = fdrSync;
        Network.Connected += (_, _) => _connectedAt = DateTime.UtcNow;
        Network.Disconnected += (_, _) => _onGround.Clear();
    }

    public void OnFdrUpdate(FDP2.FDR fdr)
    {
        if (OzServerMode.FlightFeaturesOff || !Network.IsConnected || NetworkIdentity.IsObserver)
            return;
        if (string.IsNullOrEmpty(fdr.Callsign))
            return;

        if (fdr.ATD == DateTime.MaxValue)
        {
            // Only with OzStrips installed, and only at aerodromes with an autofill file.
            if (fdr.State != FDP2.FDR.FDRStates.STATE_FINISHED && OzStripsBridge.Installed && DepartureRules.HasRules(fdr.DepAirport))
                _onGround[fdr.Callsign] = 0;
            return;
        }

        if (!_onGround.TryRemove(fdr.Callsign, out _))
            return;

        // A departure time put back after a reconnect, not a take-off.
        if (!DepartureWatch.IsTakeOff(fdr.ATD, _connectedAt, DateTime.UtcNow))
            return;

        var noticedAt = DateTime.UtcNow;
        OnUiThread(() => Departed(fdr, noticedAt, airborne: false));
    }

    // On the UI thread. Hands off once the aircraft is seen airborne and is this controller's; a
    // departure still on the ground when the grace runs out was entered by hand, and is left to
    // vatSys. `airborne`: it has been seen airborne already, whatever its radar return does now.
    void Departed(FDP2.FDR fdr, DateTime noticedAt, bool airborne)
    {
        // Disconnected, reconnected or the departure cancelled while waiting.
        if (!Network.IsConnected || OzServerMode.FlightFeaturesOff || fdr.ATD == DateTime.MaxValue || noticedAt < _connectedAt)
            return;

        var waited = DateTime.UtcNow - noticedAt;

        if (!airborne && !IsAirborne(fdr))
        {
            if (waited < AirborneGrace)
            {
                LookAgain(fdr, noticedAt, airborne: false);
                return;
            }

            ActionLog.Log("DepHandoff", $"{fdr.Callsign}'s departure time was entered while it was still on the ground at {fdr.DepAirport} - left to vatSys",
                new { action = "departure_handoff_entered_on_ground", fdr_callsign = fdr.Callsign, dep_airport = fdr.DepAirport });
            return;
        }

        switch (DepartureWatch.Next(fdr.IsTrackedByMe, fdr.IsTracked && !fdr.IsTrackedByMe,
                    fdr.State == FDP2.FDR.FDRStates.STATE_HANDOVER_FIRST, waited))
        {
            case DepartureWatch.Step.HandOff:
                HandOff(fdr);
                break;
            case DepartureWatch.Step.Wait:
                LookAgain(fdr, noticedAt, airborne: true);
                break;
        }
    }

    void LookAgain(FDP2.FDR fdr, DateTime noticedAt, bool airborne) =>
        System.Threading.Tasks.Task.Delay(Recheck).ContinueWith(_ => OnUiThread(() => Departed(fdr, noticedAt, airborne)));

    // The radar return says so: a flight with no return is not known to be airborne.
    static bool IsAirborne(FDP2.FDR fdr) => SectorLocator.LiveTrack(fdr) is { } track && !track.OnGround;

    static void OnUiThread(Action action) => MMI.InvokeOnGUI(() => UiThread.Guard(action)());

    // On the UI thread.
    void HandOff(FDP2.FDR fdr)
    {
        if (!fdr.IsTrackedByMe)
            return;

        // The strip's own frequency when the controller (or OzStrips) has set one; the autofill
        // rules otherwise.
        var (choice, frequencies, source) = Receiver(fdr, _tracker);

        // Being handed to somebody already, by hand or by vatSys: that handoff stands.
        if (fdr.HandoffSector != null
            || fdr.State == FDP2.FDR.FDRStates.STATE_HANDOVER)
        {
            Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - already being handed to {fdr.HandoffSector?.Name ?? "somebody"}, left as it is",
                "departure_handoff_already_in_handover", frequencies, null, source);
            return;
        }

        if (frequencies.Count == 0)
        {
            Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - no departure frequency on its strip or in its autofill rules, left to vatSys",
                "departure_handoff_no_rule", frequencies, null, source);
            return;
        }

        if (choice == null)
        {
            Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - nobody holds {string.Join(", ", frequencies)} or the TMA above it, left to vatSys",
                "departure_handoff_none_online", frequencies, null, source);
            return;
        }

        var why = choice.Frequency != null
            ? $"departure frequency {choice.Frequency}, from its {(source == "strip" ? "OzStrips strip" : "autofill rules")}"
            : $"they own the TMA above it ({choice.Sector})";

        if (string.Equals(choice.Callsign, Network.Callsign, StringComparison.OrdinalIgnoreCase))
        {
            Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - kept, it is this controller's own: "
                     + (choice.Frequency != null ? why : $"the TMA above it ({choice.Sector})"),
                "departure_handoff_own", frequencies, choice, source);
            return;
        }

        var toSector = PositionCallsign.SectorOf(choice.Callsign);
        if (toSector == null || !IsOnline(toSector))
        {
            Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - {choice.Callsign}'s ({why}), but they are not visible on the network; left to vatSys",
                "departure_handoff_target_not_online", frequencies, choice, source);
            return;
        }

        // The label as it stands, before the handoff - see SectorTagHandoff.GiveAway.
        _fdrSync.PushNow(fdr);
        MMI.HandoffJurisdiction(fdr, toSector);
        Log(fdr, $"Handed {fdr.Callsign} to {choice.Callsign} ({toSector.Name}) on departure from {fdr.DepAirport} - {why}",
            "departure_handoff", frequencies, choice, source);
    }

    // Who this departure should go to, the frequencies that say so and where they came from. On the
    // UI thread, for the strip. DepartureAuthority asks the same before take-off.
    internal static (DepartureReceiver.Choice? Choice, IReadOnlyList<string> Frequencies, string Source) Receiver(
        FDP2.FDR fdr, OzServerOwnershipTracker tracker)
    {
        var onStrip = OzStripsBridge.DepartureFrequency(fdr);
        var source = onStrip != null ? "strip" : "rules";
        var rules = DepartureRules.DepartureFrequencies(fdr);
        IReadOnlyList<string> frequencies = onStrip != null ? new[] { onStrip } : rules;
        if (frequencies.Count == 0)
            return (null, frequencies, source);

        var aerodrome = Airspace2.GetAirport(fdr.DepAirport)?.LatLong;
        var choice = DepartureReceiver.Choose(aerodrome, frequencies, rules, s => tracker.OwnerOf(s)?.Callsign,
            (khz, sectors) => PrimedBy(khz, sectors, aerodrome));
        return (choice, frequencies, source);
    }

    // The controller with the frequency primed for one of these sectors, for one OzServer has no
    // owner for: this session first, then the nearest to the aerodrome.
    static string? PrimedBy(int khz, IReadOnlyList<SectorsVolumes.Sector> sectors, Coordinate? aerodrome)
    {
        bool Primed(NetworkATC atc) =>
            atc.Frequencies?.Any(f => 100000 + f == khz) == true && DepartureReceiver.PrimedFor(khz, sectors, atc.Position);

        if (Network.Me is { } me && Primed(me))
            return Network.Callsign;

        return (Network.GetOnlineATCs ?? new List<NetworkATC>())
            .Where(a => a.IsRealATC
                        && !string.IsNullOrEmpty(a.Callsign)
                        && !a.Callsign.EndsWith("_ATIS", StringComparison.OrdinalIgnoreCase)
                        && Primed(a))
            .OrderBy(a => aerodrome == null || a.Position == null ? double.MaxValue : Conversions.CalculateDistance(aerodrome, a.Position))
            .FirstOrDefault()?.Callsign;
    }

    static bool IsOnline(SectorsVolumes.Sector sector) =>
        (Network.GetOnlineATCs ?? new List<NetworkATC>())
            .Any(atc => string.Equals(atc.Callsign, sector.Callsign, StringComparison.Ordinal));

    void Log(FDP2.FDR fdr, string message, string action, IReadOnlyList<string> frequencies, DepartureReceiver.Choice? choice, string source) =>
        ActionLog.Log("DepHandoff", message, new
        {
            action,
            source,
            step = choice?.Step,
            fdr_callsign = fdr.Callsign,
            dep_airport = fdr.DepAirport,
            runway = fdr.DepartureRunway?.Name,
            sid = fdr.SID?.Name,
            frequencies = frequencies.ToArray(),
            frequency = choice?.Frequency,
            sector = choice?.Sector,
            to_callsign = choice?.Callsign,
            tma_owners = DepartureReceiver.TmaAbove(Airspace2.GetAirport(fdr.DepAirport)?.LatLong, frequencies)
                .Select(s => $"{s.Name}={_tracker.OwnerOf(s)?.Callsign ?? "-"}").ToArray()
        });
}
