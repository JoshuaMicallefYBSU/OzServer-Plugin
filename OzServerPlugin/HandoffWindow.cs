using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using OzServerPlugin.Wpf;
using vatsys;

namespace OzServerPlugin;

// Hands an aircraft to a sector rather than to a controller: pick one of your aircraft, pick the
// sector it is going into, and it goes to whoever covers that sector now - see HandoffRouting. An
// aircraft heading into Moree while Armidale extends over it goes to BN-ARL_CTR, without the
// controller having to know Armidale has it.
//
// A base to build on. The sector is chosen by hand from the list (filtered by typing); the
// aircraft list follows the track selected on the scope. The receiving controller gets vatSys's
// ordinary handoff to accept.
//
// The lists are kept current every RefreshInterval while the window is open: who covers a sector
// changes with OzServer's ownership and with who is online, and neither has a signal of its own
// that this window listens to.
public sealed class HandoffWindow : WpfForm
{
    static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(2);

    readonly OzServerOwnershipTracker _tracker;
    readonly FdrSync _fdrSync;
    readonly HandoffView _view;
    readonly System.Windows.Forms.Timer _refreshTimer;

    // What the lists were last built from, so an unchanged refresh leaves them (and the
    // selection and scroll) alone.
    string? _aircraftSignature;
    string? _sectorSignature;

    // The last outcome of Hand Off, shown until the selection changes.
    string? _result;

    public HandoffWindow(OzServerOwnershipTracker tracker, FdrSync fdrSync)
    {
        _tracker = tracker;
        _fdrSync = fdrSync;

        Name = "OzServerHandoffWindow";
        Text = "OzServer Handoff";
        MiddleClickClose = false;
        HasCloseButton = true;
        HideOnClose = true;
        StartPosition = FormStartPosition.CenterParent;

        _view = new HandoffView();
        _view.Aircraft.SelectionChanged += (_, _) => SelectionChanged();
        _view.Sectors.SelectionChanged += (_, _) => SelectionChanged();
        _view.Filter.TextChanged += (_, _) => RefreshSectors();
        _view.HandOffButton.Click += (_, _) => HandOffSelected();
        _view.CloseButton.Click += (_, _) => Close();
        SetView(_view, sizeToContent: true);

        _refreshTimer = new System.Windows.Forms.Timer { Interval = (int)RefreshInterval.TotalMilliseconds };
        _refreshTimer.Tick += (_, _) => RefreshAll();

        // Clicking a track on the scope picks it here, when it is one of this controller's.
        MMI.SelectedTrackChanged += (_, _) => RunOnUiThread(FollowScopeSelection);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);

