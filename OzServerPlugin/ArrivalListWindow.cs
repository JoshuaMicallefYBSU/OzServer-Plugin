using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OzServerPlugin.Wpf;
using vatsys;
using vatSysToolbox;
using Padding = System.Windows.Forms.Padding;
using FormWindowState = System.Windows.Forms.FormWindowState;

namespace OzServerPlugin;

// The Arrival List ("A:YMML List"), remade to show OzServer's list in place of vatSys's own -
// ArrivalListSync opens one of these wherever vatSys would open its SequenceWindow.
//
// It looks and works like vatSys's: one strip per flight with its landing time, callsign, type and
// wake, and global ops; the flights not yet sequenced above the bar, the sequence below it from the
// top down. Dragging a strip moves it, above the bar to take it out of the sequence. Clicking the
// callsign opens the aircraft menu, clicking global ops edits them, as in vatSys.
//
// Everything shown comes from OzServer (routes/arrivals.ts), so every controller sees the same list.
// Above the list, two badges, each half its width: how many controllers have it open (who,
// on hover), whether the airport's FMP is online - while it is, only the FMP may reorder, and the
// strips do not drag for anyone else.
//
// vatSys's window frame around a WPF ArrivalListView; the strips are an ArrivalLadder inside it.
sealed class ArrivalListWindow : WpfForm
{
    const int BadgeHeight = 18;
    const int BadgeGap = 2;

    static readonly Color NeutralBack = Color.FromRgb(214, 214, 214);
    static readonly Color NeutralText = Color.FromRgb(40, 40, 40);
    static readonly Color OnlineBack = Color.FromRgb(0, 100, 0);
    static readonly Color OfflineBack = Color.FromRgb(140, 0, 0);

    readonly ArrivalListSync _sync;
    readonly ArrivalListView _view;
    readonly ArrivalLadder _ladder;

    public string Airport { get; }

    public ArrivalListWindow(string airport, ArrivalListSync sync)
    {
        Airport = airport;
        _sync = sync;

        // Unique per airport: ShowWithPlacement keeps each list's position under its Name.
        Name = $"OzServerArrivalList{airport}Window";
        Text = $"A:{airport} List";
        KeyPreview = true;
        MiddleClickClose = false;
        HasCloseButton = true;
        HasMaximizeButton = false;
        // vatSys's SequenceWindow, to the pixel, with the badge row added above the list.
        ClientSize = new System.Drawing.Size(LockedClientWidth, 250 + BadgeHeight + BadgeGap);
        MinimumSize = new System.Drawing.Size(0, 160);

        _view = new ArrivalListView();
        _ladder = new ArrivalLadder(this);
        _view.Scroller.Content = _ladder;
        // One strip's pitch per notch, as vatSys's list scrolls, rather than WPF's three lines.
        _view.Scroller.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            Wheel(e.Delta);
        };

        SetView(_view, sizeToContent: false);
        // The list runs to 4 px from the bottom, as vatSys's SequenceWindow's does, over the strip
        // WpfForm leaves for the size grip.
        Padding = new Padding(0);

