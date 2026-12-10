using System.Diagnostics;
using System.Runtime.InteropServices;

namespace COMPEL.Tests.Services.Supervision;

/// <summary>
///     Verifies the installation's code and its canonical folder against the values the engine, the PowerShell module, and "console.sh" pin.
/// </summary>
public sealed class InstallationCodeTests
{
    [Test]
    public async Task The_Known_Paths_Give_The_Known_Codes()
    {
        using (Assert.Multiple())
        {
            await Assert.That(InstallationCode.FromCanonicalFolder("/tmp/hon-installation-code/HoN Match Server")).IsEqualTo("664ddd2a5d7ffc68");
            await Assert.That(InstallationCode.FromCanonicalFolder("/tmp/hon-installation-code/Ünïcödé-Ω")).IsEqualTo("deff0f13d3496306");
            await Assert.That(InstallationCode.FromCanonicalFolder(@"C:\HoN Match Server")).IsEqualTo("153fc9550595b37b");
        }
    }

    [Test]
    public async Task The_Canonical_Folder_Has_No_Trailing_Separator()
    {
        string folder = CreateScratchFolder();

        try
        {
            string canonical = InstallationCode.CanonicalFolder(folder + Path.DirectorySeparatorChar);

            await Assert.That(canonical.EndsWith(Path.DirectorySeparatorChar)).IsFalse();
        }

        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public async Task A_Folder_Through_A_Link_Gives_Its_Target()
    {
        string folder = CreateScratchFolder();
        string target = Path.Combine(folder, "target");
        string link = Path.Combine(folder, "link");

        Directory.CreateDirectory(target);

        try
        {
            if (OperatingSystem.IsWindows())
            {
                using Process process = Process.Start(new ProcessStartInfo("cmd.exe", $@"/c mklink /J ""{link}"" ""{target}""") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("The Junction Could Not Be Made");

                await process.WaitForExitAsync();

                if (process.ExitCode != 0)
                    throw new InvalidOperationException($"The Junction Could Not Be Made: \"mklink\" Exited With Code {process.ExitCode}");
            }
            else
            {
                Directory.CreateSymbolicLink(link, target);
            }

            await Assert.That(InstallationCode.CanonicalFolder(link)).IsEqualTo(InstallationCode.CanonicalFolder(target));
        }

        finally
        {
            if (Directory.Exists(link))
                Directory.Delete(link);

            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public async Task The_Canonical_Folder_Has_The_Systems_Letter_Case()
    {
        if (OperatingSystem.IsWindows() is false)
            return;

        string canonical = InstallationCode.CanonicalFolder(@"c:\WINDOWS\system32");

        await Assert.That(canonical.Substring(canonical.Length - 8)).IsEqualTo("System32");
    }

    [Test]
    [NotInParallel("ControlPlaneBaseFolder")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task The_Linux_Base_Folder_Open_To_Others_Is_Refused()
    {
        if (OperatingSystem.IsLinux() is false)
            return;

        await WithInstallation(async (installation, baseFolder, code) =>
        {
            File.SetUnixFileMode(baseFolder, UserOnly | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

            await Assert.That(() => InstallationCode.ControlPlaneFolder(installation)).Throws<IOException>();
        });
    }

    [Test]
    [NotInParallel("ControlPlaneBaseFolder")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task An_Unsafe_Linux_Base_Folder_Is_Refused_Even_When_The_Sub_Folder_Is_Fine()
    {
        if (OperatingSystem.IsLinux() is false)
            return;

        await WithInstallation(async (installation, baseFolder, code) =>
        {
            string subFolder = Path.Combine(baseFolder, code);

            Directory.CreateDirectory(subFolder, UserOnly);

            File.SetUnixFileMode(baseFolder, UserOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);

            IOException? exception = await Assert.That(() => InstallationCode.ControlPlaneFolder(installation)).Throws<IOException>();

            using (Assert.Multiple())
            {
                await Assert.That(exception?.Message.Contains(baseFolder + '"') == true).IsTrue();
                await Assert.That(exception?.Message.Contains(code) == true).IsFalse();
            }
        });
    }

    [Test]
    [NotInParallel("ControlPlaneBaseFolder")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_Linux_Sub_Folder_That_Is_A_Symbolic_Link_Is_Refused()
    {
        if (OperatingSystem.IsLinux() is false)
            return;

        await WithInstallation(async (installation, baseFolder, code) =>
        {
            string target = Path.Combine(installation, "target");

            Directory.CreateDirectory(target, UserOnly);
            Directory.CreateSymbolicLink(Path.Combine(baseFolder, code), target);

            IOException? exception = await Assert.That(() => InstallationCode.ControlPlaneFolder(installation)).Throws<IOException>();

            await Assert.That(exception?.Message.Contains(code) == true).IsTrue();
        });
    }

    [Test]
    [NotInParallel("ControlPlaneBaseFolder")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_Linux_Sub_Folder_Open_To_The_Group_Is_Refused()
    {
        if (OperatingSystem.IsLinux() is false)
            return;

        await WithInstallation(async (installation, baseFolder, code) =>
        {
            Directory.CreateDirectory(Path.Combine(baseFolder, code), UserOnly);

            File.SetUnixFileMode(Path.Combine(baseFolder, code), UserOnly | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);

            IOException? exception = await Assert.That(() => InstallationCode.ControlPlaneFolder(installation)).Throws<IOException>();

            await Assert.That(exception?.Message.Contains(code) == true).IsTrue();
        });
    }

    [Test]
    [NotInParallel("ControlPlaneBaseFolder")]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_Linux_Sub_Folder_That_Is_Missing_Gives_Its_Path()
    {
        if (OperatingSystem.IsLinux() is false)
            return;

        await WithInstallation(async (installation, baseFolder, code) =>
        {
            await Assert.That(InstallationCode.ControlPlaneFolder(installation)).IsEqualTo($"{baseFolder}/{code}");
        });
    }

    private const UnixFileMode UserOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserID();

    // Runs With A Scratch Installation And The Real Base Folder, Closed To Others, Which Is Restored Or Removed Afterwards Along With Anything The Body Made In It; "geteuid" Is Used Because The Engine And "InstallationCode" Name The Base Folder From It, And "id -u" Would Name The Real User, Which Differs Under "sudo"
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static async Task WithInstallation(Func<string, string, string, Task> body)
    {
        string installation = CreateScratchFolder();
        string baseFolder = $"/tmp/hon-{GetEffectiveUserID()}";
        string code = InstallationCode.FromCanonicalFolder(InstallationCode.CanonicalFolder(installation));
        string subFolder = Path.Combine(baseFolder, code);
        bool created = Directory.Exists(baseFolder) is false;
        UnixFileMode original = created ? default : File.GetUnixFileMode(baseFolder);

        try
        {
            if (created)
                Directory.CreateDirectory(baseFolder, UserOnly);
            else
                File.SetUnixFileMode(baseFolder, UserOnly);

            await body(installation, baseFolder, code);
        }

        finally
        {
            File.SetUnixFileMode(baseFolder, UserOnly);

            DirectoryInfo subFolderInformation = new (subFolder);

            if (subFolderInformation.LinkTarget is not null)
                File.Delete(subFolder);
            else if (Directory.Exists(subFolder))
                Directory.Delete(subFolder, recursive: true);

            if (created)
                Directory.Delete(baseFolder);
            else
                File.SetUnixFileMode(baseFolder, original);

            Directory.Delete(installation, recursive: true);
        }
    }

    private static string CreateScratchFolder()
        => Directory.CreateTempSubdirectory("installation-code-").FullName;
}
