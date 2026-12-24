using CsTtt.Editing;
using CsTtt.App;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.Tests.Editing;

[TestClass]
public class TextGateTests
{
    static TestApp Started()
    {
        var app = new TestApp();
        app.Press("ctrl+n");
        return app;
    }

    [TestMethod]
    [DataRow("\x7f\x7f\x7f", "日")]
    [DataRow("\x7f\x7f\x7f語", "日語")]
    [DataRow("語\x7f", "日本語が")]
    [DataRow("語\x7f\x7f\x7f𠮟👍\x7f", "日本𠮟")]
    [DataRow("\x7f\x7f\x7f\x7f\x7f\x7fあ", "あ")]
    public void Keys_that_arrive_together_act_in_their_order(string keys, string expected)
    {
        using var app = Started();
        app.Type("日本語が");
        app.Type(keys);
        Assert.AreEqual(expected, app.Text);
        app.Press("ctrl+f");
        app.Type("日本語が");
        app.Type(keys);
        app.Press("ctrl+a", "ctrl+c");
        Assert.AreEqual(expected, app.Workbench.Copied);
    }

    [TestMethod]
    [DataRow("日\u0013本", "日本\n", "日\n")]
    [DataRow("語\u0001猫\r犬\t!", "猫\n犬  !", "")]
    [DataRow("語\u000bfの中", "語", "")]
    public void Shortcuts_wait_for_the_letters_before_them(string keys, string text, string saved)
    {
        using var app = new TestApp(("a.txt", ""));
        app.Open("a.txt");
        app.Type(keys);
        Assert.AreEqual(text, app.Text);
        Assert.AreEqual(saved, app.Read("a.txt"));
        if (keys.EndsWith("の中")) StringAssert.Contains(app.Screen, "の中");
    }

    [TestMethod]
    public void A_name_and_enter_can_arrive_together()
    {
        using var app = new TestApp(("a.txt", "1"));
        app.Press("ctrl+n");
        app.Type("本文");
        app.Press("ctrl+s", "ctrl+a");
        app.Type("メモ.txt\r");
        Assert.AreEqual("本文\n", app.Read("メモ.txt"));
    }

    [TestMethod]
    public void A_letter_that_opens_something_is_not_typed_into_it()
    {
        using var app = Started();
        var used = "";
        var list = new RowList { Count = () => 0, Draw = (_, _, _, _) => { }, Key = e => { used += e.Char; app.Workbench.Focus(app.Editor); return true; } };
        list.Gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = 'd' } });
        app.Editor.Gate.OnText(new TextInputEventArgs { Text = "d" });
        app.Type("日本");
        Assert.AreEqual("d", used);
        Assert.AreEqual("日本", app.Text);
    }

    string _typed = "";
    TextGate Gate() => new(new RowList { Count = () => 0, Draw = (_, _, _, _) => { } }, text => _typed += text, _ => { }) { JoinsSurrogateKeys = true };

    // Windows Terminal reports such a character as two keys, one for each half.
    [TestMethod]
    public void Windows_surrogate_keys_become_one_character()
    {
        var gate = Gate();
        foreach (var half in "𠮟👍") gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = half } });
        Assert.AreEqual("𠮟👍", _typed);
    }

    [TestMethod]
    public void Windows_vt_surrogate_key_and_text_events_insert_once()
    {
        var gate = Gate();
        foreach (var half in "𠮟👍")
        {
            gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = half } });
            gate.OnText(new TextInputEventArgs { Text = half.ToString() });
        }
        Assert.AreEqual("𠮟👍", _typed);
    }

    [TestMethod]
    public void Windows_vt_surrogate_key_and_text_events_preserve_order_after_queued_text()
    {
        var gate = Gate();
        gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = 'あ' } });
        foreach (var half in "👍")
        {
            gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = half } });
            gate.OnText(new TextInputEventArgs { Text = half.ToString() });
        }
        gate.OnText(new TextInputEventArgs { Text = "あ" });
        Assert.AreEqual("あ👍", _typed);
    }

    [TestMethod]
    [DataRow("e", "e", DisplayName = "the text of the shortcut is dropped once")]
    [DataRow("日本語", "日本語日本語", DisplayName = "text committed after it is kept")]
    public void Text_after_a_shortcut(string text, string expected)
    {
        var gate = Gate();
        TextGate.DropTextOf('e');
        for (var i = 0; i < 2; i++) gate.OnText(new TextInputEventArgs { Text = text });
        Assert.AreEqual(expected, _typed);
    }

    [TestMethod]
    public void Windows_surrogate_pair_preserves_order_after_queued_text()
    {
        var gate = Gate();
        gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = 'あ' } });
        foreach (var half in "👍") gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = half } });
        gate.OnText(new TextInputEventArgs { Text = "あ" });
        Assert.AreEqual("あ👍", _typed);
    }

    [TestMethod]
    public void Lone_high_surrogate_is_cleared_before_another_key()
    {
        var gate = Gate();
        gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = "👍"[0] } });
        gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = 'a' } });
        gate.OnText(new TextInputEventArgs { Text = "a" });
        gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = "👍"[1] } });
        Assert.AreEqual("a", _typed);

        gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = "👍"[0] } });
        gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Left } });
        gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = "👍"[1] } });
        Assert.AreEqual("a", _typed);
    }
}
