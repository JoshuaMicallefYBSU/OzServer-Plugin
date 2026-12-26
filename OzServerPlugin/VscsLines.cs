using System;
using System.Collections.Generic;
using System.Linq;
using vatsys;

namespace OzServerPlugin;

// Puts this controller on the frequency of a position they hold but have no line for, and on
// Transmit.
//
// vatSys builds the VSCS panel once per session, from the logon station and its AFV group
// (Audio.LoadFrequencies -> AFV.GetFrequencies with searchGroup). A position gained later - by an
// accepted request, a claim in the Sectors window, or a resume after reconnecting - gets no line.
// BN-TRS_CTR was handed the TRT group by BN-TRT_CTR and had nothing to transmit TRT on.
//
// The line has to be transmitting, not only loaded: taking over a position means working its
// frequency. It also matters wherever VatpacPlugin's sector handling could not be switched off
// (VatpacSectors). Its Sectors.CheckActive runs on
// every VSCS change and takes out of MMI.SectorsControlled any controlled sector whose line is on
// the panel but not transmitting (ML_APP lost MAV, MAW, MDN and MDS that way on each transmit
// press), dropping every tag inside it. So the line is switched on in the same
// Audio.VSCSFrequenciesChanged that announces it - synchronously, on whatever thread vatSys raises
// it - ahead of VatpacPlugin's handler. vatSys builds its plugins in the order
// Directory.GetFiles lists the Plugins folder (vatsys.Plugin.Plugins), alphabetical on NTFS, so
// OzServer subscribes first; that is not guaranteed. Should VatpacPlugin get there first, the
// tracker puts the sector back (RestoreOwnedToMmi), though tags inside it may have been dropped.
//
// A full panel (vatSys refuses a ninth frequency) gives up an idle line - one neither receiving
// nor transmitting, and not a position this controller holds - to make room.
static class VscsLines
{
    const int MaxLines = 8;

    // How long a line is waited for: its AFV station lookup, and after a reconnect the network's
    // confirmation of the session as a controller (as AfvSectorClaimer's transmit restore waits).
    // A station with no transceivers is never added (Audio.AddVSCSFrequency); the wait then ends
    // with a log line.
    static readonly TimeSpan PendingWindow = TimeSpan.FromSeconds(45);

    // How long a line waits for AFV to connect before it is asked for: AFV comes up some way behind
    // the network connection, ~25 s for ML-ELW_CTR on 14 Dec 2026.
    static readonly TimeSpan AfvWaitWindow = TimeSpan.FromMinutes(2);
    // How often a line that came back without transceivers is asked for again.
    const int MaxReloads = 2;

    sealed class Pending
    {
        public string SectorName = "";
        public string Reason = "";
        public DateTime Until;
        // Asked of vatSys (Audio.LoadFrequency) - only once AFV is connected; see LoadNow.
        public bool Loaded;
        public int Reloads;
    }

    // A line vatSys added without a single transceiver: asked for before AFV was connected, its
    // station lookup failed ("AFV: Could not find frequency") and it was left on the panel dead.
    // ML-ELW_CTR (14 Dec 2026) had BLA, MUN and WON asked for 25 s before AFV came up; all three
    // failed, were "put on Transmit" here, and carried nothing.
    //
    // vatSys keeps both lists internal, so they are read by reflection. Unreadable, no line is
    // taken as dead.
    public static bool IsDead(VSCSFrequency line) => TransceiverCount(line) == 0;

    const System.Reflection.BindingFlags Internal = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    static readonly System.Reflection.PropertyInfo? TransceiversProperty = typeof(VSCSFrequency).GetProperty("Transceivers", Internal);
    static readonly System.Reflection.PropertyInfo? StationTransceiversProperty = typeof(VSCSFrequency).GetProperty("StationTransceivers", Internal);

