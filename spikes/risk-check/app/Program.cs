using XenoAtom.Terminal;
using XenoAtom.Terminal.UI;
using XenoAtom.Terminal.UI.Controls;
using XenoAtom.Terminal.UI.Hosting;
using XenoAtom.Terminal.UI.Input;
using XenoAtom.Terminal.UI.Extensions.CodeEditor.TextMateSharp;

// spike --child-ime
// spike <file> [--log <path>] [--focus editor|terminal] [--no-terminal] [-- shell args...]
if (args is ["--child-ime"]) { ChildIme.Run(); return; }
var split = Array.IndexOf(args, "--");
var own = split < 0 ? args : args[..split];
var shell = split >= 0 ? args[(split + 1)..] : OperatingSystem.IsWindows() ? ["pwsh.exe", "-NoLogo"] : [Environment.GetEnvironmentVariable("SHELL") ?? "/bin/sh"];
var file = Path.GetFullPath(own[0]);
var focusTerminal = own.Contains("terminal");
if (Array.IndexOf(own, "--log") is >= 0 and var at) Log.Open(own[at + 1]);
if (shell is ["self"]) shell = [Environment.ProcessPath!, "--child-ime"];

var editor = new CodeEditor(File.ReadAllText(file)).ShowLineNumbers(true);
if (!own.Contains("--no-highlight")) editor.SyntaxHighlighter = new TextMateCodeEditorSyntaxHighlighter(new TextMateCodeEditorOptions { FileName = file, LanguageId = "csharp" });
if (OperatingSystem.IsWindows()) SurrogateInput.Repair(editor);
editor.KeyDown((_, e) => Log.Write($"editor key={e.Key} char={(e.Char is { } c ? ((int)c).ToString("X4") : "-")} mods={e.Modifiers}"));
editor.TextInput((_, e) => { Log.Write($"editor text={e.Text} [{Log.Hex(e.Text)}]"); });
var tree = new TreeView(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(file)!).Order().Take(200).Select(p => new TreeNode(Path.GetFileName(p))));
var pane = own.Contains("--no-terminal") ? null : new TerminalPane(shell);
Visual right = new TabControl(new TabPage(Path.GetFileName(file), editor));
if (pane is not null) right = new VSplitter(right, pane).Ratio(0.6);
var root = new HSplitter(tree, right).Ratio(0.2);

// No update callback: passing one keeps the loop waking on a timer even when nothing happens.
var app = new TerminalApp(root, Terminal.Instance, new TerminalAppOptions { HostKind = TerminalHostKind.Fullscreen });
app.Post(() =>
{
    app.Focus(focusTerminal && pane is not null ? pane : editor);
    if (pane is not null) _ = pane.StartAsync(app);
});
void Toggle(KeyEventArgs e) { if (e.Key != TerminalKey.F6 || pane is null) return; app.Focus(editor.HasFocus ? pane : editor); e.Handled = true; }
editor.KeyDown((_, e) => Toggle(e));
pane?.KeyDown((_, e) => Toggle(e));
Log.Write($"os={Environment.OSVersion} runtime={Environment.Version} wt={Environment.GetEnvironmentVariable("WT_SESSION") is not null} size={Terminal.Size}");
app.Run();
