using System.Diagnostics;
using System.Text;
using System.Threading.Channels;
using Porta.Pty;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Geometry;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Layout;
using XenoAtom.Terminal.UI.Rendering;
using XenoAtom.Terminal.UI.Styling;
using VtOptions = XTerm.Options.TerminalOptions;
using VtKey = XTerm.Input.Key;
using VtMods = XTerm.Input.KeyModifiers;

// The emulator is only touched on the UI thread. The framework reads the caret before it renders,
// so a second writer thread would pair one frame's text with another frame's caret.
sealed class TerminalPane : Visual, ICursorProvider
{
    readonly XTerm.Terminal _term = new(new VtOptions { Cols = 80, Rows = 24, Scrollback = 1000 });
    readonly Channel<byte[]> _output = Channel.CreateBounded<byte[]>(64);
    readonly State<int> _version = new(0);
    readonly string[] _command;
    IPtyConnection? _pty;
    int _drainQueued;
    char _highSurrogate;

    public TerminalPane(string[] command)
    {
        _command = command;
        Focusable = true;
        HorizontalAlignment = Align.Stretch;
        VerticalAlignment = Align.Stretch;
        _term.DataReceived += (_, e) => Send(e.Data);
    }

    public async Task StartAsync(TerminalApp app)
    {
        _pty = await PtyProvider.SpawnAsync(new PtyOptions
        {
            Name = "spike", Cols = _term.Cols, Rows = _term.Rows, Cwd = Environment.CurrentDirectory,
            App = _command[0], CommandLine = _command[1..],
            Environment = new Dictionary<string, string> { ["TERM"] = "xterm-256color" },
        }, CancellationToken.None);
        _ = Task.Run(async () =>
        {
            var buffer = new byte[32 * 1024];
            try
            {
                int n;
                while ((n = await _pty.ReaderStream.ReadAsync(buffer)) > 0)
                {
                    await _output.Writer.WriteAsync(buffer[..n]);
                    Volatile.Write(ref _lastChunk, Stopwatch.GetTimestamp());
                    if (SettleMs == 0) QueueDrain(app);
                    else if (Interlocked.Exchange(ref _settling, 1) == 0) _ = SettleAsync(app);
                }
            }
            catch (IOException) { }
        });
    }

    // A child paints one screen with several writes. Drawing between them shows the caret at a
    // half-painted position, so wait for a short silence, bounded so a busy child still draws.
    static readonly double SettleMs = double.Parse(Environment.GetEnvironmentVariable("SPIKE_SETTLE_MS") ?? "2");
    const double MaxHoldMs = 12;
    long _lastChunk;
    int _settling;

    async Task SettleAsync(TerminalApp app)
    {
        var first = Stopwatch.GetTimestamp();
        do await Task.Delay(1);
        while (Stopwatch.GetElapsedTime(Volatile.Read(ref _lastChunk)).TotalMilliseconds < SettleMs
               && Stopwatch.GetElapsedTime(first).TotalMilliseconds < MaxHoldMs);
        Log.Write($"settle hold={Stopwatch.GetElapsedTime(first).TotalMilliseconds:F1}ms");
        Volatile.Write(ref _settling, 0);
        QueueDrain(app);
    }

    void QueueDrain(TerminalApp app)
    {
        if (Interlocked.Exchange(ref _drainQueued, 1) == 0) app.Post(() => Drain(app));
    }