        SetConnected(null);
        SetFmp(null);
    }

    // The list as OzServer last sent it. Null clears it (disconnected).
    public void Apply(OzServerArrivalListDto? list)
    {
        if (IsDisposed)
            return;

        if (list == null)
        {
            SetConnected(null);
            SetFmp(null);
            _ladder.SetFlights(Array.Empty<OzServerArrivalFlightDto>(), canMove: false);
            return;
        }

        SetConnected(list);
        SetFmp(list.Fmp);
        _ladder.SetFlights(list.Flights, list.CanMove);
    }

    // An FDR has changed in vatSys; a flight it has finished leaves the list at once.
    public void RemoveFinished()
    {
        if (!IsDisposed)
            _ladder.RemoveFinished();
    }

    // OzServer did not answer for this list, so it shows nothing it can vouch for, and says why
    // rather than looking like an airport with no traffic.
    public void ShowUnavailable()
    {
        if (IsDisposed)
            return;
        SetConnected(null);
        SetFmp(null);
        _ladder.SetFlights(Array.Empty<OzServerArrivalFlightDto>(), canMove: false);
    }

    void SetConnected(OzServerArrivalListDto? list)
    {
        if (list == null)
            _view.ConnectedBadge.Set("- Connected", NeutralBack, NeutralText, "Not known while OzServer isn't answering");
        else
            _view.ConnectedBadge.Set($"{list.Viewers} Connected", NeutralBack, NeutralText,
                list.ViewerCallsigns.Count > 0 ? string.Join("\n", list.ViewerCallsigns) : "Nobody has this list open");
    }

    void SetFmp(OzServerArrivalFmpDto? fmp)
    {
        if (fmp == null)
            _view.FmpBadge.Set("FMP Unknown", NeutralBack, NeutralText, "Not known while OzServer isn't answering");
        else if (fmp.Online)
            _view.FmpBadge.Set("FMP Online", OnlineBack, Colors.White, $"{fmp.Callsign ?? fmp.Position} is online - only they can reorder this list");
        else
            _view.FmpBadge.Set("FMP Offline", OfflineBack, Colors.White, $"{fmp.Position} is offline - anyone can reorder this list");
    }

    // vatSys's own Arrival List's width (a 332 px client area) plus about 15%, so a full
    // 15-character global ops field fits in the strip font; only the height can be dragged. vatSys's
    // frame answers the resize edges with the standard hit-test codes, so the side edges become
    // plain border and the corners resize the height only.
    const int LockedClientWidth = 383;
    const int HtLeft = 10, HtRight = 11, HtTop = 12, HtTopLeft = 13, HtTopRight = 14;
    const int HtBottom = 15, HtBottomLeft = 16, HtBottomRight = 17, HtBorder = 18;

    protected override int OnNonClientAreaHitTest(System.Drawing.Point point)
    {
        var hit = base.OnNonClientAreaHitTest(point);
        return hit switch
        {
            HtLeft or HtRight => HtBorder,
            HtTopLeft or HtTopRight => HtTop,
            HtBottomLeft or HtBottomRight => HtBottom,
            _ => hit
        };
    }

    // Anything else that changes the size (a saved placement, a snap) is put back to the width.
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Normal && ClientSize.Width != LockedClientWidth)
            ClientSize = new System.Drawing.Size(LockedClientWidth, ClientSize.Height);
    }

    // A strip dropped somewhere new: -1 above the bar, otherwise its place in the sequence.
    internal void RequestMove(string callsign, int seqIndex) => _ = _sync.MoveAsync(Airport, callsign, seqIndex);

    void Wheel(int delta)
    {
        if (delta == 0)
            return;
        var scroller = _view.Scroller;
        var target = scroller.VerticalOffset + (delta > 0 ? -ArrivalLadder.RowPitch : ArrivalLadder.RowPitch);
        scroller.ScrollToVerticalOffset(Math.Max(0, Math.Min(scroller.ScrollableHeight, target)));
    }
}

// The strips. Drawn by hand, as vatSys's SequenceLadderDX is, in the same colours, fonts and sizes.
// As tall as all of its strips, or the window where that is taller; the ScrollViewer around it
// shows the part that fits. A Canvas, so the
// global ops editor can sit over the strip it edits.
sealed class ArrivalLadder : Canvas
{
    // vatSys's SequenceLadderDX.FlightSize is 300 x 26, with a small gap between strips.
    const double RowHeight = 26;
    public const double RowPitch = RowHeight + 3;
    const double DragThreshold = 4;
    // Space around the strips inside the sunken border: where vatSys's SequenceWindow (and this
    // window's WinForms version) put them, 8 px from the window's left edge and 33 px from its
    // right, scroll bar included.
    const double PadLeft = 4;
    const double PadRight = 7;
    const double PadTop = 4;

    readonly ArrivalListWindow _window;
    List<OzServerArrivalFlightDto> _unsequenced = new();
    List<OzServerArrivalFlightDto> _sequenced = new();
    bool _canMove;

    // Pressed on a strip; a drag once the mouse has moved DragThreshold with the button down.
    OzServerArrivalFlightDto? _pressed;
    Point _pressPoint;
    bool _dragging;
    double _dragY;
    TextBox? _opsEditor;

    double ContentHeight => (_unsequenced.Count + 1 + _sequenced.Count) * RowPitch + PadTop * 2;

