using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OzServerPlugin.Wpf;
using vatsys;
using vatSysToolbox;
using FormStartPosition = System.Windows.Forms.FormStartPosition;

namespace OzServerPlugin;

// vatSys's Handoff window (vatsys.HandoffWindow), remade to hand to a sector rather than a
// controller. It opens wherever vatSys's would - the strip's controller field, the label's Handoff
// item, the Flight Plan window, the handoff key - in its place (see HandoffWindowSwap), and looks
// and works the same: a button per handoff sector, the next sector on the route pressed in and
// handed to by Enter, None, Other, and Prev/Next past a page.
//
// What differs is who a sector goes to. vatSys hands to the controller logged on as that sector,
// so a sector covered by someone else's extension reads as offline, and handing to it drops the
// aircraft. Here each button goes to whoever covers that sector now (HandoffRouting): Moree while
// Armidale is extending over it goes to BN-ARL_CTR. A sector nobody can be handed to is greyed, as
// vatSys greys an offline one, and pressing it says why instead of dropping the aircraft. The line
// under the buttons says who the sector under the mouse goes to.
//
// Like vatSys's, a new window for each handoff. Unlike vatSys's it is not modal - a modal window
// blocks vatSys's UI thread - and closes as soon as it loses focus, as a menu does.
public sealed class SectorHandoffWindow : WpfForm
{
    // vatSys's page: 88 buttons, two of them given up to Prev and Next when there is more than one.
    const int MaxButtons = 88;
    const double ButtonWidth = 60;
    const double ButtonHeight = 23;
    // Other's callsign buttons, as wide as vatSys makes them.
    const double CallsignButtonWidth = 120;

    readonly FDP2.FDR _fdr;
    readonly OzServerOwnershipTracker _tracker;
    readonly FdrSync _fdrSync;
    readonly SectorHandoffView _view;

    // Every handoff sector with who it goes to, those that can be handed to first (as vatSys puts
    // the online ones first), then by name.
    readonly List<HandoffRouting.Route> _routes;
    // The next sector on the route, if there is one: pressed in, and what Enter hands to.
    readonly HandoffRouting.Route? _next;

    bool _showingOther;
    int _page;
    bool _activated;

    public SectorHandoffWindow(FDP2.FDR fdr, OzServerOwnershipTracker tracker, FdrSync fdrSync, System.Drawing.Point location)
    {
        _fdr = fdr;
        _tracker = tracker;
        _fdrSync = fdrSync;

        Name = nameof(SectorHandoffWindow);
        Text = "Handoff";
        HasCloseButton = true;
        HasMinimizeButton = false;
        HasMaximizeButton = false;
        MiddleClickClose = true;
        HideOnClose = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Location = location;

        // StaffedByOthers walks every controller online: once for all the sectors.
        using (PrimaryPosition.OnePass())
        {
            var staffing = PrimaryPosition.StaffedByOthers(Network.Me?.Callsign);
            _routes = SectorsVolumes.Sectors
                .Where(s => s.HandoffEligible && !s.IsDummy)
                .Select(s => HandoffRouting.Resolve(s, tracker, staffing))
                .OrderBy(r => r.CanHandOff ? 0 : 1)
                .ThenBy(r => r.Target.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (HandoffRouting.NextSector(fdr, tracker) is { } next)
                _next = _routes.FirstOrDefault(r => r.Target.Equals(next))
                        ?? HandoffRouting.Resolve(next, tracker, staffing);
        }

        _view = new SectorHandoffView { Focusable = true };
        _view.PreviewKeyDown += View_PreviewKeyDown;
        // vatSys closes its windows on a middle click (MiddleClickClose); the WPF content takes the
        // click before BaseForm can see it.
        _view.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
                Close();
        };

        LoadSectors();
        SetView(_view, sizeToContent: true);
        FocusWhenShown(_view);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // At the cursor, kept on screen, as vatSys places its own.
        MMI.EnsureWindowVisible(this);
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _activated = true;
    }

