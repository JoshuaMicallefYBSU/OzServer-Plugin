using System;

namespace OzServerPlugin;

// When DepartureHandoff acts on a flight that has just been given a departure time. Kept apart from
// it, and free of vatSys, so it can be run against recorded departures.
//
// Two things are easily got wrong:
//
//   - A departure time appearing is not always a take-off. After a reconnect vatSys has every flight
//     without one until it is restored from OzServer or worked back from its position, long after the
//     aircraft left. On 26 Dec ML-GUN_CTR reconnected and handed two flights to SY_APP that had left
//     Sydney 18 and 44 minutes earlier.
//   - The flight is not yet this controller's as it lifts off. vatSys (FDP2.FDRDeparted) offers it to
//     whoever has its sector - STATE_HANDOVER_FIRST, flashing, for two minutes - and it is theirs
//     only once they accept. Looked at once, at take-off, it was nobody's, and every real departure
//     was passed over without a word.
static class DepartureWatch
{
    // vatSys works the departure time back from the first position it has on the route, so a real
    // take-off's is a minute or two old by the time it is seen.
    static readonly TimeSpan Recent = TimeSpan.FromMinutes(5);

    // vatSys's own limit on the offer (FDP2.HANDOFF_FIRST_TIMEOUT_MS, two minutes) and a little over.
    static readonly TimeSpan OfferLasts = TimeSpan.FromSeconds(130);

    // vatSys sets the departure time before it makes the offer, so a flight can be neither offered
    // nor held for a moment.
    static readonly TimeSpan Settling = TimeSpan.FromSeconds(10);

    public enum Step { Wait, HandOff, Leave }

    // Whether the flight took off just now, while this session was connected to see it.
    public static bool IsTakeOff(DateTime atd, DateTime connectedAt, DateTime now) =>
        atd != DateTime.MaxValue && atd >= connectedAt && now - atd <= Recent;

    // What to do about an airborne departure `waited` after it was noticed. `offered` is
    // STATE_HANDOVER_FIRST. Once an offer has lapsed the flight is left alone: a controller who picks
    // it up later has chosen to work it.
    public static Step Next(bool trackedByMe, bool trackedByOther, bool offered, TimeSpan waited)
    {
        if (trackedByOther)
            return Step.Leave;
        if (offered)
            return waited < OfferLasts ? Step.Wait : Step.Leave;
        if (trackedByMe)
            return Step.HandOff;
        return waited < Settling ? Step.Wait : Step.Leave;
    }
}