        if (Visible)
        {
            RefreshAll();
            FollowScopeSelection();
            _refreshTimer.Start();
            FocusWhenShown(_view.Filter);
        }
        else
        {
            _refreshTimer.Stop();
        }
    }

    // vatSys raises SelectedTrackChanged on whichever thread changed it.
    void RunOnUiThread(Action action)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        try
        {
            if (InvokeRequired)
                BeginInvoke(UiThread.Guard(() => action()));
            else
                action();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    void FollowScopeSelection()
    {
        if (!Visible)
            return;
        if (MMI.SelectedTrack?.GetFDR() is not { } fdr)
            return;

        var row = _view.Aircraft.Items.OfType<HandoffAircraftRow>()
            .FirstOrDefault(r => string.Equals(r.Callsign, fdr.Callsign, StringComparison.OrdinalIgnoreCase));
        if (row != null)
        {
            _view.Aircraft.SelectedItem = row;
            _view.Aircraft.ScrollIntoView(row);
        }
    }

    void RefreshAll()
    {
        if (IsDisposed)
            return;
        RefreshAircraft();
        RefreshSectors();
    }

    // The aircraft under this controller's jurisdiction, with the sector each is in now.
    void RefreshAircraft()
    {
        var sectors = SectorsVolumes.Sectors.Where(s => !s.IsDummy).ToList();
        var rows = new List<HandoffAircraftRow>();
        foreach (var fdr in FDP2.GetFDRs.ToList())
        {
            if (string.IsNullOrEmpty(fdr.Callsign) || !fdr.IsTrackedByMe)
                continue;

            var inSector = SectorLocator.Resolve(fdr, sectors)?.Name ?? "";
            rows.Add(new HandoffAircraftRow(fdr, inSector));
        }
        rows.Sort((a, b) => string.Compare(a.Callsign, b.Callsign, StringComparison.OrdinalIgnoreCase));

        var signature = string.Join("|", rows.Select(r => r.Callsign + ">" + r.InSector));
        if (signature == _aircraftSignature)
        {
            UpdateStatus();
            return;
        }

        _aircraftSignature = signature;
        var selected = (_view.Aircraft.SelectedItem as HandoffAircraftRow)?.Callsign;
        _view.Aircraft.ItemsSource = rows;
        _view.Aircraft.SelectedItem = rows.FirstOrDefault(r => string.Equals(r.Callsign, selected, StringComparison.OrdinalIgnoreCase));
        UpdateStatus();
    }

    // Every sector a controller can hold, narrowed by the filter, each with who a handoff into it
    // would reach now. Those that can be handed to come first, then the rest, each by name.
    void RefreshSectors()
    {
        var filter = (_view.Filter.Text ?? "").Trim();

        List<HandoffSectorRow> rows;
        // StaffedByOthers works out every online controller's position; once for all the sectors.
        using (PrimaryPosition.OnePass())
        {
            var staffing = PrimaryPosition.StaffedByOthers(Network.Me?.Callsign);
            rows = SectorsVolumes.Sectors
                .Where(s => !s.IsDummy && s.CSECEligible && Matches(s, filter))
                .Select(s => new HandoffSectorRow(HandoffRouting.Resolve(s, _tracker, staffing)))
                .OrderBy(r => r.CanHandOff ? 0 : 1)
                .ThenBy(r => r.Route.Target.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var signature = filter + "#" + string.Join("|", rows.Select(r => r.Label + ">" + r.Holder + ">" + r.CanHandOff));
        if (signature == _sectorSignature)
        {
            UpdateStatus();
            return;
        }

        _sectorSignature = signature;
        var selected = (_view.Sectors.SelectedItem as HandoffSectorRow)?.Route.Target.Name;
        _view.Sectors.ItemsSource = rows;
        _view.Sectors.SelectedItem = rows.FirstOrDefault(r => r.Route.Target.Name == selected);
        UpdateStatus();
    }

    // The filter matches the start of the sector's name ("MN" finds MNN) or of any word of its full
    // name ("Mor" finds Moree). Matching anywhere in the full name made one letter match most of
    // the list.
    static bool Matches(SectorsVolumes.Sector sector, string filter)
    {
        if (filter.Length == 0 || sector.Name.StartsWith(filter, StringComparison.OrdinalIgnoreCase))
            return true;

        return (sector.FullName ?? "")
            .Split(new[] { ' ', '-', '(', ')', '/' }, StringSplitOptions.RemoveEmptyEntries)
            .Any(word => word.StartsWith(filter, StringComparison.OrdinalIgnoreCase));
    }

    void SelectionChanged()
    {
        _result = null;
        UpdateStatus();
    }

    // What Hand Off will do with the current selection, or why it cannot.
    void UpdateStatus()
    {
        var aircraft = _view.Aircraft.SelectedItem as HandoffAircraftRow;
        var sector = _view.Sectors.SelectedItem as HandoffSectorRow;

        string text;
        var enabled = false;
        if (aircraft == null)
            text = sector == null
                ? "Pick one of your aircraft, then the sector it is going into."
                : $"{sector.Route.Target.Name}: {sector.Route.Reason}. Pick one of your aircraft.";
        else if (sector == null)
            text = $"{aircraft.Callsign}: pick the sector it is going into.";
        else if (HandoffRouting.CannotHandOff(aircraft.Fdr) is { } refusal)
            text = refusal + ".";
        else if (!sector.Route.CanHandOff)
            text = $"{sector.Route.Target.Name}: {sector.Route.Reason}.";
        else
        {
            text = Describe(aircraft.Callsign, sector.Route);
            enabled = true;
        }

        _view.Status.Text = _result ?? text;
        _view.HandOffButton.IsEnabled = enabled;
    }

    static string Describe(string callsign, HandoffRouting.Route route)
    {
        var who = route.FromOzServer ? "holds" : "covers";
        var via = route.Address != null && !route.Address.Equals(route.Target) ? $" - handed to {route.Address.Name}" : "";
        return $"Hand Off gives {callsign} to {route.Controller}, who {who} {route.Target.Name}{via}.";
    }

    void HandOffSelected()
    {
        if (_view.Aircraft.SelectedItem is not HandoffAircraftRow aircraft
            || _view.Sectors.SelectedItem is not HandoffSectorRow sector)
            return;

        try
        {
            // Worked out again at the moment of the press: the list can be up to RefreshInterval old.
            var route = HandoffRouting.Resolve(sector.Route.Target, _tracker);
            var failure = HandoffRouting.HandOff(aircraft.Fdr, route, _fdrSync);
            _result = failure == null
                ? $"Handed {aircraft.Callsign} to {route.Controller} for {route.Target.Name}."
                : $"Not handed off: {failure}.";
        }
        catch (Exception ex)
        {
            _result = $"Not handed off: {ex.Message}";
            OzErrors.Add(new Exception($"Couldn't hand {aircraft.Callsign} off: {ex.Message}", ex), "OzServer");
        }

        _aircraftSignature = null;
        RefreshAll();
    }
}

// A row of HandoffWindow's aircraft list. Public for WPF's bindings.
public sealed class HandoffAircraftRow
{
    public HandoffAircraftRow(FDP2.FDR fdr, string inSector)
    {
        Fdr = fdr;
        Callsign = fdr.Callsign;
        InSector = inSector;
    }

    public FDP2.FDR Fdr { get; }
    public string Callsign { get; }
    public string InSector { get; }
}

// A row of HandoffWindow's sector list. Public for WPF's bindings.
public sealed class HandoffSectorRow
{
    public HandoffSectorRow(HandoffRouting.Route route)
    {
        Route = route;
        Label = $"{route.Target.Name} - {route.Target.FullName}";
        Holder = route.Kind switch
        {
            HandoffRouting.RouteKind.Mine => "You",
            HandoffRouting.RouteKind.Nobody => "-",
            _ => route.Controller ?? "-"
        };
    }

    public HandoffRouting.Route Route { get; }
    public string Label { get; }
    public string Holder { get; }
    public bool CanHandOff => Route.CanHandOff;
}
