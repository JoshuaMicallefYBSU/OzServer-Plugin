using System;
using System.Collections.Generic;
using System.Linq;
using vatsys;

namespace OzServerPlugin;

// Handoffs addressed to a sector rather than a controller (HandoffWindow).
//
// vatSys hands an aircraft to a controller: its handoff menu lists the positions online, and a
// handoff goes to the sector a controller is logged on as. So an aircraft heading into Moree (MNN)
// while Armidale (BN-ARL_CTR) is extending over it has to be handed to ARL - the controller has to
// know who is covering MNN right now. Here the controller names MNN, and the plugin works out who
// that is:
//
//   1. OzServer's record: whoever holds MNN on OzServer (OzServerOwnershipTracker.ControlledByOthers),
//      which covers extensions, relief cover and controllers without the plugin (External). A
//      sector held for a controller whose connection has dropped has nobody to hand to.
//   2. Otherwise vatSys's own picture: a controller online whose position covers MNN as it stands
//      this session (PrimaryPosition.StaffedByOthers) - someone logged on as MNN itself, or a
//      primary whose group takes it in.
//   3. Otherwise nobody covers it, and there is nothing to hand to.
//
// The handoff itself is vatSys's own (MMI.HandoffJurisdiction), addressed to the sector the
// receiving controller is logged on as - the same thing SectorTagHandoff.GiveAway does when a
// sector changes hands. The receiving controller sees an ordinary handoff and accepts it.
public static class HandoffRouting
{
    public enum RouteKind
    {
        // Someone else covers the sector and can be handed to.
        Controller,
        // This controller holds the sector: there is no one to hand to.
        Mine,
        // Someone holds it, but a handoff cannot reach them (disconnected, not yet visible on the
        // network, or their position is not in this dataset). Reason says which.
        Unreachable,
        // Nobody covers it.
        Nobody
    }

    public sealed class Route
    {
        public Route(SectorsVolumes.Sector target, RouteKind kind, string? controller, SectorsVolumes.Sector? address, string reason, bool fromOzServer)
        {
            Target = target;
            Kind = kind;
            Controller = controller;
            Address = address;
            Reason = reason;
            FromOzServer = fromOzServer;
        }

        // The sector the controller chose to hand to.
        public SectorsVolumes.Sector Target { get; }

        public RouteKind Kind { get; }

        // The callsign of whoever covers Target, when anyone does.
        public string? Controller { get; }

        // The sector the handoff is addressed to: the one Controller is logged on as. Null unless
        // Kind is Controller.
        public SectorsVolumes.Sector? Address { get; }

        // One line for the window: who it goes to, or why it cannot go.
        public string Reason { get; }

        // Whether Controller came from OzServer's record rather than from vatSys's online list.
        public bool FromOzServer { get; }

        public bool CanHandOff => Kind == RouteKind.Controller && Address != null;
    }

    // Who a handoff into target would go to, as things stand.
    public static Route Resolve(SectorsVolumes.Sector target, OzServerOwnershipTracker tracker) =>
        Resolve(target, tracker, PrimaryPosition.StaffedByOthers(Network.Me?.Callsign));

    // The same, with PrimaryPosition.StaffedByOthers worked out once by the caller: it walks every
    // controller online, and a window resolving every sector would otherwise do it per sector.
    public static Route Resolve(SectorsVolumes.Sector target, OzServerOwnershipTracker tracker,
        IReadOnlyList<(SectorsVolumes.Sector Sector, string Callsign)> staffedByOthers)
    {
        if (tracker.IsMine(target))
            return new Route(target, RouteKind.Mine, Network.Callsign, null, "You hold this sector", fromOzServer: true);

        if (tracker.ControlledByOthers.TryGetValue(target.Name, out var owner) && !string.IsNullOrEmpty(owner.Callsign))
        {
            if (owner.Dropped)
                return new Route(target, RouteKind.Unreachable, owner.Callsign, null,
                    $"Held for {owner.Callsign}, who has disconnected", fromOzServer: true);

            return ToController(target, owner.Callsign, fromOzServer: true,
                owner.External ? $"{owner.Callsign} (no plugin)" : owner.Callsign);
        }

        var staffing = staffedByOthers.FirstOrDefault(entry => entry.Sector.Equals(target));
        if (staffing.Callsign is { Length: > 0 } callsign)
            return ToController(target, callsign, fromOzServer: false, callsign);

        return new Route(target, RouteKind.Nobody, null, null, "Nobody is covering this sector", fromOzServer: false);
    }

    static Route ToController(SectorsVolumes.Sector target, string callsign, bool fromOzServer, string shownAs)
    {
        // The sector the controller is logged on as, as SectorTagHandoff.GiveAway finds it: vatSys
        // addresses a handoff to a sector, and it has to be one that controller is working.
        var address = SectorsVolumes.Sectors.FirstOrDefault(s =>
            string.Equals(s.Callsign, callsign, StringComparison.OrdinalIgnoreCase));
        if (address == null)
            return new Route(target, RouteKind.Unreachable, callsign, null,
                $"{shownAs} - their position is not in this dataset", fromOzServer);

        // MMI.HandoffJurisdiction sends a handoff only to a controller in Network.OnlineATC; for
        // anyone else it drops the aircraft from tracking instead (see "Deferred handoffs" in
        // SectorTagHandoff). OnlineATC lags a new connection by a few seconds.
        if (!IsVisibleOnNetwork(address.Callsign))
            return new Route(target, RouteKind.Unreachable, callsign, null,
                $"{shownAs} - not visible on the network yet", fromOzServer);

        return new Route(target, RouteKind.Controller, callsign, address, shownAs, fromOzServer);
    }

