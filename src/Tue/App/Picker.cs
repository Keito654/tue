using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;

namespace Tue.App;

/// <summary>A list to choose from below a field. What the field says decides which rows there are.</summary>
sealed class Picker(Workbench workbench, Func<string, IReadOnlyList<ListRow>> find)
{
    const int MostRows = 10;

    readonly CancellationTokenSource _closed = new();
    Dialog? _dialog;
    IReadOnlyList<ListRow> _rows = [];
    InputBox _input = null!;
    RowList _list = null!;
    ListRow? _told;

    public string? Title { get; init; }
    public string Placeholder { get; init; } = "";
    /// <summary>What the field starts with, such as "> ".</summary>
    public string Text { get; init; } = "";
    /// <summary>Whether the first letter replaces <see cref="Text"/>.</summary>
    public bool SelectsText { get; init; }
    /// <summary>The list says this when no row fits.</summary>
    public Func<string> Nothing { get; init; } = () => "見つかりませんでした";
    /// <summary>Stays below the rows, unless it is empty.</summary>
    public Func<string> Footer { get; init; } = () => "";
    /// <summary>Stops what still looks for rows.</summary>
    public CancellationToken Closed => _closed.Token;
    /// <summary>Another row was selected, or none is left.</summary>
    public Action<ListRow?>? Moved { get; init; }
    /// <summary>Takes Enter before the list. Returns whether it did something with the text and closed the picker.</summary>
    public Func<string, bool>? Entered { get; init; }
    public Action? Cancelled { get; init; }
    /// <summary>Gets every key first. Returns whether it did something with it.</summary>
    public Func<KeyEventArgs, bool>? Key { get; init; }
    public int Width { get; init; } = 60;

    /// <summary>Rows that hold every word of the text, those with a name that starts with it first. The text may start with something that is not part of the words.</summary>
    public static Func<string, IReadOnlyList<ListRow>> Among(IReadOnlyList<ListRow> all, string start = "") => text =>
    {
        var words = (text.StartsWith(start, StringComparison.Ordinal) ? text[start.Length..] : text).Split([' ', '\u3000'], StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? all : [.. all.Where(row => row.Contains(words)).OrderBy(row => row.RankOf(string.Join(' ', words)))];
    };

    public static void Show(Workbench workbench, string title, string placeholder, IReadOnlyList<ListRow> all)
        => new Picker(workbench, Among(all)) { Title = title, Placeholder = placeholder, Width = 72 }.Show();

    public void Show(int selected = 0)
    {
        _input = new InputBox(Placeholder, Text) { HasPrompt = Title is not null };
        _list = new RowList
        {
            IsPopup = true, Count = () => _rows.Count, Draw = (buffer, row, area, style) => _rows[row].Draw(buffer, area, style),
            Pressed = (row, e) => { if (e.Button == TerminalMouseButton.Left) Open(row); }, Placeholder = Nothing, Moved = _ => Tell(),
        };
        _input.Edited += () => Refresh(0);
        _input.Intercept = e =>
        {
            if (Key?.Invoke(e) == true) return true;
            if (e.Key == TerminalKey.Escape) { Close(); Cancelled?.Invoke(); return true; }
            if (e.Key == TerminalKey.Tab && Selected?.Completion is { } text) { _input.SetText(text); Refresh(0); return true; }
            if (e.Key != TerminalKey.Enter) return _list.Move(e.Key);
            if (Entered?.Invoke(_input.Value.Trim()) != true) Open(_list.Selected);
            return true;
        };
        Visual[] content = [_input, new Divider(), _list, new Note(Footer)];
        if (Title is { } title) content = [new Heading(title), new Gap(), new Divider(), .. content];
        _dialog = workbench.Show(new VStack(content) { VerticalAlignment = Align.Stretch }, Title is null ? default : new(1, 0, 1, 0), Width);
        Refresh(selected);
        workbench.Focus(_input);
        if (SelectsText) _input.SelectAll();
    }

    ListRow? Selected => _list.Selected >= 0 && _list.Selected < _rows.Count ? _rows[_list.Selected] : null;

    /// <summary>Asks for the rows again, for example because more of them are known now.</summary>
    public void Refresh() => Refresh(Math.Max(0, _list.Selected));

    public void Close()
    {
        _closed.Cancel();
        _dialog!.Close();
    }

    public Rectangle Bounds => _dialog!.Bounds;

    /// <summary>Goes to the next row, and from the last one back to the first.</summary>
    public void Step(int step)
    {
        if (_rows.Count > 0) _list.Select((_list.Selected + step + _rows.Count) % _rows.Count);
    }

    /// <summary>Opens the selected row beside the active editor.</summary>
    public void OpenAside() => Open(_list.Selected, aside: true);

    public void Refresh(int selected)
    {
        _rows = find(_input.Value);
        var cells = _dialog!.Width!.Value - 4;
        _dialog.Height = 2 + (Title is null ? 2 : 5) + (_rows.Count > 0 ? Math.Min(_rows.Count, MostRows) : Note.HeightOf(Nothing(), cells)) + (Footer() is { Length: > 0 } footer ? Note.HeightOf(footer, cells) : 0);
        _list.Select(selected);
        Tell();
    }

    void Tell()
    {
        if (ReferenceEquals(Selected, _told)) return;
        _told = Selected;
        Moved?.Invoke(_told);
    }

    /// <summary>The chosen row opens after the dialog has given the focus back.</summary>
    void Open(int row, bool aside = false)
    {
        if (row < 0) return;
        Close();
        workbench.Post((aside ? _rows[row].OpenAside : null) ?? _rows[row].Open!);
    }
}