    // How many transceivers a line has, or null if that cannot be read.
    public static int? TransceiverCount(VSCSFrequency line)
    {
        if (TransceiversProperty == null && StationTransceiversProperty == null)
            return null;
        try
        {
            return ((TransceiversProperty?.GetValue(line) as System.Collections.ICollection)?.Count ?? 0)
                   + ((StationTransceiversProperty?.GetValue(line) as System.Collections.ICollection)?.Count ?? 0);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // By VSCS line name (the station callsign). Guarded by itself.
    static readonly Dictionary<string, Pending> _pending = new(StringComparer.OrdinalIgnoreCase);
    static OzServerOwnershipTracker? _tracker;

    // The line this class is taking off the panel right now, on the thread doing it. vatSys clears
    // Transmit and Receive on a line before removing it (Audio.RemoveVSCSFrequency), and both
    // setters raise their event - which AfvSectorClaimer reads as the controller pressing Idle,
    // taking the sector out of MMI with its tags and releasing it on OzServer. A line removed here
    // is one whose sector is kept. Per line, not a plain flag: the removal also raises
    // VSCSFrequenciesChanged, and ApplyPending can switch another line on from inside it.
    [ThreadStatic] static VSCSFrequency? _removingLine;

    // Whether a line, by name, is one a reconnect has yet to put back on Transmit. Set by
    // AfvSectorClaimer.
    public static Func<string, bool>? AwaitingRestore { private get; set; }

    // Whether a line, by name, has to stay off Transmit until the logon position's line is on, so
    // that one is the primary frequency. Set by AfvSectorClaimer (WaitsForOwnLine).
    public static Func<string, bool>? WaitsForPrimary { private get; set; }

    // Switches on whatever pending line may go on now. On vatSys's UI thread.
    public static void ApplyPendingNow() => UiThread.Guard(ApplyPending)();

    public static bool IsRemoving(VSCSFrequency line) => ReferenceEquals(_removingLine, line);

    // AFV.Connected is raised from AFV's own thread; the panel is vatSys's UI.
    static void RunOnUiThread(Action action)
    {
        if (System.Windows.Forms.Application.OpenForms["MainForm"] is System.Windows.Forms.Control { IsHandleCreated: true } mainForm
            && mainForm.InvokeRequired)
            mainForm.BeginInvoke(UiThread.Guard(action));
        else
            UiThread.Guard(action)();
    }

    static void RemoveLine(VSCSFrequency line)
    {
        _removingLine = line;
        try
        {
            Audio.RemoveFrequency(line);
        }
        finally
        {
            _removingLine = null;
        }
    }

    // Called once at plugin load, before VatpacPlugin subscribes to the same events - see the
    // class comment.
    public static void Initialise(OzServerOwnershipTracker tracker)
    {
        _tracker = tracker;
        Audio.VSCSFrequenciesChanged += (_, _) => UiThread.Guard(ApplyPending)();
        // Transmit is refused until the network has confirmed the session as a controller - the
        // gate vatSys's own Transmit button uses - so a resume's lines wait for it.
        Network.ValidATCChanged += (_, _) => UiThread.Guard(ApplyPending)();
        // Lines are only asked for once AFV is up - see LoadNow.
        AFV.Connected += (_, _) => RunOnUiThread(ApplyPending);
        Network.Disconnected += (_, _) =>
        {
            lock (_pending)
                _pending.Clear();
        };
    }

    // The group primaries among `sectors` - those not covered by another of them - each go on
    // Transmit. TRT, ASH, KIY, DAW and DAE are one position: only TRT's line is wanted.
    //
    // A sector under a primary this controller already holds is worked on that primary's line, as
    // MAE is under BLA: it gets no line of its own. ML-MUN_CTR, holding ASP, lost BKE (8 Dec 2026)
    // and claimed it back alone in the Sectors window - BKE was the only sector gained, so it
    // counted as a primary and its line was added and put on Transmit, five times over.
    public static void TransmitOn(IEnumerable<SectorsVolumes.Sector> sectors, string reason)
    {
        var list = sectors.Where(s => s != null && !s.IsDummy).ToList();
        var held = _tracker?.Owned.ToList() ?? new List<SectorsVolumes.Sector>();
        var underHeld = new List<SectorsVolumes.Sector>();
        var primaries = new List<SectorsVolumes.Sector>();
        foreach (var s in list)
        {
            if (list.Any(other => other.Name != s.Name && PrimaryPosition.CoveredBy(other).Any(c => c.Name == s.Name)))
                continue;

            if (PrimaryPosition.HeldCover(s, held) is { } cover)
            {
                ActionLog.Log("Primary", $"No VSCS line for {s.Name} - worked on {cover.Name}'s line ({reason})", new
                {
                    action = "vscs_line_skipped_under_held_primary",
                    sector = s.Name,
                    primary = cover.Name,
                    reason
                });
                if (!underHeld.Any(u => u.Equals(cover)))
                    underHeld.Add(cover);
                continue;
            }

            primaries.Add(s);
        }

        foreach (var sector in primaries)
        {
            if (IsOtherTier(sector))
            {
                ActionLog.Log("Primary", $"Left {sector.Name}'s VSCS line alone - {reason}, but not this position's ENR/APP tier", new
                {
                    action = "vscs_transmit_skipped_other_tier",
                    sector = sector.Name,
                    station = sector.Callsign,
                    own_callsign = Network.Callsign,
                    reason
                });
                continue;
            }

            TransmitOn(sector, reason);
        }

        // The held primaries too: an idle line of the sub-sector just gained under one is cleared
        // the same way.
        RemoveSubSectorLines(primaries.Concat(underHeld.Where(u => !primaries.Any(p => p.Equals(u)))), reason);
    }

    // Automatic transmit stays within this position's own tier: an enroute controller is put on
    // enroute lines, an approach controller on APP/DEP lines, never one onto the other's. ENR
    // covering an approach unit's airspace after it logs off keeps the airspace, not the frequency.
    // Positions that are neither (TWR, FMP, ...), and sectors that are neither, are not restricted.
    static bool IsOtherTier(SectorsVolumes.Sector sector)
    {
        var own = Network.Callsign;
        if (string.IsNullOrEmpty(own))
            return false;

        var ownEnroute = own.EndsWith("_CTR", StringComparison.OrdinalIgnoreCase) || own.EndsWith("_FSS", StringComparison.OrdinalIgnoreCase);
        var ownTma = own.EndsWith("_APP", StringComparison.OrdinalIgnoreCase) || own.EndsWith("_DEP", StringComparison.OrdinalIgnoreCase);

        return (ownEnroute && PrimaryPosition.IsTmaSector(sector))
               || (ownTma && PrimaryPosition.IsEnrouteSector(sector));
    }

    // The lines of sub-sectors this controller now works through their primary's line (issue #11):
    // the airspace is answered on the primary's frequency, so they only clog the panel. Left alone:
    // a line that is transmitting (the controller chose to) or was before a reconnect that has yet to
    // put it back, the logon station's, one waiting to be switched on, and a sub-sector somebody else
    // holds (a neighbour's frequency worth keeping).
    //
    // Also what keeps VatpacPlugin's Sectors.CheckActive off them: it drops any controlled sector
    // whose line is on the panel without transmitting, and every tag inside it with it (PHR, on
    // PH_APP's logon on 23 Nov 2026).
    //
    // A TMA sub-sector's line is not removed - see KeepsOwnLine.
    static void RemoveSubSectorLines(IEnumerable<SectorsVolumes.Sector> primaries, string reason)
    {
        if (OzServerMode.Disabled || !Network.IsConnected)
            return;

        List<string> waiting;
        lock (_pending)
            waiting = _pending.Keys.ToList();

        // Asked once for the whole pass: it looks through vatSys's event handlers.
        var keepTmaLines = VatpacSectors.Quiet;

        foreach (var primary in primaries)
        {
            var stations = PrimaryPosition.CoveredBy(primary)
                .Where(s => !s.Equals(primary) && _tracker?.IsMine(s) == true)
                .Where(s => !(keepTmaLines && KeepsOwnLine(s)))
                .Select(s => s.Callsign)
                .Where(station => !string.IsNullOrEmpty(station)
                                  && !string.Equals(station, primary.Callsign, StringComparison.OrdinalIgnoreCase)
                                  && !string.Equals(station, PositionCallsign.OwnConnection, StringComparison.OrdinalIgnoreCase)
                                  && !waiting.Contains(station, StringComparer.OrdinalIgnoreCase))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var line in Audio.VSCSFrequencies.Where(f => stations.Contains(f.Name) && !f.Transmit && AwaitingRestore?.Invoke(f.Name) != true).ToList())
            {
                try
                {
                    RemoveLine(line);
                    ActionLog.Log("Primary", $"Removed VSCS line {line.Name} - worked on {primary.Name}'s line ({reason})", new
                    {
                        action = "vscs_subsector_line_removed",
                        removed = line.Name,
                        primary = primary.Name,
                        reason
                    });
                }
                catch (Exception ex)
                {
                    ErrorThrottle.Report("vscs-remove:" + line.Name, $"Couldn't remove the VSCS line {line.Name}: {ex.Message}", ex);
                }
            }
        }
    }

    // A TMA (approach or departure) sub-sector keeps its line: a controller holding a terminal area
    // expects its frequencies on the panel (SY_APP, 30 Nov 2026, was left with 128.3 alone after
    // being handed the ten Sydney TMA sectors, and added the other seven back by hand). Left as
    // vatSys loaded it - idle, for the controller to switch on or not - and never put on Transmit
    // here.
    //
    // Only while VatpacSectors.Quiet (see RemoveSubSectorLines): with VatpacPlugin's sector
    // handling still running, a held sector whose line sits idle on the panel is taken out of
    // vatSys with its tags on every VSCS change, so the line is removed as before.
    static bool KeepsOwnLine(SectorsVolumes.Sector subSector) => PrimaryPosition.IsTmaSector(subSector);

    // HF frequencies cannot be cross-coupled, but vatSys couples every line that is transmitting
    // (AFV.UpdateTransceivers) whether it is HF or not. So an HF line is never added or put on
    // Transmit here, and no other line is put on Transmit while one is: BN-TSN_FSS gained FLD, and
    // its HF frequency was added and coupled to their own. Which HF line to talk on is the
    // controller's choice.
    //
    // vatSys knows a line is HF once it is loaded. Before that, a flight service station (_FSS) is
    // taken to be: the dataset's frequencies for them are the VHF aliases.
    public static bool IsHf(SectorsVolumes.Sector sector)
    {
        var line = Audio.VSCSFrequencies.FirstOrDefault(f => string.Equals(f.Name, sector.Callsign, StringComparison.OrdinalIgnoreCase));
        return line != null
            ? line.IsHF
            : sector.Callsign?.EndsWith("_FSS", StringComparison.OrdinalIgnoreCase) == true;
    }

    // An HF line, other than this one, is transmitting.
    public static bool TransmittingOnHf(string? exceptStation) =>
        Audio.VSCSFrequencies.Any(f => f.IsHF && f.Transmit && !string.Equals(f.Name, exceptStation, StringComparison.OrdinalIgnoreCase));

    public static void TransmitOn(SectorsVolumes.Sector sector, string reason)
    {
        if (OzServerMode.Disabled || !Network.IsConnected || NetworkIdentity.IsObserver)
            return;

        var station = sector.Callsign;
        if (string.IsNullOrEmpty(station))
            return;

        // The logon station's line is vatSys's own, and the tracker puts it on Transmit itself
        // when the position is gained.
        if (string.Equals(station, PositionCallsign.OwnConnection, StringComparison.OrdinalIgnoreCase))
            return;

        if (IsHf(sector))
        {
            ActionLog.Log("Primary", $"Left {sector.Name}'s VSCS line alone - {reason}, but HF is never cross-coupled", new
            {
                action = "vscs_transmit_skipped_hf",
                sector = sector.Name,
                station,
                reason
            });
            return;
        }

        var lines = Audio.VSCSFrequencies;
        var line = lines.FirstOrDefault(f => string.Equals(f.Name, station, StringComparison.OrdinalIgnoreCase));
        if (line != null && line.Transmit && line.Receive && !IsDead(line))
            return;

        Pending pending;
        lock (_pending)
        {
            _pending.TryGetValue(station, out var before);
            // Asked for already: kept as it is, with this reason, so a retry neither asks vatSys
            // a second time nor waits any longer.
            pending = before ?? new Pending { Until = DateTime.UtcNow + (Audio.IsAFVConnected ? PendingWindow : AfvWaitWindow) };
            pending.SectorName = sector.Name;
            pending.Reason = reason;
            _pending[station] = pending;
        }

        // On the panel already (or dead there, to be asked for again): ApplyPending sees to it.
        if (line != null || pending.Loaded)
        {
            ApplyPending();
            return;
        }

        if (!Audio.IsAFVConnected)
        {
            ActionLog.Log("Primary", $"VSCS line for {sector.Name} ({station}) waits for AFV to connect - {reason}", new
            {
                action = "vscs_line_waiting_for_afv",
                sector = sector.Name,
                station,
                reason
            });
            return;
        }

        LoadNow(station, pending);
    }

    // Asks vatSys for a pending line. Only once AFV is connected: before then its station lookup
    // fails, and vatSys leaves a dead line - see IsDead.
    static void LoadNow(string station, Pending pending)
    {
        var sector = SectorsVolumes.Sectors.FirstOrDefault(s => s.Name == pending.SectorName);
        if (sector == null)
        {
            lock (_pending)
                _pending.Remove(station);
            return;
        }

        if (Audio.VSCSFrequencies.Count >= MaxLines && !MakeRoom(sector))
        {
            lock (_pending)
                _pending.Remove(station);
            return;
        }

        try
        {
            pending.Loaded = true;
            pending.Until = DateTime.UtcNow + PendingWindow;
            Audio.LoadFrequency(station, false);
            ActionLog.Log("Primary", $"Adding a VSCS line for {sector.Name} ({station}) - {pending.Reason}", new
            {
                action = "vscs_line_requested",
                sector = sector.Name,
                station,
                reason = pending.Reason,
                reload = pending.Reloads
            });
        }
        catch (Exception ex)
        {
            lock (_pending)
                _pending.Remove(station);
            ErrorThrottle.Report("vscs-line:" + station, $"Couldn't add a VSCS line for {sector.Name}: {ex.Message}", ex);
        }
    }

    // Removes one idle line to make room for `forSector`'s. Never the logon station's, a line that
    // is receiving or transmitting, one waiting to be switched on, or the line of a position this
    // controller holds on OzServer.
    static bool MakeRoom(SectorsVolumes.Sector forSector)
    {
        List<string> waiting;
        lock (_pending)
            waiting = _pending.Keys.ToList();

        var idle = Audio.VSCSFrequencies
            .Where(f => !f.Transmit && !f.Receive)
            .Where(f => !string.Equals(f.Name, PositionCallsign.OwnConnection, StringComparison.OrdinalIgnoreCase))
            .Where(f => !waiting.Contains(f.Name, StringComparer.OrdinalIgnoreCase))
            .Where(f => !IsHeldHere(f.Name))
            .ToList();

        // The last idle line: vatSys loads the logon station and its nearest group members first.
        var victim = idle.LastOrDefault();
        if (victim == null)
        {
            ActionLog.Log("Primary", $"No VSCS line added for {forSector.Name} - all {MaxLines} frequencies are in use", new
            {
                action = "vscs_line_not_added_full",
                sector = forSector.Name,
                station = forSector.Callsign,
                lines = Audio.VSCSFrequencies.Select(f => f.Name).ToArray()
            });
            return false;
        }

        RemoveLine(victim);
        ActionLog.Log("Primary", $"Removed idle VSCS line {victim.Name} to make room for {forSector.Name}", new
        {
            action = "vscs_line_removed_for_room",
            removed = victim.Name,
            sector = forSector.Name,
            station = forSector.Callsign
        });
        return true;
    }

    static bool IsHeldHere(string station)
    {
        var sector = SectorsVolumes.Sectors.FirstOrDefault(s => string.Equals(s.Callsign, station, StringComparison.OrdinalIgnoreCase));
        return sector != null && _tracker?.IsMine(sector) == true;
    }

    // Switches on every requested line that has arrived. Runs synchronously from vatSys's events -
    // see the class comment.
    static void ApplyPending()
    {
        List<KeyValuePair<string, Pending>> work;
        lock (_pending)
        {
            if (_pending.Count == 0)
                return;
            work = _pending.ToList();
        }

        foreach (var entry in work)
        {
            var station = entry.Key;
            var pending = entry.Value;

            if (DateTime.UtcNow > pending.Until)
            {
                lock (_pending)
                    _pending.Remove(station);
                ActionLog.Log("Primary", pending.Loaded
                    ? $"VSCS line for {pending.SectorName} ({station}) didn't come on within {PendingWindow.TotalSeconds:0}s"
                    : $"VSCS line for {pending.SectorName} ({station}) not added - AFV didn't connect within {AfvWaitWindow.TotalMinutes:0} min", new
                {
                    action = "vscs_line_timed_out",
                    sector = pending.SectorName,
                    station,
                    reason = pending.Reason,
                    loaded = pending.Loaded,
                    afv_connected = Audio.IsAFVConnected
                });
                continue;
            }

            if (!Network.IsConnected)
                continue;

            var line = Audio.VSCSFrequencies.FirstOrDefault(f => string.Equals(f.Name, station, StringComparison.OrdinalIgnoreCase));

            // Dead on the panel - asked for before AFV was up. Taken off, and asked for again once
            // AFV is connected; a line still dead after MaxReloads is left to the controller. Not
            // a line this class asked for itself with AFV up: that one is trusted as vatSys gave it.
            if (line != null && !pending.Loaded && IsDead(line) && !line.IsHF)
            {
                if (pending.Reloads >= MaxReloads)
                {
                    lock (_pending)
                        _pending.Remove(station);
                    ActionLog.Log("Primary", $"VSCS line for {pending.SectorName} ({station}) has no transceivers after {MaxReloads} tries - left as it is", new
                    {
                        action = "vscs_line_dead",
                        sector = pending.SectorName,
                        station,
                        reason = pending.Reason,
                        afv_connected = Audio.IsAFVConnected
                    });
                    continue;
                }

                ActionLog.Log("Primary", $"VSCS line for {pending.SectorName} ({station}) came without transceivers - asking for it again", new
                {
                    action = "vscs_line_dead_reload",
                    sector = pending.SectorName,
                    station,
                    reason = pending.Reason,
                    afv_connected = Audio.IsAFVConnected
                });
                pending.Reloads++;
                pending.Loaded = false;
                pending.Until = DateTime.UtcNow + AfvWaitWindow;
                RemoveLine(line);
                line = null;
            }

            if (line == null)
            {
                if (!pending.Loaded && Audio.IsAFVConnected)
                    LoadNow(station, pending);
                continue;
            }

            if (!Network.ValidATC)
                continue;

            // After a reconnect, the logon position's line comes on first and is the primary
            // frequency - see AfvSectorClaimer.OwnLineFirstWait. Kept pending; the restore's next
            // pass runs this again.
            if (WaitsForPrimary?.Invoke(station) == true)
                continue;

            lock (_pending)
                _pending.Remove(station);

            // Handed on, or released, while the line was loading: not this controller's to talk on.
            var sector = SectorsVolumes.Sectors.FirstOrDefault(s => s.Name == pending.SectorName);
            if (sector == null || _tracker?.IsMine(sector) != true)
                continue;

            // HF after all, though its station did not look like it: taken back off the panel.
            if (line.IsHF)
            {
                if (!line.Transmit && !line.Receive)
                    RemoveLine(line);
                continue;
            }

            if (line.Transmit && line.Receive)
                continue;

            // On Receive only while an HF line is transmitting: on Transmit it would be coupled to it.
            if (TransmittingOnHf(station))
            {
                line.Receive = true;
                ActionLog.Log("Primary", $"Put receive on {pending.SectorName} - {pending.Reason}; not transmit, which would couple it to HF", new
                {
                    action = "vscs_receive_gained_position_hf",
                    sector = pending.SectorName,
                    station,
                    reason = pending.Reason
                });
                continue;
            }

            // Both flags, in the order vatSys's own Transmit button writes them (VSCSControlDX,
            // VSCS_Button_Freq_Trans): AFV only builds transceivers for lines with Receive on.
            line.Transmit = true;
            line.Receive = true;

            ActionLog.Log("Primary", $"Put transmit on {pending.SectorName} - {pending.Reason}", new
            {
                action = "vscs_transmit_gained_position",
                sector = pending.SectorName,
                station,
                reason = pending.Reason,
                still_in_vatsys = MMI.SectorsControlled.Any(s => s.Name == pending.SectorName)
            });
        }
    }
}
