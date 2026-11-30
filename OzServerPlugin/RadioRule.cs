using System;
using System.Collections.Generic;
using System.Linq;
using vatsys;

namespace OzServerPlugin;

// A controller works HF or VHF, never both: the two cannot be coupled, so a controller on one cannot
// answer the other. BN-TSN_FSS may extend into IND but not GUN, and BN-GUN_CTR not into TSN.
//
// Which one is decided by the position logged on as (VscsLines.IsHf). The exception is a VHF sector
// that comes under an HF one: HWE belongs to the Tasman position, and TSN keeps it.
//
// Enforced wherever this controller opens a sector: a transmit press (AfvSectorClaimer.CheckActive),
// the Sectors window (OzServerSectorsWindow.StageSectorChange) and the claim pass
// (OzServerOwnershipTracker.NeedsClaim and ClaimWithExclusionsAsync). Nothing already held is taken
// away by it. FMP positions are not restricted: they talk to units, not to aircraft.
static class RadioRule
{
    // Whether a session logged on as it is now may open `sector`, holding `held` already.
    public static bool Allows(SectorsVolumes.Sector sector, IEnumerable<SectorsVolumes.Sector> held)
    {
        var callsign = Network.Me?.Callsign;
        if (string.IsNullOrEmpty(callsign) || sector.IsDummy
            || PrimaryPosition.IsFlowCallsign(callsign) || PrimaryPosition.IsFlowCallsign(sector.Callsign))
            return true;

        var own = SectorsVolumes.Sectors.FirstOrDefault(s => s.Callsign == callsign);
        if (own == null || own.Equals(sector))
            return true;

        var ownHf = VscsLines.IsHf(own);
        if (VscsLines.IsHf(sector) == ownHf)
            return true;

        return ownHf && held.Append(own)
            .Where(s => s != null && !s.IsDummy && !s.Equals(sector) && VscsLines.IsHf(s))
            .Any(s => PrimaryPosition.CoveredBy(s).Any(c => c.Equals(sector)));
    }

    public static void Report(SectorsVolumes.Sector sector)
    {
        var callsign = Network.Me?.Callsign;
        var sectorHf = VscsLines.IsHf(sector);
        ActionLog.Log("Primary", $"Not adding {sector.Name} - it is {(sectorHf ? "HF" : "VHF")}, and {callsign} is {(sectorHf ? "VHF" : "HF")}",
            new { action = "radio_rule_refused", sector = sector.Name, sector_hf = sectorHf, own_callsign = callsign });

        var message = $"Unable to add sector {sector.Name}."
                      + Environment.NewLine + Environment.NewLine
                      + (sectorHf
                          ? $"{sector.Name} is worked on HF, and {callsign} is a VHF position."
                          : $"{sector.Name} is worked on VHF, and {callsign} is an HF position.")
                      + " HF and VHF cannot be cross-coupled, so one controller cannot work both.";

        // MMI.InvokeOnGUI posts to vatSys's UI thread as it is given, so the work is contained here.
        var show = UiThread.Guard(() =>
        {
            var notice = new SectorNoticeWindow(message, "HF and VHF");
            if (System.Windows.Forms.Application.OpenForms["MainForm"] is System.Windows.Forms.Form mainForm)
                notice.Show(mainForm);
            else
                notice.Show();
            notice.BringToFront();
        });
        MMI.InvokeOnGUI(() => show());
    }
}
