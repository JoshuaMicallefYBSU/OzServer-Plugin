using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace OzServerPlugin.Wpf;

// The Sector Configuration window's three lists (OzServerSectorsWindow): a tree drawn as vatSys's
// own Sectors window draws its tree - no lines, no plus/minus, a "> " or "v " in front of a row that
// opens, one level indented per depth, the selected row a filled bar - in WPF.
//
// The nodes (SectorNode) keep the shape of WinForms' TreeNode - Text, Name, Tag, Nodes, Parent,
// IsExpanded, Expand, Collapse, Clone, EnsureVisible - which is what the window's logic is written
// against. Behind them, the tree keeps a flat list of the rows that are showing (every node whose
// ancestors are all expanded) and a ListBox draws that list, virtualised, beside vatSys's scroll bar
// (Styles.xaml's ListBox). An expand or collapse inserts or removes just the rows below the node; a
// change made between BeginUpdate and EndUpdate rebuilds the list once at the end.
//
// The ListBox's own selection is not used. Selection is SelectedNode, as TreeView's is, guarded by
// CanSelect (TreeView's BeforeSelect) and announced by AfterSelect, and drawn from the node's
// IsSelected.
public sealed class SectorTree : ListBox
{
    // TreeView's indent per level, which vatSys's Sectors window has.
    public const double IndentPerLevel = 19;

    ObservableCollection<SectorNode> _rows = new();
    ScrollViewer? _scroller;
    int _updateDepth;
    SectorNode? _selected;

    public SectorTree()
    {
        Nodes = new SectorNodeCollection(this, null);
        ItemsSource = _rows;
        Focusable = true;
        // Rows are generated as they scroll into view: a tree of a few hundred sectors opened in
        // full would otherwise build every row's visuals on every rebuild.
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        // Theme.xaml's style by key: one keyed by this type would match the first build vatSys
        // loaded - see VatSysView.NoOwnTypesInXaml.
        SetResourceReference(StyleProperty, "SectorTreeStyle");
        ScrollBarHost.Attach(this, "PART_ScrollViewer");
    }

    public SectorNodeCollection Nodes { get; }

    // TreeView's BeforeSelect: false refuses the selection. Not asked for null.
    public Func<SectorNode, bool>? CanSelect { get; set; }

    // TreeView's AfterSelect, raised whenever SelectedNode changes, with null when it is cleared.
    public event Action<SectorTree, SectorNode?>? AfterSelect;

    // TreeView's NodeMouseClick, for a left click on a row.
    public event Action<SectorTree, SectorNode>? NodeMouseClick;

