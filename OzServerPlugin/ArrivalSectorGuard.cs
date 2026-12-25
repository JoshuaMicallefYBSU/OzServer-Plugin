using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RossCarlson.Vatsim.Network;
using RossCarlson.Vatsim.Network.PDU;
using vatsys;

namespace OzServerPlugin;

// Stops vatSys taking sectors this controller holds on OzServer off the scope when the controller
// they belong to logs on.
//
// As the network confirms another controller (the IsValidATC answer), vatSys removes the sector
// named by their callsign, and its sub-sectors, from MMI.SectorsControlled and drops the tags inside
// (Network.VATSIM_ClientQueryResponseReceived). On OzServer the airspace stays where it is until it
// is requested and accepted, so the tracker put the sectors straight back (RestoreOwnedToMmi) - five
// times for BN-INL_CTR on 30 Nov 2026 - with the infill flickering and the tags at risk between.
//
// vatSys's handler is replaced, on each connection, by one that passes every answer on to it except
// that one: where the sectors it would remove include any held on OzServer, the rest of what vatSys
// does with the answer is done here instead - the controller is marked valid, the sectors that are
// not held still go, and OnlineATCChanged is raised.
//
// If anything here is not as expected of this vatSys, its own handler is left to run, and the tracker
// and SectorTagHandoff.ProtectTagsFromArrivals go on working around the removal as before.
static class ArrivalSectorGuard
{
    const BindingFlags AnyMember = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly object Gate = new();
    static OzServerOwnershipTracker _tracker = null!;
    static FSDSession? _guarded;
    static bool _failed;

    // The private field behind Network.OnlineATCChanged.
    static readonly FieldInfo? OnlineAtcChanged = typeof(Network).GetField(nameof(Network.OnlineATCChanged), AnyMember);

    public static void Initialise(OzServerOwnershipTracker tracker)
    {
        _tracker = tracker;
        // vatSys builds a new session for every connection. Connected comes before the first answer:
        // answers are asked for only as other controllers are seen. OnlineATCChanged is the backstop.
        Network.Connected += (_, _) => Apply();
        Network.OnlineATCChanged += (_, _) => Apply();
    }

    static void Apply()
    {
        if (_failed || OzServerMode.Disabled)
            return;

        try
        {
            lock (Gate)
            {
                var network = typeof(Network).GetField("Instance", AnyMember)?.GetValue(null);
                var session = typeof(Network).GetField("VATSIM", AnyMember)?.GetValue(network) as FSDSession;
                if (session == null || ReferenceEquals(session, _guarded))
                    return;

                var original = (typeof(FSDSession).GetField(nameof(FSDSession.ClientQueryResponseReceived), AnyMember)?.GetValue(session) as Delegate)
                        ?.GetInvocationList()
                        .OfType<EventHandler<DataReceivedEventArgs<PDUClientQueryResponse>>>()
                        .FirstOrDefault(d => ReferenceEquals(d.Target, network) && d.Method.Name == "VATSIM_ClientQueryResponseReceived");

                if (original == null || OnlineAtcChanged == null)
                {
                    _failed = true;
                    ActionLog.Log("Mmi", "vatSys is left to take sectors off as their controllers log on - its handler was not found",
                        new { action = "arrival_guard_off" });
                    return;
                }

                session.ClientQueryResponseReceived -= original;
                session.ClientQueryResponseReceived += (sender, e) =>
                {
                    if (!TryKeep(e.PDU))
                        original(sender, e);
                };
                _guarded = session;
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            ActionLog.Log("Mmi", $"vatSys is left to take sectors off as their controllers log on - {ex.GetType().Name}: {ex.Message}",
                new { action = "arrival_guard_off" });
        }
    }

    // True when the answer has been dealt with here, and vatSys's own handler must not run.
    static bool TryKeep(PDUClientQueryResponse pdu)
    {
        try
        {
            return Keep(pdu);
        }
        catch (Exception ex)
        {
            // vatSys's handler runs after all, and repeats anything already done here.
            ActionLog.Log("Mmi", $"Couldn't keep sectors through a controller logging on: {ex.Message}");
            return false;
        }
    }

    static bool Keep(PDUClientQueryResponse pdu)
    {
        if (OzServerMode.Disabled || !Network.IsConnected)
            return false;
        if (pdu.QueryType != ClientQueryType.IsValidATC || pdu.From != "SERVER"
            || pdu.Payload.Count != 2 || pdu.Payload[0] != "Y")
            return false;

        var own = Network.Callsign;
        var arrived = pdu.Payload[1];
        if (arrived == own)
            return false;

        var controlled = MMI.SectorsControlled.ToList();
        // What vatSys requires before it removes anything.
        if (!Network.Me.IsRealATC || !controlled.Any(s => s.Callsign == own && !s.IsDummy))
            return false;

        var atc = (Network.GetOnlineATCs ?? new List<NetworkATC>()).FirstOrDefault(a => a.Callsign == arrived);
        var theirs = controlled.FirstOrDefault(s => s.Callsign == arrived);
        if (atc == null || theirs == null)
            return false;

        // The set vatSys's removal takes.
        var removed = controlled
            .Where(s => s.Callsign != own && (s.Equals(theirs) || theirs.SubSectors.Contains(s)))
            .ToList();
        var kept = removed.Where(_tracker.KeepsInVatsys).ToList();
        if (kept.Count == 0)
            return false;

        // Built before anything is changed, so a vatSys whose event differs falls back cleanly.
        var update = new Network.ATCUpdateEventArgs(atc);

        atc.ValidATC = true;

        var others = removed.Where(s => !kept.Contains(s)).ToList();
        if (others.Count > 0)
            MMI.SetControlledSectors(controlled.Where(s => !others.Contains(s)).ToList());

        ActionLog.Log("Mmi",
            $"Kept {string.Join(", ", kept.Select(s => s.Name))} as {arrived} logged on - held on OzServer until requested",
            new
            {
                action = "arrival_sectors_kept",
                arrived,
                sectors = kept.Select(s => s.Name).ToArray(),
                removed = others.Select(s => s.Name).ToArray()
            });

        Raise(update);
        return true;
    }

    // vatSys's own event. The answer counts as dealt with by now, so a subscriber that throws is
    // contained: passed back, it would have vatSys's handler remove the sectors after all.
    static void Raise(Network.ATCUpdateEventArgs update)
    {
        if (OnlineAtcChanged?.GetValue(null) is not EventHandler<Network.ATCUpdateEventArgs> handlers)
            return;

        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<Network.ATCUpdateEventArgs>>())
        {
            try
            {
                handler(null, update);
            }
            catch (Exception ex)
            {
                ActionLog.Log("Mmi", $"An OnlineATCChanged handler failed: {ex.Message}");
            }
        }
    }
}
