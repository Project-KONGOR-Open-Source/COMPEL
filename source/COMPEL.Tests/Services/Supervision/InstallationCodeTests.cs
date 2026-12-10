using System.Diagnostics;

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
            }
            else
            {
                Directory.CreateSymbolicLink(link, target);
            }

            await Assert.That(InstallationCode.CanonicalFolder(link)).IsEqualTo(InstallationCode.CanonicalFolder(target));
        }

        finally
        {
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
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task The_Linux_Base_Folder_Open_To_Others_Is_Refused()
    {
        if (OperatingSystem.IsLinux() is false)
            return;

        string installation = CreateScratchFolder();
        string baseFolder = $"/tmp/hon-{GetUserNumber()}";
        bool created = Directory.Exists(baseFolder) is false;
        UnixFileMode original = created ? default : File.GetUnixFileMode(baseFolder);

        try
        {
            if (created)
                Directory.CreateDirectory(baseFolder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            File.SetUnixFileMode(baseFolder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

            await Assert.That(() => InstallationCode.ControlPlaneFolder(installation)).Throws<IOException>();
        }

        finally
        {
            if (created)
                Directory.Delete(baseFolder, recursive: true);
            else
                File.SetUnixFileMode(baseFolder, original);

            Directory.Delete(installation, recursive: true);
        }
    }

    private static string CreateScratchFolder()
        => Directory.CreateTempSubdirectory("installation-code-").FullName;

    private static string GetUserNumber()
    {
        using Process process = Process.Start(new ProcessStartInfo("id", "-u") { UseShellExecute = false, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("The User Number Could Not Be Read");

        string output = process.StandardOutput.ReadToEnd().Trim();

        process.WaitForExit();

        return output;
    }
}