    public SectorNode? SelectedNode
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value))
                return;
            if (value != null && CanSelect != null && !CanSelect(value))
                return;

            if (_selected != null)
                _selected.IsSelected = false;
            _selected = value;
            if (value != null)
                value.IsSelected = true;

            AfterSelect?.Invoke(this, value);
        }
    }

    // How far down the list is scrolled, in rows. Kept across a rebuild by the tree itself.
    public double ScrollOffset
    {
        get => Scroller?.VerticalOffset ?? 0;
        set => Scroller?.ScrollToVerticalOffset(Math.Max(0, value));
    }

    ScrollViewer? Scroller
    {
        get
        {
            if (_scroller == null)
            {
                ApplyTemplate();
                _scroller = Template?.FindName("PART_ScrollViewer", this) as ScrollViewer;
            }
            return _scroller;
        }
    }

    public void BeginUpdate() => _updateDepth++;

    public void EndUpdate()
    {
        if (_updateDepth > 0 && --_updateDepth == 0)
            RebuildRows();
    }

    // Brings a row into view, opening nothing.
    public void EnsureVisible(SectorNode node)
    {
        if (_updateDepth == 0 && _rows.Contains(node))
            ScrollIntoView(node);
    }

    // Which rows are drawn in WindowWarning (SectorNode.IsFlagged) - worked out by the window, as
    // the WinForms tree's DrawNode asked it on every paint. Asked for each row as it comes into the
    // list, and for all of them again by RefreshRows.
    public Func<SectorNode, bool>? IsFlagged { get; set; }

    // Asks IsFlagged again for every row showing: the counterpart of Control.Invalidate on the
    // WinForms tree, for a change the tree cannot see (something staged, the heading's flash).
    public void RefreshRows()
    {
        foreach (var row in _rows)
            Flag(row);
    }

    void Flag(SectorNode row) => row.IsFlagged = IsFlagged?.Invoke(row) ?? false;

    // ---- the flat list of rows ----------------------------------------------------------------

    // Called by SectorNodeCollection whenever nodes are added or removed anywhere in the tree.
    internal void OnStructureChanged(SectorNode? removedFrom = null)
    {
        // A selected node that has left the tree is no longer selected, as in TreeView. Quietly:
        // the window restores the selection by key after a rebuild, which raises AfterSelect then.
        if (_selected != null && !Contains(_selected))
        {
            _selected.IsSelected = false;
            _selected = null;
        }

        if (_updateDepth == 0)
            RebuildRows();
    }

    internal void OnExpandedChanged(SectorNode node)
    {
        // A selected row hidden by the collapse hands the selection to the row collapsed, as
        // TreeView does - or, where that row cannot be selected, the selection is cleared. Left on
        // the hidden row, the arrow button acted on a sector the controller could no longer see,
        // and Up and Down had no row to step from.
        if (!node.IsExpanded && _selected != null && IsUnder(_selected, node))
            SelectedNode = CanSelect == null || CanSelect(node) ? node : null;

        if (_updateDepth > 0)
            return;

        var index = _rows.IndexOf(node);
        if (index < 0)
            return;

        if (node.IsExpanded)
        {
            var below = new List<SectorNode>();
            AppendVisibleChildren(node, below);
            for (var i = 0; i < below.Count; i++)
            {
                Flag(below[i]);
                _rows.Insert(index + 1 + i, below[i]);
            }
        }
        else
        {
            // Everything after the node that is deeper than it is a descendant that was showing.
            var level = node.Level;
            while (index + 1 < _rows.Count && _rows[index + 1].Level > level)
                _rows.RemoveAt(index + 1);
        }
    }

    void RebuildRows()
    {
        var offset = ScrollOffset;
        var flat = new List<SectorNode>();
        foreach (var node in Nodes)
        {
            flat.Add(node);
            AppendVisibleChildren(node, flat);
        }

        foreach (var row in flat)
            Flag(row);

        // One reset rather than a notification per row.
        _rows = new ObservableCollection<SectorNode>(flat);
        ItemsSource = _rows;
        ScrollOffset = offset;
    }

    static void AppendVisibleChildren(SectorNode node, List<SectorNode> into)
    {
        if (!node.IsExpanded)
            return;
        foreach (var child in node.Nodes)
        {
            into.Add(child);
            AppendVisibleChildren(child, into);
        }
    }

    // Whether `node` is somewhere below `ancestor`.
    internal static bool IsUnder(SectorNode node, SectorNode ancestor)
    {
        for (var parent = node.Parent; parent != null; parent = parent.Parent)
        {
            if (ReferenceEquals(parent, ancestor))
                return true;
        }
        return false;
    }

    bool Contains(SectorNode node)
    {
        var top = node;
        while (top.Parent != null)
            top = top.Parent;
        return ReferenceEquals(top.Tree, this) && Nodes.Contains(top);
    }

    // ---- input --------------------------------------------------------------------------------

    protected override DependencyObject GetContainerForItemOverride() => new SectorTreeRow(this);

    protected override bool IsItemItsOwnContainerOverride(object item) => item is SectorTreeRow;

    internal void RowClicked(SectorNode node)
    {
        Focus();
        NodeMouseClick?.Invoke(this, node);
    }

    // One row per notch, as the WinForms tree's scroll bar moved.
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        ScrollOffset += e.Delta > 0 ? -1 : 1;
    }

    // Up and Down move the selection to the next row that can be selected, as TreeView's arrow
    // keys did (its BeforeSelect skipped the rest). Nothing opens or closes from the keyboard: in
    // the WinForms tree every expand that was not a click was cancelled.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down))
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        e.Handled = true;
        var step = e.Key == Key.Up ? -1 : 1;
        var index = _selected == null ? (step > 0 ? -1 : _rows.Count) : _rows.IndexOf(_selected);
        for (var i = index + step; i >= 0 && i < _rows.Count; i += step)
        {
            if (CanSelect != null && !CanSelect(_rows[i]))
                continue;
            SelectedNode = _rows[i];
            ScrollIntoView(_rows[i]);
            return;
        }
    }
}

// One row's container. A left click is the tree's NodeMouseClick and nothing else: the ListBox's
// own selection is not used (see SectorTree).
sealed class SectorTreeRow : ListBoxItem
{
    readonly SectorTree _tree;

    public SectorTreeRow(SectorTree tree) => _tree = tree;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (DataContext is SectorNode node)
            _tree.RowClicked(node);
    }
}

// A row in a SectorTree, in the shape of WinForms' TreeNode - see SectorTree.
public sealed class SectorNode : INotifyPropertyChanged
{
    string _text;
    string? _toolTipText;
    bool _isSelected;
    bool _isFlagged;

    public SectorNode() : this(string.Empty)
    {
    }

