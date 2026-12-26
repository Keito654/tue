using System.Runtime.InteropServices;
using Tue.Git;
using Tue.Text;

namespace Tue.Files;

/// <summary>Changes to files and folders. Links are handled as links, never as what they point to.</summary>
/// <remarks>Everything here fails with <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</remarks>
public static class FileOperations
{
    const uint FoDelete = 0x0003;
    const ushort FofSilent = 0x0004;
    const ushort FofNoConfirmation = 0x0010;
    const ushort FofAllowUndo = 0x0040;
    const ushort FofNoErrorUi = 0x0400;
    const ushort FofRecycleBin = FofSilent | FofNoConfirmation | FofAllowUndo | FofNoErrorUi;

    /// <summary>Creates an empty file, and the folders above it when the name contains some.</summary>
    public static void CreateFile(string path)
    {
        var dir = ParentOf(path);
        CheckFree(path);
        Directory.CreateDirectory(dir);
        new FileStream(path, FileMode.CreateNew).Dispose();
    }

    public static void CreateFolder(string path)
    {
        _ = ParentOf(path);
        CheckFree(path);
        Directory.CreateDirectory(path);
    }

    public static void Rename(string from, string to)
    {
        CheckThere(from);
        // Where the file system ignores case, a.txt "exists" when a file is renamed to A.txt.
        if (!FileNames.IsSame(from, to)) CheckFree(to);
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    /// <summary>Copies a file or a whole folder next to itself and returns the new path.</summary>
    public static string Duplicate(string path) => CopyInto(path, Path.GetDirectoryName(path)!);

    /// <summary>Copies a file or a whole folder into a folder and returns the new path. Where the name is taken, the copy gets a free one.</summary>
    public static string CopyInto(string path, string folder)
    {
        CheckThere(path);
        if (IsRealFolder(path) && FileNames.IsSameOrUnder(FileNames.Real(folder), FileNames.Real(path))) throw new IOException($"{Path.GetFileName(path)} を自分の中にコピーすることはできません");
        var made = new List<string>();
        while (true)
        {
            var target = Path.Combine(folder, Path.GetFileName(path));
            if (Exists(target)) target = FreeCopyName(target, IsRealFolder(path));
            try
            {
                Copy(path, target, made);
                return target;
            }
            catch when (made.Count == 0 && Exists(target)) { /* Another copy or program was faster to take the name. */ }
            catch
            {
                foreach (var ours in Enumerable.Reverse(made))
                {
                    // Another program can have put something into a new folder, so only an empty one goes.
                    try { if (IsRealFolder(ours)) Directory.Delete(ours); else Delete(ours); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                throw;
            }
        }
    }

    static string FreeCopyName(string path, bool isFolder)
    {
        var (folder, name) = (Path.GetDirectoryName(path)!, Path.GetFileName(path));
        var dot = isFolder ? -1 : name.LastIndexOf('.');
        var (stem, extension) = dot > 0 ? (name[..dot], name[dot..]) : (name, "");
        for (var i = 1; ; i++)
            if (Path.Combine(folder, $"{stem} copy{(i == 1 ? "" : $" {i}")}{extension}") is var target && !Exists(target)) return target;
    }

    /// <param name="made">Gets everything that is there because of this copy. Every step fails when the name is taken.</param>
    static void Copy(string from, string to, List<string> made)
    {
        if (new DirectoryInfo(from) is { Exists: true, LinkTarget: { } dirLink }) made.Add(Directory.CreateSymbolicLink(to, dirLink).FullName);
        else if (new FileInfo(from).LinkTarget is { } fileLink) made.Add(File.CreateSymbolicLink(to, fileLink).FullName);
        else if (Directory.Exists(from))
        {
            var entriesBeforeCopy = Directory.GetFileSystemEntries(from);
            MakeFolder(to);
            made.Add(to);
            foreach (var entry in entriesBeforeCopy) Copy(entry, Path.Combine(to, Path.GetFileName(entry)), made);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(to, File.GetUnixFileMode(from));
        }
        else
        {
            TextFile.CreatePrivate(to).Dispose();
            made.Add(to);
            // File.Copy cannot write into the new file. On macOS it deletes the old one first, and then the name is free for a moment.
            var next = HiddenNameBeside(to);
            made.Add(next);
            File.Copy(from, next);
            Replace(to, next);
        }
    }

    /// <remarks>Windows denies this while another program looks at the old file, as virus scanners do with every new one.</remarks>
    static void Replace(string path, string next)
    {
        for (var tries = 50; ; tries--)
            try { File.Move(next, path, overwrite: true); return; }
            catch (Exception e) when (OperatingSystem.IsWindows() && tries > 1 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(10); }
    }

    static string HiddenNameBeside(string path) => Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetRandomFileName()}");

    /// <summary>Creates a folder and fails when the name is taken, which <see cref="Directory.CreateDirectory(string)"/> does not.</summary>
    static void MakeFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var next = HiddenNameBeside(path);
            Directory.CreateDirectory(next);
            try { Directory.Move(next, path); }
            catch { Directory.Delete(next); throw; }
        }
        // On Unix moving a folder replaces an empty one.
        else if (mkdir(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute) != 0) throw new IOException($"{Path.GetFileName(path)} を作成できません: {Marshal.GetLastPInvokeErrorMessage()}");
    }

