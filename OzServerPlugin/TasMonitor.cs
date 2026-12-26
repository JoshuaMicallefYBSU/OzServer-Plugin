using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using vatsys;

namespace OzServerPlugin;

// Checks the TAS each tracked flight is flying against its flight plan, as the OzTAS plugin did,
// and reports it to OzServer for the website's /console (TAS). Nothing is shown to the controller.
//
// vatSys estimates each waypoint from the flight plan's TAS. When the aircraft passes a waypoint,
// the time it took (its ATO) is compared with the estimate vatSys made for that waypoint when the
// previous one was passed: the difference is how far off the filed TAS is. Between waypoints the
// aircraft's groundspeed projects the same difference ahead, so a flight drifting out is seen
// before it reaches the next point.
//
// A leg only counts if, all the way along it, the aircraft:
//   - stayed within LevelBand of its RFL (cruising, not climbing or descending to it);
//   - was not vectored: no heading in its label (LabelOpData "H270", "HDG 270") ...
//   - ... and not more than OffRouteNm off the leg it was meant to be flying.
// A leg that breaks any of them is not counted when its waypoint is passed, late or not.
//
// Only flights this controller tracks, so each flight is reported by one client: the one
// tracking it.
public sealed class TasMonitor
{
    static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(15);
    const int LevelBand = 4000;
    const double OffRouteNm = 5;

