#:package XenoAtom.Terminal@2.7.0
#:property PublishAot=false
// Runs the shipped Windows key handler on any OS by building the backend without its constructor.
// The key records are synthetic: two per surrogate pair, which is what conhost sends for committed IME text.
using System.Reflection;
using System.Runtime.CompilerServices;
using XenoAtom.Terminal;
const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
var asm = typeof(Terminal).Assembly;
Type T(string n) => asm.GetTypes().First(t => t.Name == n);
var win = T("WindowsConsoleTerminalBackend"); var rec = T("KEY_EVENT_RECORD"); var decT = T("VtInputDecoder"); var busT = T("TerminalEventBroadcaster");
List<string> Run(string text, bool vt)
{
    var o = RuntimeHelpers.GetUninitializedObject(win);
    void Set(string f, object? v) => win.GetField(f, F)!.SetValue(o, v);
    var bus = Activator.CreateInstance(busT, F, null, busT.GetConstructors(F)[0].GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray(), null)!;
    Set("_events", bus); Set("_keyDown", new bool[256]); Set("_useVtInputDecoder", vt); Set("_inputOptions", new TerminalInputOptions());
    var dec = vt ? Activator.CreateInstance(decT, F, null, decT.GetConstructors(F)[0].GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null).ToArray(), null) : null;
    foreach (var ch in text)
        foreach (var down in new[] { true, false })
        {
            var k = Activator.CreateInstance(rec)!;
            foreach (var f in rec.GetFields(F))
            {
                if (f.Name.Contains("KeyDown", StringComparison.OrdinalIgnoreCase)) f.SetValue(k, f.FieldType == typeof(bool) ? down : Convert.ChangeType(down ? 1 : 0, f.FieldType));
                else if (f.Name.Contains("RepeatCount")) f.SetValue(k, (ushort)1);
                else if (f.Name.Contains("UnicodeChar")) f.SetValue(k, f.FieldType == typeof(char) ? ch : (object)(ushort)ch);
            }
            win.GetMethod("HandleKeyEvent", F)!.Invoke(o, [k, dec]);
        }
    var got = new List<string>(); var tryRead = busT.GetMethods(F).First(m => m.Name.StartsWith("TryRead") && m.GetParameters().Length == 1); var a = new object?[1];
    while ((bool)tryRead.Invoke(bus, a)!) got.Add(a[0] switch { TerminalTextEvent t => "text:" + string.Concat(t.Text.Select(c => char.IsSurrogate(c) ? $"<{(int)c:X4}>" : c.ToString())), TerminalKeyEvent k => $"key:{(k.Char is { } c ? char.IsSurrogate(c) ? $"<{(int)c:X4}>" : c.ToString() : "-")}", var e => e!.GetType().Name });
    return got;
}
foreach (var vt in new[] { false, true }) foreach (var s in new[] { "日本", "\U00020B9F", "👍" }) Console.WriteLine($"vtDecoder={vt,-5} input={s}  -> {string.Join(" ", Run(s, vt))}");