    [DllImport("libc", SetLastError = true)]
    static extern int mkdir([MarshalAs(UnmanagedType.LPUTF8Str)] string path, UnixFileMode mode);

    public static void Delete(string path)
    {
        if (new DirectoryInfo(path) is { Exists: true } dir)
        {
            if (dir.LinkTarget is not null || (dir.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                Directory.Delete(path, recursive: false);
                return;
            }
            if (OperatingSystem.IsWindows()) ClearReadOnlyRecursive(dir);
            Directory.Delete(path, recursive: true);
            return;
        }
        if (OperatingSystem.IsWindows() && File.Exists(path))
        {
            var file = new FileInfo(path);
            if (file.LinkTarget is null && (file.Attributes & FileAttributes.ReparsePoint) == 0 && (file.Attributes & FileAttributes.ReadOnly) != 0)
                file.Attributes &= ~FileAttributes.ReadOnly;
        }
        File.Delete(path);
    }

    static void ClearReadOnlyRecursive(DirectoryInfo dir)
    {
        if ((dir.Attributes & FileAttributes.ReadOnly) != 0) dir.Attributes &= ~FileAttributes.ReadOnly;
        foreach (var entry in dir.EnumerateFileSystemInfos())
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 || entry.LinkTarget is not null) continue;
            if (entry is DirectoryInfo sub) ClearReadOnlyRecursive(sub);
            else if ((entry.Attributes & FileAttributes.ReadOnly) != 0) entry.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    /// <summary>Moves to the trash of the system. It never deletes when that is not possible.</summary>
    public static async Task TrashAsync(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            await Task.Run(() => TrashOnWindows(path)).ConfigureAwait(false);
            return;
        }
        var folder = Path.GetDirectoryName(path)!;
        var result = OperatingSystem.IsMacOS()
            ? await Cli.RunAsync("/usr/bin/trash", folder, ["-s", path]).ConfigureAwait(false)
            : await Cli.RunAsync("gio", folder, ["trash", "--", path]).ConfigureAwait(false);
        if (!result.Ok) throw new IOException(result.Message);
    }

    static void TrashOnWindows(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Exists(full)) throw new FileNotFoundException($"ファイルが見つかりません: {path}", full);
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) throw new IOException("ネットワーク上のファイルはゴミ箱に移せません");
        if (Path.GetDirectoryName(full) is null) throw new IOException("ドライブのルートはゴミ箱に移せません");
        if (Path.GetPathRoot(full) is not { Length: > 0 } root || new DriveInfo(root).DriveType != DriveType.Fixed)
            throw new IOException("このドライブではゴミ箱を使えません");
        var chars = (full + "\0\0").ToCharArray();
        var handle = GCHandle.Alloc(chars, GCHandleType.Pinned);
        try
        {
            var from = handle.AddrOfPinnedObject();
            int code;
            bool aborted;
            if (IntPtr.Size == 8)
            {
                var op = new ShFileOp64 { wFunc = FoDelete, pFrom = from, fFlags = FofRecycleBin };
                code = SHFileOperation64(ref op);
                aborted = op.fAnyOperationsAborted != 0;
            }
            else
            {
                var op = new ShFileOp32 { wFunc = FoDelete, pFrom = from, fFlags = FofRecycleBin };
                code = SHFileOperation32(ref op);
                aborted = op.fAnyOperationsAborted != 0;
            }
            if (code != 0) throw new IOException($"ゴミ箱に移せません (0x{code:X})");
            if (aborted) throw new IOException("ゴミ箱への移動が中止されました");
        }
        finally { handle.Free(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ShFileOp64
    {
        public nint hwnd;
        public uint wFunc;
        public nint pFrom;
        public nint pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public nint hNameMappings;
        public nint lpszProgressTitle;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct ShFileOp32
    {
        public nint hwnd;
        public uint wFunc;
        public nint pFrom;
        public nint pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public nint hNameMappings;
        public nint lpszProgressTitle;
    }

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", ExactSpelling = true)]
    static extern int SHFileOperation64(ref ShFileOp64 lpFileOp);

    [DllImport("shell32.dll", EntryPoint = "SHFileOperationW", ExactSpelling = true)]
    static extern int SHFileOperation32(ref ShFileOp32 lpFileOp);

    static string ParentOf(string path)
        => Path.GetDirectoryName(path) is { Length: > 0 } dir && Path.GetFileName(path).Length > 0
            ? dir
            : throw new IOException($"ファイル名が正しくありません: {path}");

    static bool IsRealFolder(string path) => new DirectoryInfo(path) is { Exists: true, LinkTarget: null } dir && (dir.Attributes & FileAttributes.ReparsePoint) == 0;
    static bool Exists(string path) => Path.Exists(path) || new FileInfo(path).LinkTarget is not null || new DirectoryInfo(path).LinkTarget is not null;

    static void CheckThere(string path)
    {
        if (!Exists(path)) throw new FileNotFoundException($"ファイルが見つかりません: {path}", path);
    }

    static void CheckFree(string path)
    {
        if (Exists(path)) throw new IOException($"{Path.GetFileName(path)} は既にあります");
    }
}
