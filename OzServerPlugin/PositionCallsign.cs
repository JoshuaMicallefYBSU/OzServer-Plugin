using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.RegularExpressions;
using RossCarlson.Vatsim.Network;
using vatsys;

namespace OzServerPlugin;

// The dataset position a controller's callsign stands for.
//
// A controller can log on to a position under a callsign that is not the dataset's:
//
//   ML__APP   a second underscore, for a relief or a second connection. Anyone may use it.
//   ML_I_APP  an instructor's connection. Only an I1 or I3 rating may use it; on anyone else it
//             stands for no position.
//
// Both are ML_APP's. Everything that matches a controller to a sector goes through here (their
// position, what they staff, whose line is whose); the callsign OzServer knows them by stays the
// one they connected with. Comparisons that stand in for one of vatSys's own, which matches the
// callsign exactly (ArrivalSectorGuard, SectorTagHandoff.IsOnline), are left as they are.
static class PositionCallsign
{
    // Lazy, so ML__APP splits as ML / (empty) / APP, and ML-GUN__CTR as ML-GUN / (empty) / CTR.
    static readonly Regex Qualified = new(@"^(?<base>.+?)_(?<mid>I?)_(?<suffix>[A-Za-z]+)$", RegexOptions.IgnoreCase);

    // The last rating seen for each callsign online. A controller who has just logged off is gone
    // from vatSys's list, and their callsign has to mean the same position as it did a moment ago.
    static readonly ConcurrentDictionary<string, NetworkRating> SeenRatings = new(StringComparer.OrdinalIgnoreCase);

    // This session's position, from Network.Me (null until vatSys has published it, as before).
    public static string? Own => Resolve(Network.Me?.Callsign);

    // This session's position, from the connection's own callsign, which is set at once.
    public static string? OwnConnection => Resolve(Network.Callsign);

    // The dataset callsign `callsign` stands for: itself when it is one, or when it stands for none.
    // The rating is looked up: this session's own, or the controller's vatSys lists online.
    public static string? Resolve(string? callsign) => Resolve(callsign, () => RatingOf(callsign));

    public static string? Resolve(string? callsign, NetworkRating? rating) => Resolve(callsign, () => rating);

    // The rating is asked for only when it decides the answer: finding it copies vatSys's online list.
    static string? Resolve(string? callsign, Func<NetworkRating?> rating)
    {
        if (string.IsNullOrEmpty(callsign) || IsSectorCallsign(callsign!))
            return callsign;

        var match = Qualified.Match(callsign!);
        if (!match.Success)
            return callsign;

        if (match.Groups["mid"].Value.Length > 0 && rating() is not (NetworkRating.I1 or NetworkRating.I3))
            return callsign;

        var position = $"{match.Groups["base"].Value}_{match.Groups["suffix"].Value}";
        return SectorsVolumes.Sectors
            .FirstOrDefault(s => string.Equals(s.Callsign, position, StringComparison.OrdinalIgnoreCase))
            ?.Callsign ?? callsign;
    }

    // Whether `callsign` is an instructor's connection (SY_I_APP), whatever the rating. An instructor
    // sits alongside the controller working the position - usually the trainee logged on as SY_APP,
    // often without the plugin - and talks on that frequency when they need to. They hold nothing
    // by position: nothing is granted or claimed for them on logging on, transmitting on a line
    // takes nothing, and they are not counted as staffing the position. They can still take or
    // request sectors deliberately, from the Sectors window. (SY_APP and SY_I_APP online together,
    // 18 Dec 2026: SY_I_APP took the whole SY_APP group, and SY_APP vanished from the console.)
    public static bool IsInstructor(string? callsign)
    {
        if (string.IsNullOrEmpty(callsign))
            return false;
        var match = Qualified.Match(callsign!);
        return match.Success && match.Groups["mid"].Value.Length > 0;
    }

    // Whether this session is an instructor's connection - see IsInstructor.
    public static bool OwnIsInstructor => IsInstructor(Network.Callsign);

    // Whether two callsigns stand for the same position.
    public static bool Same(string? a, string? b) =>
        string.Equals(Resolve(a), Resolve(b), StringComparison.OrdinalIgnoreCase);

    // Whether `callsign` stands for this session's own position.
    public static bool IsOwn(string? callsign) =>
        !string.IsNullOrEmpty(callsign) && string.Equals(Resolve(callsign), OwnConnection, StringComparison.OrdinalIgnoreCase);

    // The sector `callsign` is logged on to, or null.
    public static SectorsVolumes.Sector? SectorOf(string? callsign)
    {
        var position = Resolve(callsign);
        return string.IsNullOrEmpty(position)
            ? null
            : SectorsVolumes.Sectors.FirstOrDefault(s => string.Equals(s.Callsign, position, StringComparison.OrdinalIgnoreCase));
    }

    static bool IsSectorCallsign(string callsign) =>
        SectorsVolumes.Sectors.Any(s => string.Equals(s.Callsign, callsign, StringComparison.OrdinalIgnoreCase));

    static NetworkRating? RatingOf(string? callsign)
    {
        if (string.IsNullOrEmpty(callsign))
            return null;

        if (string.Equals(callsign, Network.Callsign, StringComparison.OrdinalIgnoreCase))
            return Network.Rating;

        var atc = (Network.GetOnlineATCs ?? new System.Collections.Generic.List<NetworkATC>())
            .FirstOrDefault(a => string.Equals(a?.Callsign, callsign, StringComparison.OrdinalIgnoreCase));
        if (atc != null)
            return SeenRatings[callsign!] = atc.Rating;

        return SeenRatings.TryGetValue(callsign!, out var seen) ? seen : null;
    }
}