    public ArrivalLadder(ArrivalListWindow window)
    {
        _window = window;
        Background = VatSysColours.GetColour(Colours.Identities.WindowBackground);
        ClipToBounds = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Aliased);
    }

    // The list as OzServer last sent it, before finished flights are taken out.
    List<OzServerArrivalFlightDto> _all = new();

    public void SetFlights(IEnumerable<OzServerArrivalFlightDto> flights, bool canMove)
    {
        _all = flights.ToList();
        _canMove = canMove;
        Rebuild();
    }

    // Takes out any flight whose FDR this client now holds as FINISHED - at once, rather than
    // waiting for OzServer's next answer to drop it.
    public void RemoveFinished()
    {
        if (_all.Any(f => IsFinished(f.Callsign)))
            Rebuild();
    }

    static bool IsFinished(string callsign) =>
        LocalFdr(callsign)?.State == FDP2.FDR.FDRStates.STATE_FINISHED;

    void Rebuild()
    {
        var list = _all.Where(f => !IsFinished(f.Callsign)).ToList();
        _unsequenced = list.Where(f => f.SeqIndex < 0).ToList();
        // Top of the sequence first, as listed.
        _sequenced = list.Where(f => f.SeqIndex >= 0).OrderByDescending(f => f.SeqIndex).ToList();

        // A strip being dragged that has gone from the list is let go. One still there is followed
        // to its new object: every answer from OzServer replaces them all, and Rows and DropStrip tell
        // the dragged strip from the rest by reference. Left on the old one, the strip would be
        // counted among the others, and a drag up the sequence would land one place too high.
        if (_pressed != null)
        {
            var pressedCallsign = _pressed.Callsign;
            var current = list.FirstOrDefault(f => SameCallsign(f.Callsign, pressedCallsign));
            if (current == null)
                EndDrag();
            else
                _pressed = current;
        }

        InvalidateMeasure();
        InvalidateVisual();
    }

    // Asks for the strips' height; the ScrollViewer stretches it to at least the viewport's, so a
    // strip can be dragged anywhere in the window, below the last one too, without being clipped.
    protected override Size MeasureOverride(Size constraint)
    {
        var size = base.MeasureOverride(constraint);
        return new Size(size.Width, ContentHeight);
    }

    // Every row top to bottom: the unsequenced flights, the bar (null), the sequence.
    List<OzServerArrivalFlightDto?> Rows(OzServerArrivalFlightDto? leaveOut = null)
    {
        var rows = new List<OzServerArrivalFlightDto?>();
        rows.AddRange(_unsequenced.Where(f => f != leaveOut));
        rows.Add(null);
        rows.AddRange(_sequenced.Where(f => f != leaveOut));
        return rows;
    }

    Rect RowRect(int index) =>
        new(PadLeft, PadTop + index * RowPitch, Math.Max(0, ActualWidth - PadLeft - PadRight), RowHeight);

    // Column positions, from vatSys's PaintFlight: each field as wide as its longest text in its
    // font (vatSys multiplies MMI.FontWidth out; measured here, which needs nothing set up first).
    (Rect Time, Rect Callsign, Rect Type, Rect Ops) Columns(Rect row)
    {
        _widths ??= (Measure("00:00", MMI.eurofont_winsml), Measure("WWW7777", MMI.eurofont_sml), Measure("WWWW/W", MMI.eurofont_winsml));
        var (timeWidth, callsignWidth, typeWidth) = _widths.Value;
        var time = new Rect(row.Left + 4, row.Top, timeWidth, row.Height);
        var callsign = new Rect(time.Right + 4, row.Top, callsignWidth, row.Height);
        var type = new Rect(callsign.Right + 4, row.Top, typeWidth, row.Height);
        var ops = new Rect(type.Right + 5, row.Top, Math.Max(0, row.Right - 2 - (type.Right + 5)), row.Height);
        return (time, callsign, type, ops);
    }

    (double Time, double Callsign, double Type)? _widths;

    static readonly Typeface Face = new(VatSysFont.Family, FontStyles.Normal, VatSysFont.Weight, FontStretches.Normal);

    static FormattedText Text(string text, double size, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush, null, TextFormattingMode.Display, 1.0);

    // Widths are measured as GDI measures them, in vatSys's own fonts, so the columns fall where
    // vatSys's (and this list's WinForms version's) did: WPF measures Terminus a few pixels
    // narrower per field.
    static double Measure(string text, System.Drawing.Font font) =>
        System.Windows.Forms.TextRenderer.MeasureText(text, font, System.Drawing.Size.Empty,
            System.Windows.Forms.TextFormatFlags.NoPadding | System.Windows.Forms.TextFormatFlags.SingleLine).Width + 1;

    // The text if it fits the width; otherwise as many leading characters as fit with an asterisk
    // for the rest, as vatSys's TruncateField marks a cut field.
    static string TruncateToFit(string text, System.Drawing.Font font, double width)
    {
        if (Measure(text, font) <= width)
            return text;
        for (var length = text.Length - 1; length > 0; length--)
        {
            var cut = text.Substring(0, length) + "*";
            if (Measure(cut, font) <= width)
                return cut;
        }
        return "*";
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var rows = Rows(_dragging ? _pressed : null);
        // While dragging, the strips open a gap where the dragged one would land.
        var gap = _dragging ? DropSlot(rows) : -1;
        for (int i = 0, slot = 0; i < rows.Count; i++, slot++)
        {
            if (slot == gap)
                slot++;
            var rect = RowRect(slot);
            if (rows[i] is { } flight)
                PaintFlight(dc, flight, rect, dragged: false);
            else
                dc.DrawRectangle(VatSysColours.GetColour(Colours.Identities.ListSeparator), null, rect);
        }

        if (_dragging && _pressed != null)
        {
            var rect = RowRect(0);
            rect.Y = _dragY - RowHeight / 2;
            PaintFlight(dc, _pressed, rect, dragged: true);
        }
    }

    void PaintFlight(DrawingContext dc, OzServerArrivalFlightDto flight, Rect rect, bool dragged)
    {
        var fdr = LocalFdr(flight.Callsign);
        var callsignBrush = VatSysColours.GetColour(TrackColour(fdr));
        var stripText = VatSysColours.GetColour(Colours.Identities.StripText);

        dc.DrawRectangle(VatSysColours.GetColour(Colours.Identities.StripBackground), null, rect);
        // The 2 px border inside the strip's edge, as GDI's DrawRectangle with a 2 px pen drew it.
        var border = new Rect(rect.X + 1, rect.Y + 1, Math.Max(0, rect.Width - 2), Math.Max(0, rect.Height - 2));
        dc.DrawRectangle(null, new Pen(dragged ? callsignBrush : stripText, 2), border);

        var (time, callsign, type, ops) = Columns(rect);

        // OzServer's, or this client's own estimate while the record has none yet (pushed by a
        // plugin from before it sent one).
        if ((flight.Eta ?? (fdr != null ? FdrSync.LandingTime(fdr) : null)) is { } eta)
            // Invariant: ":" in a custom format is the culture's time separator, a "." on some.
            DrawField(dc, eta.ToString("HH:mm", CultureInfo.InvariantCulture), VatSysFonts.WinSmall, time, stripText);

        var name = flight.Callsign.Length > 7 ? flight.Callsign.Substring(0, 7) : flight.Callsign;
        DrawField(dc, name, VatSysFonts.Small, callsign, callsignBrush);

        if (!string.IsNullOrEmpty(flight.AircraftType))
        {
            var typeText = flight.AircraftType!.Length > 4 ? flight.AircraftType.Substring(0, 4) : flight.AircraftType;
            DrawField(dc, $"{typeText}/{flight.AircraftWake}", VatSysFonts.WinSmall, type, stripText);
        }

        // vatSys's own copy first: vatSys shares global ops across the network as they are typed,
        // while the OzServer record carries them only from a tracking controller on the plugin
        // (FdrSync's ClearanceKnown), so an untracked flight's record has none. The record's stands in
        // where this client has no value, such as after a reconnect.
        var globalOps = !string.IsNullOrEmpty(fdr?.GlobalOpData) ? fdr!.GlobalOpData : flight.GlobalOpData;
        if (!string.IsNullOrEmpty(globalOps) && (_opsEditor == null || !SameCallsign((string)_opsEditor.Tag, flight.Callsign)))
        {
            // All of it, as the flight strip shows it: in the strip font where that fits, otherwise
            // in vatSys's smaller window font, which takes the full 15 characters at this width -
            // spaces included, since a controller may pad a mark out to the end of the field. Only
            // if even that is too wide is it cut with an asterisk, as vatSys's TruncateField does.
            var opsFont = Measure(globalOps!, MMI.eurofont_winsml) <= ops.Width ? MMI.eurofont_winsml : MMI.eurofont_winverysml;
            DrawField(dc, TruncateToFit(globalOps!, opsFont, ops.Width), opsFont.Size, ops, stripText);
        }
    }

    // One field's text, vertically centred in its column, left-aligned, on whole pixels.
    static void DrawField(DrawingContext dc, string text, double size, Rect column, Brush brush)
    {
        var formatted = Text(text, size, brush);
        var y = Math.Round(column.Top + (column.Height - formatted.Height) / 2);
        dc.DrawText(formatted, new Point(Math.Round(column.Left), y));
    }

    // vatSys's SelectBrush: the callsign in its track's jurisdiction colour, the strip text colour
    // without one.
    static Colours.Identities TrackColour(FDP2.FDR? fdr)
    {
        var track = fdr != null ? MMI.FindTrack(fdr) : null;
        return track?.State switch
        {
            MMI.HMIStates.NonJurisdiction => Colours.Identities.NonJurisdiction,
            MMI.HMIStates.Preactive => Colours.Identities.Preactive,
            MMI.HMIStates.PostJurisdiction => Colours.Identities.PostJurisdiction,
            MMI.HMIStates.Announced => Colours.Identities.Announced,
            MMI.HMIStates.HandoverIn => Colours.Identities.Handover,
            MMI.HMIStates.HandoverOut => Colours.Identities.Handover,
            MMI.HMIStates.Jurisdiction => Colours.Identities.Jurisdiction,
            MMI.HMIStates.GhostJurisdiction => Colours.Identities.GhostJurisdiction,
            _ => Colours.Identities.StripText
        };
    }

    static FDP2.FDR? LocalFdr(string callsign)
    {
        try
        {
            return FDP2.GetFDRs.FirstOrDefault(f => SameCallsign(f.Callsign, callsign));
        }
        catch (InvalidOperationException)
        {
            // FDP2.GetFDRs is vatSys's live collection; changed mid-read, it is only this paint's.
            return null;
        }
    }

    static bool SameCallsign(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    // Where the dragged strip would land: the slot it covers, among the rows without it.
    int DropSlot(List<OzServerArrivalFlightDto?> rows)
    {
        var slot = (int)Math.Round((_dragY - PadTop - RowHeight / 2.0) / RowPitch);
        return Math.Max(0, Math.Min(rows.Count, slot));
    }

    (OzServerArrivalFlightDto? Flight, Rect Rect) HitTest(Point point)
    {
        var rows = Rows();
        for (var i = 0; i < rows.Count; i++)
        {
            var rect = RowRect(i);
            if (rect.Contains(point))
                return (rows[i], rect);
        }
        return (null, Rect.Empty);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        // A click in the ops editor is the editor's own.
        if (_opsEditor != null && _opsEditor.IsAncestorOf((DependencyObject)e.OriginalSource))
            return;

        CloseOpsEditor();
        var position = e.GetPosition(this);
        var (flight, _) = HitTest(position);
        _pressed = flight;
        _pressPoint = position;
        _dragging = false;
        // Held from the press, so the release is seen even off the list.
        if (flight != null)
            CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed)
            return;

        var position = e.GetPosition(this);
        if (!_dragging)
        {
            // Not while the FMP has the list: only they may move strips.
            if (!_canMove || Math.Abs(position.Y - _pressPoint.Y) < DragThreshold)
                return;
            _dragging = true;
            Cursor = Cursors.SizeNS;
        }

        _dragY = position.Y;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var pressed = _pressed;

        if (_dragging && pressed != null)
        {
            DropStrip(pressed);
            EndDrag();
            return;
        }
        EndDrag();

        // A click rather than a drag, on the field it started on.
        var position = e.GetPosition(this);
        var (flight, rect) = HitTest(position);
        if (flight == null || flight != pressed)
            return;
        var (_, callsign, _, ops) = Columns(rect);
        if (callsign.Contains(position))
            OpenAircraftMenu(flight, position);
        else if (ops.Contains(position))
            OpenOpsEditor(flight, ops);
    }

    void EndDrag()
    {
        _pressed = null;
        _dragging = false;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
        Cursor = null;
        InvalidateVisual();
    }

    // Works out the strip's new place, shows it at once, and sends it. OzServer's answer (or the
    // next refresh, if it refuses) settles it.
    void DropStrip(OzServerArrivalFlightDto flight)
    {
        var rows = Rows(flight);
        var slot = DropSlot(rows);
        var bar = rows.IndexOf(null);
        var sequenced = rows.Skip(bar + 1).ToList();

        int seqIndex;
        if (slot <= bar)
        {
            // Above the bar: out of the sequence. The unsequenced keep their landing-time order, so
            // a strip already there has nowhere else to go.
            if (flight.SeqIndex < 0)
                return;
            seqIndex = -1;
        }
        else
        {
            // Counted up from the bottom of the sequence, as OzServer numbers it.
            var fromTop = slot - bar - 1;
            seqIndex = sequenced.Count - fromTop;
            if (flight.SeqIndex == seqIndex)
                return;
        }

        // Shown straight away, in the place it was dropped.
        _unsequenced.Remove(flight);
        _sequenced.Remove(flight);
        if (seqIndex < 0)
            _unsequenced.Add(flight);
        else
            _sequenced.Insert(Math.Min(sequenced.Count - seqIndex, _sequenced.Count), flight);
        // Renumbered as OzServer will, so a second drag before its answer is worked out right.
        flight.SeqIndex = -1;
        for (var i = 0; i < _sequenced.Count; i++)
            _sequenced[i].SeqIndex = _sequenced.Count - 1 - i;
        InvalidateVisual();

        _window.RequestMove(flight.Callsign, seqIndex);
    }

    void OpenAircraftMenu(OzServerArrivalFlightDto flight, Point location)
    {
        if (LocalFdr(flight.Callsign) is { } fdr && MMI.FindTrack(fdr) is { } track)
        {
            // Screen pixels, which are WPF units here: vatSys runs without DPI scaling.
            var screen = PointToScreen(location);
            MMI.OpenAircraftMenu(track, new System.Drawing.Point((int)screen.X, (int)screen.Y), false);
        }
    }

    // The FDR's global ops limit, as vatSys's strip editor sets it (StripPanelDX, MaxLength 15).
    // vatSys's own Arrival List allowed 14 and cut the display at 11; this one matches the FDR.
    public const int GlobalOpsLength = 15;

    // Editable by every controller, as in vatSys's own Arrival List: vatSys checks no permission for
    // global ops, only that this is a valid ATC connection (FDP2.SetGlobalOps), and shares the edit
    // across the network itself. Written to vatSys's FDR, the way vatSys's list does it, trimmed
    // and upper-cased.
    void OpenOpsEditor(OzServerArrivalFlightDto flight, Rect ops)
    {
        // SetGlobalOps needs vatSys's own FDR. A flight on OzServer's list that this client has no
        // FDR for (out of range, or filed before it connected) cannot be edited from here.
        var fdr = LocalFdr(flight.Callsign);
        if (fdr == null)
            return;

        const double editorHeight = 20;
        var editor = new TextBox
        {
            Width = Math.Max(Measure(new string('W', GlobalOpsLength), MMI.eurofont_winverysml) + 8, ops.Width),
            Height = editorHeight,
            MaxLength = GlobalOpsLength,
            Text = fdr.GlobalOpData ?? "",
            FontSize = VatSysFonts.WinVerySmall,
            CharacterCasing = CharacterCasing.Upper,
            Padding = new Thickness(2, 0, 2, 0),
            Tag = flight.Callsign
        };
        SetLeft(editor, ops.Left);
        SetTop(editor, ops.Top + Math.Round((ops.Height - editorHeight) / 2));

        editor.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseOpsEditor();
                return;
            }
            if (e.Key != Key.Return)
                return;

            e.Handled = true;
            var text = (editor.Text ?? "").Trim().ToUpperInvariant();
            CloseOpsEditor();
            if (!Network.ValidATC)
            {
                // vatSys's SetGlobalOps would drop it without a word.
                OzErrors.Add(new Exception($"Couldn't set {flight.Callsign}'s global ops: not connected as a valid ATC position."), "OzServer");
                return;
            }
            try
            {
                FDP2.SetGlobalOps(fdr, text);
                flight.GlobalOpData = text;
                InvalidateVisual();
            }
            catch (Exception ex)
            {
                OzErrors.Add(new Exception($"Couldn't set {flight.Callsign}'s global ops: {ex.Message}", ex), "OzServer");
            }
        };
        // Deferred, so a Return that closed the editor has finished with it first.
        editor.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(new Action(CloseOpsEditor));

        _opsEditor = editor;
        Children.Add(editor);
        InvalidateVisual();
        // Once it is laid out: a control that is not yet part of the visual tree cannot take focus.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_opsEditor, editor))
                return;
            editor.Focus();
            editor.CaretIndex = editor.Text.Length;
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    void CloseOpsEditor()
    {
        var editor = _opsEditor;
        if (editor == null)
            return;
        _opsEditor = null;
        Children.Remove(editor);
        InvalidateVisual();
    }
}
