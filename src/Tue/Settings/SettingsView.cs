using System.Text;
using System.Text.Json.Nodes;
using Tue.App;
using Tue.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;

namespace Tue.Settings;

sealed class SettingsTab(Workbench workbench) : Tab
{
    readonly SettingsView _view = new(workbench);

    public override string Title => "設定";
    public override Visual View => _view;
    public override string Key => "settings";
    public override Visual FocusTarget => _view.FocusTarget;
    public override void OnClosed() => _view.Leave();

    public void Apply() => _view.Apply();
}

/// <summary>The settings as a form. Nothing is saved until the user applies the changes.</summary>
sealed class SettingsView : Visual, IHasScope
{
    const int LabelWidth = 34, ControlWidth = 34;
    /// <summary>In less room than this the lines above and below the settings, and the empty row before the first heading, make way for them. ttt keeps those and shows no setting at all.</summary>
    const int LeastRows = 5;

    /// <summary>A row between the two dividers: an empty one, a heading or a setting.</summary>
    readonly record struct Line(string? Heading = null, SettingItem? Item = null);

    readonly Workbench _workbench;
    readonly State<int> _version = new(0);
    /// <summary>What the user changed, as the text that stands in the file or in the field.</summary>
    readonly Dictionary<string, string> _changes = [];
    readonly Dictionary<string, InputBox> _fields = [];
    IReadOnlyList<Line> _lines = [];
    SettingItem[] _items = [];
    JsonObject _saved;
    int _page;
    // Where the keyboard is: 0 are the titles of the pages, then the settings, then the two buttons.
    int _stop;
    int _top;
    bool _reveal;
    MenuSheet? _list;

    public SettingsView(Workbench workbench)
    {
        (_workbench, _saved) = (workbench, SettingsFile.ToJson(workbench.Settings));
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        workbench.SettingsChanged += OnSettingsChanged;
        ShowPage(0);
    }

    public Scope Scope => Scope.App;

    public void Leave() => _workbench.SettingsChanged -= OnSettingsChanged;

    void OnSettingsChanged()
    {
        _saved = SettingsFile.ToJson(_workbench.Settings);
        foreach (var (key, field) in _fields) field.SetText(TextOf(SettingTable.Find(key)!));
        Redraw();
    }

    void Redraw() => _version.Value++;

    string SavedText(SettingItem item) => _saved.At(item.Key) switch
    {
        JsonValue value when value.TryGetValue<bool>(out var isOn) => isOn ? "true" : "false",
        var value => value?.ToString() ?? "",
    };

    string TextOf(SettingItem item) => _changes.GetValueOrDefault(item.Key) ?? SavedText(item);

    void Change(SettingItem item, string text)
    {
        if (text == SavedText(item)) _changes.Remove(item.Key);
        else _changes[item.Key] = text;
        Redraw();
    }

    IReadOnlyList<(string Value, string Label)> ChoicesOf(SettingItem item) => item.Key == "theme" ? [.. _workbench.ThemeNames.Select(name => (name, name))] : item.Choices;

    void ShowPage(int page)
    {
        _page = (page + SettingTable.Pages.Count) % SettingTable.Pages.Count;
        foreach (var field in _fields.Values) DetachChild(field);
        _fields.Clear();
        _lines = [.. SettingTable.Pages[_page].Sections.SelectMany(section => (Line[])[new(), new(section.Title), .. section.Items.Select(item => new Line(Item: item))])];
        _items = [.. _lines.Select(line => line.Item).OfType<SettingItem>()];
        foreach (var item in _items.Where(item => item.Kind is SettingKind.Number or SettingKind.Text))
        {
            var field = new InputBox(text: TextOf(item)) { HasPrompt = true, Intercept = Move };
            field.Edited += () => { _reveal = true; Change(item, field.Value); };
            _fields.Add(item.Key, field);
            AttachChild(field);
        }
        (_stop, _top) = (0, 0);
        Redraw();
    }

    bool IsListOpen => _list?.App is not null;

    int Cancel => _items.Length + 1;
    int Accept => _items.Length + 2;
    SettingItem? Selected => _stop > 0 && _stop <= _items.Length ? _items[_stop - 1] : null;
    public Visual FocusTarget => Selected is { } item && _fields.TryGetValue(item.Key, out var box) ? box : this;