    void Drain(TerminalApp app)
    {
        Volatile.Write(ref _drainQueued, 0);
        var start = Stopwatch.GetTimestamp();
        while (_output.Reader.TryRead(out var chunk))
        {
            _term.Write(chunk);
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > 4) { QueueDrain(app); break; }
        }
        _version.Value++;
        if (_term.Buffer.X != _loggedX || _term.Buffer.Y != _loggedY) Log.Write($"pane caret={_loggedX = _term.Buffer.X},{_loggedY = _term.Buffer.Y} childVisible={_term.CursorVisible}");
    }
    int _loggedX = -1, _loggedY = -1;

    void Send(string text)
    {
        if (_pty is null || text.Length == 0) return;
        _pty.WriterStream.Write(Encoding.UTF8.GetBytes(text));
        _pty.WriterStream.Flush();
    }

    public bool TryGetCursorCell(out int x, out int y)
    {
        // Report the caret even when the child hid it: the IME window follows the real cursor.
        x = Bounds.X + Math.Min(_term.Buffer.X, Math.Max(0, Bounds.Width - 1));
        y = Bounds.Y + _term.Buffer.Y;
        return Bounds.Width > 0 && (!ObeyChildCursorVisibility || _term.CursorVisible);
    }

    // Negative control for the harness: the behaviour that loses the IME position.
    static readonly bool ObeyChildCursorVisibility = Environment.GetEnvironmentVariable("SPIKE_OBEY_HIDE") == "1";

    protected override SizeHints MeasureCore(in LayoutConstraints constraints)
        => SizeHints.Flex(Size.Zero, Size.Zero, new Size(int.MaxValue, int.MaxValue), 1, 1, 1, 1);

    protected override void ArrangeCore(in Rectangle r)
    {
        base.ArrangeCore(r);
        if (r.Width > 1 && r.Height > 0 && (r.Width != _term.Cols || r.Height != _term.Rows))
        {
            _term.Resize(r.Width, r.Height);
            _pty?.Resize(r.Width, r.Height);
        }
    }

    protected override void RenderOverride(CellBuffer buffer)
    {
        _ = _version.Value;
        var b = _term.Buffer;
        for (var row = 0; row < Math.Min(_term.Rows, Bounds.Height); row++)
        {
            var line = b.Lines[b.YDisp + row];
            for (var col = 0; col < Math.Min(_term.Cols, Bounds.Width); col++)
            {
                var cell = line?[col];
                if (cell is { Width: 0 }) continue;
                var text = cell?.Content;
                var style = Style.None;
                if (cell is { } c)
                {
                    if (ToColor(c.Attributes.GetFgColorMode(), c.Attributes.GetFgColor()) is { } fg) style = style.WithForeground(fg);
                    if (ToColor(c.Attributes.GetBgColorMode(), c.Attributes.GetBgColor()) is { } bg) style = style.WithBackground(bg);
                    if (c.Attributes.IsInverse()) style |= TextStyle.Invert;
                    if (c.Attributes.IsBold()) style |= TextStyle.Bold;
                }
                buffer.WriteText(Bounds.X + col, Bounds.Y + row, string.IsNullOrEmpty(text) || text == "\0" ? " " : text, style);
            }
        }
    }

    static Color? ToColor(int mode, int value) => mode switch
    {
        1 => Color.Indexed256(value & 0xFF),
        2 => Color.Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value),
        _ => null,
    };

    protected override void OnTextInput(TextInputEventArgs e) { Log.Write($"pane text={e.Text} [{Log.Hex(e.Text)}] caret={_term.Buffer.X},{_term.Buffer.Y}"); Send(e.Text); e.Handled = true; }

    protected override void OnPaste(PasteEventArgs e)
    {
        Send(_term.BracketedPasteMode ? $"\x1b[200~{e.Text}\x1b[201~" : e.Text);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        Log.Write($"pane key={e.Key} char={(e.Char is { } x ? ((int)x).ToString("X4") : "-")} mods={e.Modifiers}");
        if (OperatingSystem.IsWindows() && e.Char is { } ch && char.IsSurrogate(ch))
        {
            // Windows delivers one key event per UTF-16 unit and publishes no text event for them.
            if (char.IsHighSurrogate(ch)) _highSurrogate = ch;
            else if (_highSurrogate != 0) { Send(new string([_highSurrogate, ch])); _highSurrogate = '\0'; }
            e.Handled = true;
            return;
        }
        var mods = (e.Modifiers.HasFlag(TerminalModifiers.Shift) ? VtMods.Shift : 0)
                 | (e.Modifiers.HasFlag(TerminalModifiers.Ctrl) ? VtMods.Control : 0)
                 | (e.Modifiers.HasFlag(TerminalModifiers.Alt) ? VtMods.Alt : 0);
        VtKey? key = e.Key switch
        {
            TerminalKey.Enter => VtKey.Enter, TerminalKey.Backspace => VtKey.Backspace, TerminalKey.Tab => VtKey.Tab,
            TerminalKey.Escape => VtKey.Escape, TerminalKey.Up => VtKey.UpArrow, TerminalKey.Down => VtKey.DownArrow,
            TerminalKey.Left => VtKey.LeftArrow, TerminalKey.Right => VtKey.RightArrow, TerminalKey.Home => VtKey.Home,
            TerminalKey.End => VtKey.End, TerminalKey.PageUp => VtKey.PageUp, TerminalKey.PageDown => VtKey.PageDown,
            TerminalKey.Delete => VtKey.Delete, _ => null,
        };
        if (key is { } k) { Send(_term.GenerateKeyInput(k, mods)); e.Handled = true; }
        else if (e.Char is { } c && char.IsControl(c)) { Send(c.ToString()); e.Handled = true; }
    }
}