    // Closes like a menu: once it has had focus, clicking anywhere else dismisses it.
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_activated && !IsDisposed)
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed && !ContainsFocus)
                    Close();
            }));
    }

    void View_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key == Key.Return && !_showingOther && _next != null)
        {
            e.Handled = true;
            HandOffTo(_next);
        }
    }

    // ---- the buttons ------------------------------------------------------------------------

    void LoadSectors()
    {
        _showingOther = false;
        var buttons = _routes.Select(SectorButton).ToList();
        Fill(buttons);
        ShowDefaultHint();
    }

    void LoadOther()
    {
        _showingOther = true;
        var buttons = HandoffRouting.OtherControllers().Select(CallsignButton).ToList();
        Fill(buttons);
        _view.Hint.Text = buttons.Count == 0
            ? "No other controllers online"
            : "Controllers online without a handoff sector";
    }

    // One page of buttons, then None, Other and - past a page - Prev and Next, as vatSys lays them out.
    void Fill(List<ButtonBase> all)
    {
        var perPage = MaxButtons;
        var paged = all.Count > MaxButtons;
        if (paged)
            perPage -= 2;

        var lastPage = Math.Max(0, (all.Count - 1) / perPage);
        _page = Math.Min(_page, lastPage);

        _view.Buttons.Children.Clear();
        foreach (var button in all.Skip(_page * perPage).Take(perPage))
            _view.Buttons.Children.Add(button);

        _view.Buttons.Children.Add(CommandButton("None", () =>
        {
            MMI.HandoffToNone(_fdr);
            Close();
        }));
        _view.Buttons.Children.Add(CommandButton("Other", () =>
        {
            _page = 0;
            if (_showingOther)
                LoadSectors();
            else
                LoadOther();
        }));

        if (!paged)
            return;

        var prev = CommandButton("Prev", () =>
        {
            _page--;
            Reload();
        });
        prev.IsEnabled = _page > 0;
        var next = CommandButton("Next", () =>
        {
            _page++;
            Reload();
        });
        next.IsEnabled = _page < lastPage;
        _view.Buttons.Children.Add(prev);
        _view.Buttons.Children.Add(next);
    }

    void Reload()
    {
        if (_showingOther)
            LoadOther();
        else
            LoadSectors();
    }

    ButtonBase SectorButton(HandoffRouting.Route route)
    {
        // The next sector is a pressed toggle, as in vatSys's window.
        var isNext = _next != null && route.Target.Equals(_next.Target);
        ButtonBase button = isNext ? new ToggleButton { IsChecked = true } : new Button();
        button.Content = Label(route.Target.Name.ToUpperInvariant());
        button.Width = ButtonWidth;
        button.Height = ButtonHeight;
        button.Focusable = false;
        button.ToolTip = Describe(route);
        // Greyed when there is nobody to hand to, as vatSys greys a sector nobody is logged on as.
        if (!route.CanHandOff)
            button.Foreground = VatSysColours.GetColour(Colours.Identities.NonInteractiveText);

        button.MouseEnter += (_, _) => _view.Hint.Text = Describe(route);
        button.MouseLeave += (_, _) => ShowDefaultHint();
        button.Click += (_, _) =>
        {
            // A toggle would release itself; the next sector stays pressed in.
            if (button is ToggleButton toggle)
                toggle.IsChecked = true;
            HandOffTo(route);
        };
        return button;
    }

    ButtonBase CallsignButton(NetworkATC atc)
    {
        var button = new Button
        {
            Content = Label(atc.Callsign.ToUpperInvariant()),
            Width = CallsignButtonWidth,
            Height = ButtonHeight,
            Focusable = false
        };
        button.Click += (_, _) =>
        {
            if (HandoffRouting.CannotHandOff(_fdr) is { } refusal)
            {
                _view.Hint.Text = refusal;
                return;
            }
            if (HandoffRouting.StandInSector(atc.Callsign) is not { } standIn)
            {
                _view.Hint.Text = "This vatSys version cannot hand to a controller outside the sector list";
                return;
            }

            _fdrSync.PushNow(_fdr);
            MMI.HandoffJurisdiction(_fdr, standIn);
            ActionLog.Log("Tag", $"Handed {_fdr.Callsign} to {atc.Callsign} (Other)",
                new { action = "sector_handoff_other", fdr_callsign = _fdr.Callsign, to_callsign = atc.Callsign });
            Close();
        };
        return button;
    }

    static Button CommandButton(string text, Action onClick)
    {
        var button = new Button { Content = Label(text), Width = ButtonWidth, Height = ButtonHeight, Focusable = false };
        button.Click += (_, _) => onClick();
        return button;
    }

    // A button's text on one line, cut off at the button's edge, as GenericButton draws it: the
    // button style wraps text, which put the second word of a two-word sector ("AY ADC") below the
    // button. Centred when it fits; when it does not, its start shows, as in vatSys's window.
    static FrameworkElement Label(string text)
    {
        var label = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = VatSysFont.Family,
            FontWeight = VatSysFont.Weight,
            FontSize = VatSysFonts.Small,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // Inside the button's 2 px bevel on each side.
        const double room = ButtonWidth - 4;
        label.HorizontalAlignment = label.DesiredSize.Width > room ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        return new Grid { Children = { label }, Width = room, ClipToBounds = true };
    }

    // ---- handing off ------------------------------------------------------------------------

    void HandOffTo(HandoffRouting.Route shown)
    {
        try
        {
            // Worked out again at the press: who covers a sector can change while the window is up.
            var route = HandoffRouting.Resolve(shown.Target, _tracker);
            if (HandoffRouting.HandOff(_fdr, route, _fdrSync) is { } failure)
            {
                // Left open, saying why, rather than handing the aircraft to nobody as vatSys would.
                _view.Hint.Text = $"{route.Target.Name}: {failure}";
                return;
            }

            Close();
        }
        catch (Exception ex)
        {
            _view.Hint.Text = $"Not handed off: {ex.Message}";
            OzErrors.Add(new Exception($"Couldn't hand {_fdr.Callsign} off: {ex.Message}", ex), "OzServer");
        }
    }

    void ShowDefaultHint()
    {
        if (_showingOther)
            return;
        _view.Hint.Text = _next != null
            ? $"Enter: {Describe(_next)}"
            : "Pick the sector the aircraft is going into";
    }

    static string Describe(HandoffRouting.Route route)
    {
        if (!route.CanHandOff)
            return $"{route.Target.Name}: {route.Reason}";

        var via = route.Address != null && !route.Address.Equals(route.Target) ? $" (as {route.Address.Name})" : "";
        return $"{route.Target.Name} goes to {route.Controller}{via}";
    }
}
