using Microsoft.Win32.SafeHandles;

namespace COMPEL.Services.Supervision;

/// <summary>
///     Works out the code that names an installation's sub-folder of the control plane's folder, and that sub-folder itself, as the engine, the PowerShell module, and "console.sh" work them out.
/// </summary>
public static class InstallationCode
{
    private const int CodeLength = 16;

    private const uint FileShareAll = 0x7;

    private const uint OpenExisting = 3;

    private const uint BackupSemantics = 0x02000000;

    private const int GroupAndOtherAccess = 0x3F; // Mode 077, In Hexadecimal

    private const int StatusLength = 256;

    private const int OwnerOffset = 20;

    private const int ModeOffset = 28;

    private const int FileTypeMask = 0xF000;

    private const int DirectoryType = 0x4000;

    private const int SymbolicLinkType = 0xA000;

    private const int AtCurrentDirectory = -100;

    private const int AtSymbolicLinkNoFollow = 0x100;

    private const uint BasicStatistics = 0x7FF;

    private const int ErrorNotFound = 2; // ENOENT

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, char[]? buffer, uint bufferLength, uint flags);

    [DllImport("libc", EntryPoint = "realpath", SetLastError = true)]
    private static extern IntPtr RealPath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr resolvedPath);

    [DllImport("libc", EntryPoint = "free")]
    private static extern void Free(IntPtr memory);

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserID();

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int ExtendedStatus(int directoryDescriptor, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, byte[] status);

    /// <summary>
    ///     The folder's canonical path: on Windows its final path, with links and junctions resolved, without the "\\?\" prefix and without a trailing separator, and on Linux what "realpath" gives.
    /// </summary>
    public static string CanonicalFolder(string folder)
        => OperatingSystem.IsWindows() ? CanonicalFolderOnWindows(folder) : CanonicalFolderOnLinux(folder);

    /// <summary>
    ///     The installation's code: the first 16 lowercase hexadecimal digits of the SHA-256 of the canonical path in UTF-8.
    /// </summary>
    public static string FromCanonicalFolder(string canonicalFolder)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalFolder)))[..CodeLength];

    /// <summary>
    ///     The sub-folder in which the installation's match server manager, cowmaster, and match servers keep their sockets.
    ///     On Linux the base folder is checked first and then the sub-folder, as the engine checks them, and a refusal throws an <see cref="IOException"/> naming the folder and the reason.
    ///     A folder that does not exist yet is not refused, because the engine creates it.
    /// </summary>
    public static string ControlPlaneFolder(string installationDirectory)
    {
        string code = FromCanonicalFolder(CanonicalFolder(installationDirectory));

        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HON", "control-plane", code);

        string baseFolder = $"/tmp/hon-{GetEffectiveUserID()}";
        string folder = $"{baseFolder}/{code}";

        if (CheckLinuxFolder(baseFolder))
            CheckLinuxFolder(folder);

        return folder;
    }

    private static string CanonicalFolderOnWindows(string folder)
    {
        using SafeFileHandle handle = CreateFile(folder, 0, FileShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);

        if (handle.IsInvalid)
            throw new IOException($@"Cannot Read ""{folder}"" ({new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message})");

        uint size = GetFinalPathNameByHandle(handle, null, 0, 0);
        char[] buffer = new char[size];
        uint length = size == 0 ? 0 : GetFinalPathNameByHandle(handle, buffer, size, 0);

        if (length == 0 || length >= size)
            throw new IOException($@"Cannot Read The Final Path Of ""{folder}"" ({new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message})");

        string final = new (buffer, 0, (int) length);

        if (final.StartsWith(@"\\?\UNC\", StringComparison.Ordinal))
            final = @"\\" + final[8..];
        else if (final.StartsWith(@"\\?\", StringComparison.Ordinal))
            final = final[4..];

        // A Drive's Root Keeps Its Separator, As "realpath" Keeps Linux's
        while (final.Length > 3 && final[^1] == '\\')
            final = final[..^1];

        return final;
    }

    private static string CanonicalFolderOnLinux(string folder)
    {
        IntPtr resolved = RealPath(folder, IntPtr.Zero);

        if (resolved == IntPtr.Zero)
            throw new IOException($@"Cannot Read ""{folder}"" ({new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message})");

        try
        {
            string canonical = Marshal.PtrToStringUTF8(resolved) ?? string.Empty;

            while (canonical.Length > 1 && canonical[^1] == '/')
                canonical = canonical[..^1];

            return canonical;
        }

        finally
        {
            Free(resolved);
        }
    }

    // Returns FALSE When The Folder Does Not Exist; Otherwise Applies The Checks The Engine Applies: A Real Directory, Owned By This User, And Closed To The Group And To Others
    // "statx" Is Used Because Its Layout Is The Same On Every Architecture, And With "AT_SYMLINK_NOFOLLOW" It Describes A Symbolic Link Itself, As "lstat" Does
    private static bool CheckLinuxFolder(string folder)
    {
        byte[] status = new byte[StatusLength];

        if (ExtendedStatus(AtCurrentDirectory, folder, AtSymbolicLinkNoFollow, BasicStatistics, status) != 0)
        {
            int error = Marshal.GetLastWin32Error();

            if (error == ErrorNotFound)
                return false;

            throw new IOException($@"Cannot Read ""{folder}"" ({new System.ComponentModel.Win32Exception(error).Message})");
        }

        uint owner = BitConverter.ToUInt32(status, OwnerOffset);
        ushort mode = BitConverter.ToUInt16(status, ModeOffset);

        if ((mode & FileTypeMask) == SymbolicLinkType)
            throw new IOException($@"""{folder}"" Is A Symbolic Link, Not A Directory");

        if ((mode & FileTypeMask) != DirectoryType)
            throw new IOException($@"""{folder}"" Is Not A Directory");

        if (owner != GetEffectiveUserID())
            throw new IOException($@"""{folder}"" Belongs To Another User");

        if ((mode & GroupAndOtherAccess) != 0)
            throw new IOException($@"""{folder}"" Is Open To Other Users; Only Its Owner May Have Access To It (Mode 0700)");

        return true;
    }
}