    void GoTo(int stop)
    {
        var count = _items.Length + 3;
        (_stop, _reveal) = ((stop + count) % count, true);
        _workbench.Focus(FocusTarget);
        if (FocusTarget is InputBox field) field.SelectAll();
        Redraw();
    }

    protected override void OnKeyDown(KeyEventArgs e) => e.Handled = Move(e) || Press(e);

    /// <summary>The keys that go from one setting to another, also out of a field.</summary>
    bool Move(KeyEventArgs e)
    {
        var page = Math.Max(1, Area.Height - 2);
        switch (Stroke.From(e.RawEvent, Stroke.EncodingOf(App))?.ToString())
        {
            case "tab": GoTo(_stop + 1); break;
            case "shift+tab": GoTo(_stop - 1); break;
            case "down": GoTo(Math.Min(_stop + 1, Cancel)); break;
            case "up": GoTo(_stop > Cancel ? _items.Length : Math.Max(0, _stop - 1)); break;
            case "pagedown": GoTo(Math.Min(_stop + page, _items.Length)); break;
            case "pageup": GoTo(Math.Clamp(_stop - page, Math.Min(1, _stop), _items.Length)); break;
            case "enter" when FocusTarget is InputBox: GoTo(_stop + 1); break;
            default: return false;
        }
        return true;
    }

    bool Press(KeyEventArgs e)
    {
        switch (Stroke.From(e.RawEvent, Stroke.EncodingOf(App))?.ToString())
        {
            case "left" when _stop == 0: ShowPage(_page - 1); return true;
            case "right" when _stop == 0: ShowPage(_page + 1); return true;
            case "left" or "right" when _stop >= Cancel: GoTo(_stop == Cancel ? Accept : Cancel); return true;
            case "home": GoTo(1); return true;
            case "end": GoTo(_items.Length); return true;
            case "enter" or "space":
                if (_stop == 0) GoTo(1);
                else if (_stop == Cancel) Close();
                else if (_stop == Accept) Apply();
                else
                {
                    // The space must not end up in the field of a dialog.
                    if (e.Char == ' ') TextGate.DropTextOf(' ');
                    Use(Selected!);
                }
                return true;
            default: return false;
        }
    }

    void Use(SettingItem item)
    {
        switch (item.Kind)
        {
            case SettingKind.Toggle: Change(item, TextOf(item) == "true" ? "false" : "true"); break;
            case SettingKind.Choice:
                var choices = ChoicesOf(item);
                var box = ControlAt(LineOf(item));
                _list = new MenuSheet(App!);
                _list.Open([.. choices.Select(choice => new MenuItem(choice.Label, () => Change(item, choice.Value)))], box, choices.ToList().FindIndex(choice => choice.Value == TextOf(item)));
                break;
            case SettingKind.File: _workbench.Post(_workbench.Commands["settings.openJson"].Run); break;
            case SettingKind.Command: _workbench.Post(_workbench.Commands[item.Key].Run); break;
        }
    }

    void Close()
    {
        _changes.Clear();
        _workbench.CloseNow(_workbench.Editors.Tabs.First(tab => tab.View == this));
    }

    public void Apply()
    {
        var changes = new List<(string, JsonNode?)>();
        foreach (var (key, text) in _changes)
        {
            var item = SettingTable.Find(key)!;
            var (value, error) = item.Parse(text);
            if (error is not null)
            {
                ShowPage(SettingTable.Pages.ToList().FindIndex(page => page.Sections.Any(section => section.Items.Contains(item))));
                GoTo(Array.IndexOf(_items, item) + 1);
                _workbench.Error($"{item.Label}: {error}");
                return;
            }
            changes.Add((key, value));
        }
        if (changes.Count > 0 && !_workbench.ChangeSettings([.. changes])) return;
        _changes.Clear();
        Redraw();
        _workbench.Info("設定を適用しました");
    }

    bool HasRules => Bounds.Height >= LeastRows + 4;
    Rectangle Area => HasRules ? new(Bounds.X, Bounds.Y + 2, Bounds.Width, Bounds.Height - 4) : new(Bounds.X, Bounds.Y + 1, Bounds.Width, Math.Max(0, Bounds.Height - 2));

    void ScrollTo(int top)
    {
        var first = HasRules ? 0 : 1;
        _top = Math.Clamp(top, first, Math.Max(first, _lines.Count - Area.Height));
    }

