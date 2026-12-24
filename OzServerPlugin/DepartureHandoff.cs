using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using vatsys;

namespace OzServerPlugin;

// Hands a departure to the controller on its departure frequency as it gets airborne (issue #17).
//
// The frequency is the one OzStrips would autofill on the strip: the first, in the order the
// aerodrome's autofill file lists them for this flight (DepartureRules), that somebody holds -
//
//   - a sector with that frequency held on OzServer: its owner, whoever is extended into it;
//   - otherwise a controller on the network with that frequency primed (OzStrips' own test), for
//     a controller without the plugin.
//
// The handoff goes to that controller's own sector (PositionCallsign.SectorOf), as SectorTagHandoff
// addresses one: vatSys sends a handoff to a sector somebody is logged on to.
//
// Only a flight this session tracks, seen on the ground and then departed while this session was
// watching - a resumed or reloaded flight that departed earlier is not handed off again - and only
// once per departure. Nothing happens, and vatSys behaves as it always has, when the aerodrome has
// no autofill file, no listed frequency is held, the frequency is this controller's own, the flight
// is already being handed to somebody, or the receiving controller is not yet visible on the
// network (MMI.HandoffJurisdiction would drop the tag to nobody instead - see SectorTagHandoff).
public sealed class DepartureHandoff
{
    readonly OzServerOwnershipTracker _tracker;
    readonly FdrSync _fdrSync;

    // Flights last seen on the ground: departing from this list is what is acted on. vatSys
    // dispatches OnFDRUpdate on pool threads, one task per update.
    readonly ConcurrentDictionary<string, byte> _onGround = new(StringComparer.OrdinalIgnoreCase);

    public DepartureHandoff(OzServerOwnershipTracker tracker, FdrSync fdrSync)
    {
        _tracker = tracker;
        _fdrSync = fdrSync;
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
            // Only aerodromes with an autofill file are watched at all.
            if (fdr.State != FDP2.FDR.FDRStates.STATE_FINISHED && DepartureRules.HasRules(fdr.DepAirport))
                _onGround[fdr.Callsign] = 0;
            return;
        }

        if (!_onGround.TryRemove(fdr.Callsign, out _))
            return;

        HandOff(fdr);
    }

    void HandOff(FDP2.FDR fdr)
    {
        if (!fdr.IsTrackedByMe)
            return;

        // Being handed to somebody already, by hand or by vatSys: that handoff stands.
        if (fdr.HandoffSector != null
            || fdr.State is FDP2.FDR.FDRStates.STATE_HANDOVER or FDP2.FDR.FDRStates.STATE_HANDOVER_FIRST)
            return;

        var frequencies = DepartureRules.DepartureFrequencies(fdr);
        if (frequencies.Count == 0)
        {
            Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - no departure frequency in its autofill rules, left to vatSys",
                "departure_handoff_no_rule", frequencies, null, null);
            return;
        }

        foreach (var frequency in frequencies)
        {
            if (Kilohertz(frequency) is not { } khz)
                continue;

            var holder = Holder(khz);
            if (holder == null)
                continue;

            if (holder.Value.Mine)
            {
                Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - departure frequency {frequency} is this controller's own, kept",
                    "departure_handoff_own_frequency", frequencies, frequency, null);
                return;
            }

            var callsign = holder.Value.Callsign;
            var toSector = PositionCallsign.SectorOf(callsign);
            if (toSector == null || !IsOnline(toSector))
            {
                Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - {frequency} is {callsign}'s, but they are not visible on the network yet; left to vatSys",
                    "departure_handoff_target_not_online", frequencies, frequency, callsign);
                return;
            }

            // On vatSys's UI thread, as its own handoff menu runs; re-checked there, since the
            // controller may have handed the flight on by hand in the meantime.
            var show = UiThread.Guard(() =>
            {
                if (!fdr.IsTrackedByMe || fdr.HandoffSector != null)
                    return;

                // The label as it stands, before the handoff - see SectorTagHandoff.GiveAway.
                _fdrSync.PushNow(fdr);
                MMI.HandoffJurisdiction(fdr, toSector);
                Log(fdr, $"Handed {fdr.Callsign} to {callsign} ({toSector.Name}) on departure from {fdr.DepAirport} - departure frequency {frequency}",
                    "departure_handoff", frequencies, frequency, callsign);
            });
            MMI.InvokeOnGUI(() => show());
            return;
        }

        Log(fdr, $"{fdr.Callsign} departed {fdr.DepAirport} - none of its departure frequencies ({string.Join(", ", frequencies)}) is held, left to vatSys",
            "departure_handoff_none_online", frequencies, null, null);
    }

    // Who holds the frequency: an OzServer sector owner first, then a controller with it primed.
    (bool Mine, string Callsign)? Holder(int khz)
    {
        var sectors = SectorsVolumes.Sectors.Where(s => !s.IsDummy && SectorKilohertz(s.Frequency) == khz).ToList();
        foreach (var sector in sectors)
        {
            if (_tracker.IsMine(sector))
                return (true, Network.Callsign ?? "");
            if (_tracker.ControlledByOthers.TryGetValue(sector.Name, out var owner) && !string.IsNullOrEmpty(owner.Callsign))
                return (false, owner.Callsign);
        }

        var me = Network.Me;
        if (me?.Frequencies?.Any(f => 100000 + f == khz) == true)
            return (true, me.Callsign);

        var atc = (Network.GetOnlineATCs ?? new List<NetworkATC>())
            .FirstOrDefault(a => a.IsRealATC
                                 && !string.IsNullOrEmpty(a.Callsign)
                                 && !a.Callsign.EndsWith("_ATIS", StringComparison.OrdinalIgnoreCase)
                                 && a.Frequencies?.Any(f => 100000 + f == khz) == true);
        return atc == null ? null : (false, atc.Callsign);
    }

    // "123.0" as 123000.
    static int? Kilohertz(string frequency) =>
        decimal.TryParse(frequency, NumberStyles.Float, CultureInfo.InvariantCulture, out var mhz) && mhz is > 100 and < 1000
            ? (int)Math.Round(mhz * 1000)
            : null;

    // A sector's frequency in kHz, whichever unit vatSys holds it in: hertz (124000000), kilohertz,
    // or the FSD form (24000, megahertz less 100, in kilohertz).
    static int SectorKilohertz(uint frequency) => frequency switch
    {
        > 10_000_000 => (int)Math.Round(frequency / 1000.0),
        > 100_000 => (int)frequency,
        _ => 100000 + (int)frequency
    };

    static bool IsOnline(SectorsVolumes.Sector sector) =>
        (Network.GetOnlineATCs ?? new List<NetworkATC>())
            .Any(atc => string.Equals(atc.Callsign, sector.Callsign, StringComparison.Ordinal));

    static void Log(FDP2.FDR fdr, string message, string action, IReadOnlyList<string> frequencies, string? frequency, string? toCallsign) =>
        ActionLog.Log("DepHandoff", message, new
        {
            action,
            fdr_callsign = fdr.Callsign,
            dep_airport = fdr.DepAirport,
            runway = fdr.DepartureRunway?.Name,
            sid = fdr.SID?.Name,
            frequencies = frequencies.ToArray(),
            frequency,
            to_callsign = toCallsign
        });
}
