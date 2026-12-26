using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using vatsys;

namespace OzServerPlugin.Wpf;

// A vatSys window whose content is WPF. The frame - title bar, close and send-back buttons,
// bevelled border, title flashing, ShowWithPlacement - is still vatSys's own BaseForm, so every
// window opens, moves, flashes and remembers its place exactly as vatSys's do, and the code that
// opens the plugin's windows treats them as it always has. Inside the frame, one ElementHost fills
// the client area and holds the view.
//
// Based on vatSysToolbox's VatSysForm (ThirdParty\vatSysToolbox, MIT), without its window handle
// and error reporter: the plugin opens its windows itself and reports through OzErrors.
//
// There is no WPF Application in vatSys (Application.Current is null), so a view brings its own
// resources: each one merges Theme, which merges the toolbox's Styles.xaml.
public class WpfForm : BaseForm
{
    // BaseForm draws its size grip 11 px tall, 12 px above the bottom of the client area.
    const int SizeGripHeight = 12;

    ElementHost? _host;
    FrameworkElement? _view;

    protected FrameworkElement? View => _view;

    // sizeToContent: the window takes its size from the view and follows it as the view grows or
    // shrinks, and cannot be resized by hand. Otherwise the view fills whatever size the window is
    // given, and the window is resizable, with a strip left along the bottom for BaseForm's grip.
    protected void SetView(FrameworkElement view, bool sizeToContent)
    {
        if (_host != null)
            throw new InvalidOperationException("The view is already set.");

        _view = view;
        _host = new ElementHost { Dock = DockStyle.Fill, BackColor = Colours.GetColour(Colours.Identities.WindowBackground) };

        if (sizeToContent)
        {
            // A Canvas measures its child with no size limit, so the view always has its natural
            // size, and SizeChanged follows every change in it.
            var canvas = new Canvas();
            canvas.Children.Add(view);
            _host.Child = canvas;

            _sizeToContent = true;
            view.SizeChanged += (_, e) => ResizeToContent(e.NewSize);

            FormBorderStyle = FormBorderStyle.FixedSingle;
            Resizeable = false;
            Padding = new Padding(0);
        }
        else
        {
            _host.Child = view;
            Padding = Resizeable ? new Padding(0, 0, 0, SizeGripHeight) : new Padding(0);
        }

        Controls.Add(_host);
        Margin = new Padding(0);
    }

    bool _sizeToContent;

    // Sized here, as the window is about to appear, rather than when the view is set: a subclass
    // fills the view in after SetView (SectorMessageWindow's buttons), and vatSys's frame has its
    // real border only once the window has a handle. Later changes arrive through SizeChanged.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        if (_sizeToContent && _view != null)
            FitToView();
    }

    // Sizes the window to the view as it is now. For a subclass that changes the view's content
    // while the window is hidden, when SizeChanged has no layout pass to come from.
    protected void FitToView()
    {
        if (_view == null)
            return;
        _view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        ResizeToContent(_view.DesiredSize);
    }

    // vatSys draws its own border and title bar, which the ClientSize setter does not account for:
    // it works the frame out from the standard Windows border. The real border is measured instead.
    void ResizeToContent(Size content)
    {
        if (WindowState != FormWindowState.Normal)
            return;

        var borderWidth = Width - ClientSize.Width;
        var borderHeight = Height - ClientSize.Height;

        var size = new System.Drawing.Size(
            (int)Math.Ceiling(content.Width) + borderWidth,
            (int)Math.Ceiling(content.Height) + borderHeight);
        if (Size != size)
            Size = size;
    }

    // Keyboard focus for a WPF control, once the window can take it. A WPF control inside an
    // ElementHost can only take focus once the host has a handle and is on screen, so this waits
    // for Shown when it has not happened yet.
    //
    // WPF's Focus alone, which moves Windows' focus to the host's inner window itself. Focusing the
    // ElementHost first as well left WPF believing the control had focus while Windows' focus sat
    // on the host, and typing went nowhere.
    protected void FocusWhenShown(UIElement element)
    {
        void Focus() =>
            element.Dispatcher.BeginInvoke(new Action(() => element.Focus()), System.Windows.Threading.DispatcherPriority.Input);

        if (Visible && IsHandleCreated)
            Focus();
        else
            Shown += (_, _) => Focus();
    }
}