    public SectorNode(string text)
    {
        _text = text;
        Nodes = new SectorNodeCollection(null, this);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Text
    {
        get => _text;
        set => Set(ref _text, value, nameof(Text));
    }

    // TreeNode.Name: the window keys a dropdown's base text here (see ApplySectorNodeText).
    public string Name { get; set; } = string.Empty;

    public object? Tag { get; set; }

    public string? ToolTipText
    {
        get => _toolTipText;
        set => Set(ref _toolTipText, value, nameof(ToolTipText));
    }

    // The small square of colour after a Planned Changes heading's text: the colour its sectors are
    // shaded on the scope (RequestedSectorOverlay). Null for every other row.
    public Brush? Swatch { get; set; }

    public bool HasSwatch => Swatch != null;

    public SectorNodeCollection Nodes { get; }

    public SectorNode? Parent { get; internal set; }

    // The tree this node is a top-level row of; null below the top (see Tree).
    internal SectorTree? OwnTree { get; set; }

    public SectorTree? Tree
    {
        get
        {
            var top = this;
            while (top.Parent != null)
                top = top.Parent;
            return top.OwnTree;
        }
    }

    public int Level => Parent == null ? 0 : Parent.Level + 1;

    // The row's indent, for the row template.
    public Thickness Indent => new(5 + Level * SectorTree.IndentPerLevel, 0, 0, 0);

    public bool IsExpanded { get; private set; }

    public void Expand()
    {
        if (IsExpanded)
            return;
        IsExpanded = true;
        Tree?.OnExpandedChanged(this);
    }

    public void Collapse()
    {
        if (!IsExpanded)
            return;
        IsExpanded = false;
        Tree?.OnExpandedChanged(this);
    }

    // Takes the node, and everything under it, out of its tree.
    public void Remove()
    {
        if (Parent != null)
            Parent.Nodes.Remove(this);
        else
            OwnTree?.Nodes.Remove(this);
    }

    public void EnsureVisible() => Tree?.EnsureVisible(this);

    // A deep copy, collapsed and in no tree, as TreeNode.Clone gives.
    public SectorNode Clone()
    {
        var copy = new SectorNode(_text)
        {
            Name = Name,
            Tag = Tag,
            ToolTipText = _toolTipText,
            Swatch = Swatch
        };
        foreach (var child in Nodes)
            copy.Nodes.Add(child.Clone());
        return copy;
    }

    // Drawn as the selected row: a filled bar. Set by SectorTree.SelectedNode.
    public bool IsSelected
    {
        get => _isSelected;
        internal set => Set(ref _isSelected, value, nameof(IsSelected));
    }

    // Drawn in WindowWarning: a staged row, or the flashing heading - see SectorTree.RefreshRows.
    public bool IsFlagged
    {
        get => _isFlagged;
        set => Set(ref _isFlagged, value, nameof(IsFlagged));
    }

    void Set<T>(ref T field, T value, string name)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public override string ToString() => _text;
}

// The children of a SectorNode, or a SectorTree's top-level rows: TreeNodeCollection's shape.
public sealed class SectorNodeCollection : IEnumerable<SectorNode>
{
    readonly List<SectorNode> _items = new();
    readonly SectorTree? _tree;
    readonly SectorNode? _owner;

    internal SectorNodeCollection(SectorTree? tree, SectorNode? owner)
    {
        _tree = tree;
        _owner = owner;
    }

    public int Count => _items.Count;

    public SectorNode this[int index] => _items[index];

    public bool Contains(SectorNode node) => _items.Contains(node);

    public void Add(SectorNode node)
    {
        Adopt(node);
        _items.Add(node);
        Changed();
    }

    public void AddRange(IEnumerable<SectorNode> nodes)
    {
        foreach (var node in nodes)
        {
            Adopt(node);
            _items.Add(node);
        }
        Changed();
    }

    public void Remove(SectorNode node)
    {
        if (!_items.Remove(node))
            return;
        Release(node);
        Changed();
    }

    public void RemoveAt(int index)
    {
        var node = _items[index];
        _items.RemoveAt(index);
        Release(node);
        Changed();
    }

    public void Clear()
    {
        if (_items.Count == 0)
            return;
        foreach (var node in _items)
            Release(node);
        _items.Clear();
        Changed();
    }

    void Adopt(SectorNode node)
    {
        // Never under itself. TreeNodeCollection refused this with an exception the caller could
        // catch; here it would make a loop, and Level, the row list and Tree would then recurse
        // until vatSys died of a stack overflow, which nothing can catch.
        if (_owner != null && (ReferenceEquals(node, _owner) || SectorTree.IsUnder(_owner, node)))
            throw new InvalidOperationException($"Can't put the row '{node.Text}' inside itself.");

        // A node is in one place at a time, as a TreeNode is.
        if (node.Parent != null || node.OwnTree != null)
            node.Remove();
        node.Parent = _owner;
        node.OwnTree = _tree;
    }

    static void Release(SectorNode node)
    {
        node.Parent = null;
        node.OwnTree = null;
    }

    void Changed() => (_tree ?? _owner?.Tree)?.OnStructureChanged();

    public IEnumerator<SectorNode> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
