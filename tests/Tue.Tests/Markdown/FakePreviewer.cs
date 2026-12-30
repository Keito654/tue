using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Tue.Tests.Markdown;

[Flags]
public enum Previewer { Works = 0, SkipsInput = 1, Stays = 2, Fails = 4, GivesReason = 8 }

/// <summary>A preview command that writes down what it got. The test program itself runs it, in a process of its own, so that the tests cover the launch on every system.</summary>
static class FakePreviewer
{
    const string Option = "--fake-previewer";

    public sealed record Call(string[] Args, string Folder, byte[] Input, int ProcessId);

    [ModuleInitializer]
    internal static void Start()
    {
        if (Environment.GetCommandLineArgs() is not [_, Option, var log, var kind, .. var args]) return;
        var previewer = Enum.Parse<Previewer>(kind);
        byte[] input = previewer.HasFlag(Previewer.SkipsInput) ? [] : ReadInput();
        File.WriteAllText(log + ".part", JsonSerializer.Serialize(new Call(args, Environment.CurrentDirectory, input, Environment.ProcessId)));
        File.Move(log + ".part", log, overwrite: true);
        Console.Out.WriteLine("OUTPUT OF THE COMMAND");
        if (previewer.HasFlag(Previewer.Stays)) Thread.Sleep(Timeout.Infinite);
        if (previewer.HasFlag(Previewer.GivesReason)) Console.OpenStandardError().Write("ポート 8080 は使用中です\n別の番号を指定してください\n"u8);
        Environment.Exit(previewer.HasFlag(Previewer.Fails) ? 3 : 0);
    }

    public static string[] Command(string log, Previewer previewer, params string[] args) => [Environment.ProcessPath!, Option, log, previewer.ToString("D"), .. args];

    public static Call Read(string log) => JsonSerializer.Deserialize<Call>(File.ReadAllText(log))!;

    static byte[] ReadInput()
    {
        using var input = Console.OpenStandardInput();
        using var all = new MemoryStream();
        input.CopyTo(all);
        return all.ToArray();
    }
}