    int LineOf(SettingItem item) => _lines.ToList().FindIndex(line => line.Item == item);
    bool IsInView(int line) => line >= _top && line < _top + Area.Height;

    Rectangle ControlAt(int line)
    {
        var x = Bounds.X + 5 + Math.Min(LabelWidth, (Bounds.Width - 5) / 2);
        return new(x, Area.Y + line - _top, Math.Clamp(Bounds.Right - 1 - x, 0, ControlWidth), 1);
    }

    protected override int ChildrenCount => _fields.Count;
    protected override Visual GetChild(int index) => _fields.Values.ElementAt(index);

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
    {
        _ = _version.Value;
        foreach (var field in _fields.Values) field.Measure(constraints);
        return SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);
    }

    protected override void ArrangeCore(in Rectangle finalRect)
    {
        _ = _version.Value;
        if (_reveal && Selected is { } item)
        {
            var selected = LineOf(item);
            var least = selected - Area.Height + 1;
            // The heading above the first setting comes into view with it, if there is room for both.
            _top = Math.Clamp(_top, least, Math.Max(least, selected == 2 ? 0 : selected));
        }
        _reveal = false;
        ScrollTo(_top);
        for (var i = 0; i < _lines.Count; i++)
            if (_lines[i].Item is { } setting && _fields.TryGetValue(setting.Key, out var field)) field.Arrange(IsInView(i) ? ControlAt(i) : new(Bounds.X, Bounds.Y, 0, 0));
    }

    /// <summary>The titles of the pages, starting with one that lets the current page fit.</summary>
    IEnumerable<(int Page, int Start, int End)> Titles
    {
        get
        {
            var widths = SettingTable.Pages.Select(page => CellText.Width(page.Title, 4) + 2).ToArray();
            var first = 0;
            while (first < _page && widths[first..(_page + 1)].Sum() > Bounds.Width - 2) first++;
            var x = Bounds.X + (first > 0 ? 1 : 0);
            for (var i = first; i < widths.Length && x + widths[i] <= Bounds.Right; x += widths[i++]) yield return (i, x, x + widths[i]);
        }
    }

    static readonly string[] ButtonLabels = ["キャンセル", "適用"];

    IEnumerable<(int Stop, string Text, int Start, int End)> Buttons
    {
        get
        {
            var widths = ButtonLabels.Select(label => CellText.Width(label, 4) + 2).ToArray();
            var x = Bounds.Right - 1 - widths.Sum() - 1;
            for (var i = 0; i < widths.Length; x += widths[i++] + 1) yield return (Cancel + i, $" {ButtonLabels[i]} ", x, x + widths[i]);
        }
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        var (plain, line) = (Palette.PanelBase, Palette.PanelBase.WithForeground(Palette.Border));
        void Rule(int from, int y) { for (var x = from; x < Bounds.Right; x++) buffer.SetCell(x, y, Palette.Lines.Horizontal, line); }
        for (var y = Bounds.Y; y < Bounds.Bottom; y++)
            for (var x = Bounds.X; x < Bounds.Right; x++) buffer.SetCell(x, y, new Rune(' '), plain);

        var titles = Titles.ToArray();
        foreach (var (page, start, _) in titles)
            buffer.Write(start, Bounds.Y, $" {SettingTable.Pages[page].Title} ", page != _page ? Palette.InactiveTab : _stop == 0 && HasFocus ? Palette.FocusedTab : Palette.ActiveTab);
        if (titles is [(> 0, _, _), ..]) buffer.Write(Bounds.X, Bounds.Y, Icons.ArrowLeft, Palette.InactiveTab);
        if (titles is [.., var last] && last.Page < SettingTable.Pages.Count - 1) buffer.Write(Bounds.Right - 1, Bounds.Y, Icons.ArrowRight, Palette.InactiveTab);
        if (HasRules) Rule(Bounds.X, Bounds.Y + 1);

        var area = Area;
        for (var i = _top; i < Math.Min(_lines.Count, _top + area.Height); i++)
        {
            var y = area.Y + i - _top;
            if (_lines[i].Heading is { } heading)
            {
                buffer.Write(Bounds.X + 1, y, heading, plain.WithForeground(Palette.Muted));
                for (var x = Bounds.X + 2 + CellText.Width(heading, 4); x < Bounds.Right - 2; x++) buffer.SetCell(x, y, Palette.Lines.Horizontal, line);
            }
            else if (_lines[i].Item is { } item) Draw(buffer, item, y, ControlAt(i));
        }
        if (_lines.Count > area.Height && area.Height > 0)
        {
            var size = Math.Max(1, area.Height * area.Height / _lines.Count);
            var top = _top * (area.Height - size) / (_lines.Count - area.Height);
            for (var i = 0; i < area.Height; i++) buffer.SetCell(Bounds.Right - 1, area.Y + i, new Rune(' '), plain.WithBackground(i >= top && i < top + size ? Palette.ScrollThumb : Palette.ScrollTrack));
        }

        if (HasRules) Rule(Bounds.X, Bounds.Bottom - 2);
        var buttons = Buttons.ToArray();
        foreach (var (stop, text, start, _) in buttons) buffer.Write(start, Bounds.Bottom - 1, text, _stop == stop && HasFocus ? Palette.ButtonFocused : Palette.Button);
        if (_changes.Count > 0) buffer.Write(Bounds.X + 1, Bounds.Bottom - 1, CellText.Fit($"適用していない変更: {_changes.Count} 件", buttons[0].Start - Bounds.X - 2), plain.WithForeground(Palette.Muted));
    }

    void Draw(CellBuffer buffer, SettingItem item, int y, Rectangle control)
    {
        var (isSelected, plain) = (item == Selected && (HasFocus || HasFocusWithin || IsListOpen), Palette.PanelBase);
        if (_changes.ContainsKey(item.Key)) buffer.Write(Bounds.X + 1, y, "*", plain.WithForeground(Palette.Accent));
        var label = item.Note.Length > 0 ? $"{item.Label} ({item.Note})" : item.Label;
        buffer.Write(Bounds.X + 3, y, CellText.Fit(label, control.X - Bounds.X - 4), isSelected ? plain | TextStyle.Bold : plain);
        var mark = plain.WithForeground(isSelected ? Palette.Text : Palette.Border);
        switch (item.Kind)
        {
            case SettingKind.Toggle:
                buffer.Write(control.X + 1, y, "[ ]", mark);
                if (TextOf(item) == "true") buffer.Write(control.X + 2, y, "x", plain);
                break;
            case SettingKind.Choice:
                var value = TextOf(item);
                buffer.Write(control.X + 1, y, "❯", mark);
                buffer.Write(control.X + 3, y, CellText.Fit(ChoicesOf(item).FirstOrDefault(choice => choice.Value == value).Label ?? value, control.Width - 6), Palette.InputPlaceholder);
                buffer.Write(control.Right - 2, y, isSelected && IsListOpen ? Icons.ChevronUp : Icons.ChevronDown, plain.WithForeground(Palette.Muted));
                break;
            case SettingKind.File or SettingKind.Command:
                buffer.Write(control.X, y, item.Kind == SettingKind.File ? " settings.json で編集 " : " 開く ", isSelected ? Palette.ButtonFocused : Palette.Button);
                break;
        }
    }

    protected override void OnPointerPressed(PointerEventArgs e)
    {
        if (e.Button != TerminalMouseButton.Left) return;
        e.Handled = true;
        if (e.IsSecondReport()) return;
        if (e.UiY == Bounds.Y) { if (Titles.Where(title => e.UiX >= title.Start && e.UiX < title.End).ToArray() is [var title]) { ShowPage(title.Page); GoTo(0); } }
        else if (e.UiY == Bounds.Bottom - 1)
        {
            if (Buttons.Where(button => e.UiX >= button.Start && e.UiX < button.End).ToArray() is not [var button]) return;
            GoTo(button.Stop);
            if (button.Stop == Cancel) Close(); else Apply();
        }
        else if (_top + e.UiY - Area.Y is var line && Area.Contains(e.UiX, e.UiY) && line < _lines.Count && _lines[line].Item is { } item)
        {
            GoTo(Array.IndexOf(_items, item) + 1);
            if (e.UiX < ControlAt(line).Right) Use(item);
        }
    }

    protected override void OnPointerWheel(PointerEventArgs e)
    {
        e.Handled = true;
        ScrollTo(_top + (e.WheelDelta > 0 ? -3 : 3));
        Redraw();
    }
}