    // A heading in the label: H270, HDG 270, LH090, RH 180.
    static readonly Regex HeadingInLabel = new(@"(?<![A-Z])(?:HDG|LH|RH|H)\s?[0-3]\d{2}(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    sealed class Leg
    {
        public int Overflown = int.MinValue;
        // The waypoint being flown to, and vatSys's TAS-based estimate for it when the last one was passed.
        public string? Waypoint;
        public DateTime? Eto;
        // When the leg began (the ATO of the waypoint it starts from), and the TAS it is timed at:
        // what the console's recommended TAS is worked out from.
        public DateTime? Start;
        public int? Tas;
        // Why this leg will not count, once anything has broken it.
        public string? Spoiled;
        public OzServerTasResultDto? Last;
    }

    readonly OzServerApiClient _api = new();
    readonly Dictionary<string, Leg> _legs = new(StringComparer.OrdinalIgnoreCase);
    readonly Timer _timer;
    int _running;

    public TasMonitor()
    {
        _timer = new Timer(_ => _ = CheckAsync(), null, CheckInterval, CheckInterval);
        Network.Disconnected += (_, _) => { lock (_legs) _legs.Clear(); };
    }

    async Task CheckAsync()
    {
        if (OzServerMode.FlightFeaturesOff || !Network.IsConnected || NetworkServer.Current == null || NetworkIdentity.Current == null)
            return;
        if (Interlocked.Exchange(ref _running, 1) == 1)
            return;
        try
        {
            var flights = Check();
            var result = await _api.ReportTasAsync(flights).ConfigureAwait(false);
            TakeOver(result.Legs);
        }
        catch (Exception ex)
        {
            ActionLog.Log("Tas", $"Couldn't report the TAS checks: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    // Legs OzServer carried over for flights picked up part way along one - after a reconnect, a
    // vatSys restart or a handoff - from whoever reported them before. Timed from here as though
    // this client had seen the previous waypoint passed itself. ML-ELW_CTR restarted vatSys between
    // DOSEL and ARRAN (14 Dec 2026), and VOZ867's ARRAN went untimed.
    void TakeOver(IEnumerable<OzServerTasCarriedLegDto> carried)
    {
        lock (_legs)
        {
            foreach (var c in carried)
            {
                if (!_legs.TryGetValue(c.Callsign, out var leg) || leg.Eto != null
                    || !string.Equals(leg.Waypoint, c.Waypoint, StringComparison.OrdinalIgnoreCase))
                    continue;

                leg.Eto = c.Eto.ToUniversalTime();
                leg.Start = c.LegStart?.ToUniversalTime();
                leg.Tas = c.LegTas ?? leg.Tas;
                leg.Spoiled ??= c.LegSpoiled;
                leg.Last ??= c.Last;
            }
        }
    }

    List<OzServerTasFlightDto> Check()
    {
        var now = DateTime.UtcNow;
        var flights = new List<OzServerTasFlightDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var fdr in FDP2.GetFDRs.ToList())
        {
            if (string.IsNullOrEmpty(fdr.Callsign) || !fdr.IsTrackedByMe)
                continue;
            try
            {
                if (CheckOne(fdr, now) is { } flight)
                {
                    flights.Add(flight);
                    seen.Add(fdr.Callsign);
                }
            }
            catch (Exception)
            {
                // The route was being re-parsed on vatSys's thread: the next check has it.
            }
        }

        lock (_legs)
        {
            foreach (var gone in _legs.Keys.Where(callsign => !seen.Contains(callsign)).ToList())
                _legs.Remove(gone);
        }
        return flights;
    }

    OzServerTasFlightDto? CheckOne(FDP2.FDR fdr, DateTime now)
    {
        if (SectorLocator.LiveTrack(fdr) is not { LatLong: { } position } track)
            return null;
        var route = fdr.ParsedRoute.ToList();
        var overflown = fdr.ParsedRoute.OverflownIndex;
        var next = NextWaypoint(route, overflown);
        if (next < 0)
            return null;

        Leg leg;
        lock (_legs)
        {
            if (!_legs.TryGetValue(fdr.Callsign, out leg!))
                _legs[fdr.Callsign] = leg = new Leg();
        }

        if (leg.Overflown != overflown)
        {
            // A waypoint passed since the last check: the leg to it is done.
            if (leg.Overflown != int.MinValue && leg.Waypoint != null && leg.Eto is { } eto)
            {
                var passed = route.Take(overflown + 1).LastOrDefault(s => s.Intersection?.Name == leg.Waypoint && Time(s.ATO) != null);
                if (passed != null && leg.Spoiled == null)
                {
                    var ato = Time(passed.ATO)!.Value;
                    leg.Last = new OzServerTasResultDto
                    {
                        Waypoint = leg.Waypoint, Eto = eto, Ato = ato, DeltaSeconds = (int)Math.Round((ato - eto).TotalSeconds),
                        Start = leg.Start, Tas = leg.Tas
                    };
                }
            }

            // The next leg starts, with vatSys's estimate for its end as it stands now. A flight
            // first seen part way along a leg has no estimate of its own - it may no longer be the
            // TAS-based one - and takes over the one OzServer kept from whoever reported the flight
            // before (TakeOver); with none kept, it waits for the next waypoint.
            var target = route[next];
            leg.Waypoint = target.Intersection?.Name;
            // An estimate a controller entered (IsPETO) leaves vatSys's own, TAS-based one in SETO.
            leg.Eto = leg.Overflown == int.MinValue ? null : Time(target.IsPETO ? target.SETO : target.ETO);
            leg.Start = leg.Overflown == int.MinValue || overflown < 0 ? null : Time(route[overflown].ATO) ?? now;
            leg.Tas = fdr.TAS > 0 ? fdr.TAS : null;
            leg.Spoiled = null;
            leg.Overflown = overflown;
        }

        // What breaks the leg, checked every time.
        var altitude = track.CorrectedAltitude;
        string? breaks = null;
        if (fdr.RFL > 0 && altitude != -1 && Math.Abs(altitude - fdr.RFL) > LevelBand)
            breaks = "level";
        else if (!string.IsNullOrEmpty(fdr.LabelOpData) && HeadingInLabel.IsMatch(fdr.LabelOpData))
            breaks = "vectored";
        else if (OffRoute(route, overflown, next, position) is { } off && off > OffRouteNm)
            breaks = "off_route";
        leg.Spoiled ??= breaks;

        // Where the aircraft will be at its groundspeed, against the estimate.
        DateTime? projected = null;
        if (leg.Eto != null && track.GroundSpeed > 50 && route[next].Intersection?.LatLong is { } end)
            projected = now + TimeSpan.FromHours(DistanceNm(position, end) / track.GroundSpeed);

        return new OzServerTasFlightDto
        {
            Callsign = fdr.Callsign,
            Waypoint = leg.Waypoint,
            Eto = leg.Eto,
            LegStart = leg.Eto != null ? leg.Start : null,
            LegTas = leg.Eto != null ? leg.Tas : null,
            Projected = projected,
            ProjectedDeltaSeconds = projected is { } p && leg.Eto is { } e ? (int)Math.Round((p - e).TotalSeconds) : null,
            Last = leg.Last,
            // Whether this leg still counts, and why not if it does not.
            Status = breaks ?? leg.Spoiled ?? (leg.Eto == null ? "waiting" : "monitoring"),
            LegSpoiled = leg.Spoiled,
            Altitude = altitude != -1 ? altitude : null,
            Rfl = fdr.RFL > 0 ? fdr.RFL : null,
            Tas = fdr.TAS > 0 ? fdr.TAS : null,
            GroundSpeed = track.GroundSpeed > 0 ? (int)Math.Round(track.GroundSpeed) : null
        };
    }

    // The next point of the route to be flown: a real waypoint, not a sector crossing or a trial.
    static int NextWaypoint(List<FDP2.FDR.ExtractedRoute.Segment> route, int overflown)
    {
        for (var i = Math.Max(0, overflown + 1); i < route.Count; i++)
        {
            var segment = route[i];
            if (segment?.Intersection?.LatLong != null
                && segment.Type != FDP2.FDR.ExtractedRoute.Segment.SegmentTypes.ZPOINT
                && segment.Type != FDP2.FDR.ExtractedRoute.Segment.SegmentTypes.TRIAL)
                return i;
        }
        return -1;
    }

    // How far, in nautical miles, the aircraft is off the leg from the last waypoint passed to the
    // next one. Null before the first waypoint is passed.
    static double? OffRoute(List<FDP2.FDR.ExtractedRoute.Segment> route, int overflown, int next, Coordinate position)
    {
        var from = route.Take(Math.Max(0, overflown + 1)).LastOrDefault(s =>
            s?.Intersection?.LatLong != null && s.Type != FDP2.FDR.ExtractedRoute.Segment.SegmentTypes.ZPOINT)?.Intersection?.LatLong;
        var to = route[next].Intersection?.LatLong;
        if (from == null || to == null)
            return null;

        // Flat earth around the aircraft, longitude scaled to its latitude: plenty for a few miles.
        var k = Math.Cos(position.Latitude * Math.PI / 180);
        double X(Coordinate c) => (c.Longitude - position.Longitude) * k * 60;
        double Y(Coordinate c) => (c.Latitude - position.Latitude) * 60;
        double ax = X(from), ay = Y(from), bx = X(to), by = Y(to);
        double dx = bx - ax, dy = by - ay, length2 = dx * dx + dy * dy;
        var t = length2 == 0 ? 0 : Math.Max(0, Math.Min(1, -(ax * dx + ay * dy) / length2));
        double cx = ax + t * dx, cy = ay + t * dy;
        return Math.Sqrt(cx * cx + cy * cy);
    }

    static double DistanceNm(Coordinate a, Coordinate b)
    {
        double ToRad(double d) => d * Math.PI / 180;
        var dLat = ToRad(b.Latitude - a.Latitude);
        var dLon = ToRad(b.Longitude - a.Longitude);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(ToRad(a.Latitude)) * Math.Cos(ToRad(b.Latitude)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * 3440.065 * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    static DateTime? Time(DateTime value) => FdrSync.RouteTime(value);
}
