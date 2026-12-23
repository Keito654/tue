using CsTtt.Editing;
using XenoAtom.Terminal;
using XenoAtom.Terminal.UI.Input;

namespace CsTtt.Tests.Editing;

[TestClass]
public class TextGateTests
{
    // Windows Terminal reports such a character as two keys, one for each half.
    [TestMethod]
    public void Windows_surrogate_keys_become_one_character()
    {
        var gate = new TextGate(joinSurrogateKeys: true);
        var typed = "";
        foreach (var half in "𠮟👍") typed += gate.OnKey(new KeyEventArgs { RawEvent = new TerminalKeyEvent { Key = TerminalKey.Unknown, Char = half } });
        Assert.AreEqual("𠮟👍", typed);
    }

    [TestMethod]
    public void Text_of_a_shortcut_is_dropped_once()
    {
        TextGate.DropTextOf('e');
        Assert.IsFalse(TextGate.Accepts(new TextInputEventArgs { Text = "e" }));
        Assert.IsTrue(TextGate.Accepts(new TextInputEventArgs { Text = "e" }));
    }

    [TestMethod]
    public void Text_committed_after_a_shortcut_is_kept()
    {
        TextGate.DropTextOf('e');
        Assert.IsTrue(TextGate.Accepts(new TextInputEventArgs { Text = "日本語" }));
    }
}