    // The test MMI.HandoffJurisdiction makes before it sends a handoff: the sector's callsign,
    // exactly, in Network.OnlineATC.
    static bool IsVisibleOnNetwork(string? callsign) =>
        !string.IsNullOrEmpty(callsign)
        && (Network.GetOnlineATCs ?? new List<NetworkATC>())
        .Any(atc => string.Equals(atc.Callsign, callsign, StringComparison.Ordinal));

    // Why this aircraft cannot be handed off by this controller right now, or null if it can.
    public static string? CannotHandOff(FDP2.FDR fdr)
    {
        if (!fdr.IsTrackedByMe)
            return $"{fdr.Callsign} is not under your jurisdiction";

        // vatSys does not cancel a handoff in progress: a second one would leave two controllers
        // offered the aircraft.
        if (fdr.HandoffSector != null
            && fdr.State is FDP2.FDR.FDRStates.STATE_HANDOVER or FDP2.FDR.FDRStates.STATE_HANDOVER_FIRST)
            return $"{fdr.Callsign} is already being handed to {fdr.HandoffSector.Name}";

        return null;
    }

    // Hands fdr to whoever route resolved to. Returns null when the handoff was sent, otherwise
    // why it was not. Re-resolves nothing: the caller resolves just before, so the route is current.
    public static string? HandOff(FDP2.FDR fdr, Route route, FdrSync fdrSync)
    {
        if (CannotHandOff(fdr) is { } refusal)
            return refusal;
        if (!route.CanHandOff)
            return route.Reason;

        // The label as it stands, sent before the handoff, as GiveAway does: the receiving client
        // reads OzServer's record the moment it accepts, and the update the handoff queues only goes
        // out on the next flush.
        fdrSync.PushNow(fdr);
        MMI.HandoffJurisdiction(fdr, route.Address!);

        ActionLog.Log("Tag",
            $"Handed {fdr.Callsign} to {route.Controller} ({route.Address!.Name}) for {route.Target.Name}"
            + (route.FromOzServer ? ", who holds it on OzServer" : ", who covers it on the network"),
            new
            {
                action = "sector_handoff",
                fdr_callsign = fdr.Callsign,
                target_sector = route.Target.Name,
                to_callsign = route.Controller,
                to_sector = route.Address.Name,
                from_ozserver = route.FromOzServer
            });
        return null;
    }

    // The sector the aircraft enters next on its route, as vatSys's own Handoff window works it out
    // (vatsys.HandoffWindow.LoadSectors): the first boundary crossing still ahead whose sector is not
    // the one controlling it now. Also skipped here: a sector this controller holds, which there is
    // nobody to hand to.
    //
    // vatSys then swaps a sector nobody is logged on as for the smallest online group covering it.
    // That is not done here: HandoffRouting.Resolve finds whoever covers the sector itself.
    public static SectorsVolumes.Sector? NextSector(FDP2.FDR fdr, OzServerOwnershipTracker tracker)
    {
        var controlling = fdr.ControllingSector;
        var now = DateTime.UtcNow;
        foreach (var segment in fdr.ParsedRoute.ToList())
        {
            if (segment.Type != FDP2.FDR.ExtractedRoute.Segment.SegmentTypes.ZPOINT
                || segment.Tag is not SectorsVolumes.Volume volume
                || segment.ETO <= now)
                continue;

            var sector = SectorsVolumes.FindSector(volume);
            // Read once and null-checked: vatSys's Sector.Equals throws on a null argument.
            if (sector == null || (controlling != null && controlling.Equals(sector)) || tracker.IsMine(sector))
                continue;

            return sector;
        }

        return null;
    }

    // vatSys's Handoff window's "Other": controllers online whose callsign is not any handoff
    // sector's, handed to through a stand-in sector carrying their callsign, as vatSys does.
    public static List<NetworkATC> OtherControllers() =>
        (Network.GetOnlineATCs ?? new List<NetworkATC>())
        .Where(atc => atc.IsRealATC
                      && !SectorsVolumes.Sectors.Any(s => s.HandoffEligible
                                                          && string.Equals(s.Callsign, atc.Callsign, StringComparison.OrdinalIgnoreCase)))
        .OrderBy(atc => atc.Callsign, StringComparer.OrdinalIgnoreCase)
        .ToList();

    // SectorsVolumes.CreateDummySector, which is internal: the sector vatSys's own "Other" hands to.
    // Null if vatSys no longer has it.
    public static SectorsVolumes.Sector? StandInSector(string callsign)
    {
        var create = typeof(SectorsVolumes).GetMethod("CreateDummySector",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
            null, new[] { typeof(string) }, null);
        return create?.Invoke(null, new object[] { callsign }) as SectorsVolumes.Sector;
    }
}
