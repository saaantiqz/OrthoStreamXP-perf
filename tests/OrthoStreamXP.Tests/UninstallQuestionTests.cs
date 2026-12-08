using OrthoStreamXP.Setup;

namespace OrthoStreamXP.Tests;

/// <summary>The uninstaller asks about the settings and pictures only when OrthoStreamXP is removed, not updated.</summary>
public sealed class UninstallQuestionTests
{
    [Theory]
    [InlineData("\"C:\\Windows\\System32\\msiexec.exe\" /i \"C:\\Users\\me\\Downloads\\OrthoStreamXP-Setup.msi\"")]
    [InlineData("msiexec.exe /I C:\\Setup\\OrthoStreamXP-Setup.msi ALLUSERS=1 /qb")]
    [InlineData("msiexec -i \"D:\\x y\\OrthoStreamXP-Setup.MSI\"")]
    [InlineData("msiexec.exe /package OrthoStreamXP-Setup.msi")]
    public void A_new_installer_running_is_an_update(string commandLine) =>
        Assert.True(Installation.InstallsPackage(commandLine));

    [Theory]
    [InlineData("MsiExec.exe /X{337E2AEF-05D6-4FA8-B8E5-30AE99FBECDC}")]
    [InlineData("msiexec.exe /x {337E2AEF-05D6-4FA8-B8E5-30AE99FBECDC}")]
    [InlineData("C:\\Windows\\system32\\msiexec.exe /V")]
    [InlineData("msiexec.exe /x \"C:\\installer\\old.msi\"")]
    [InlineData("msiexec /index.msi")]
    public void A_removal_or_the_installer_service_is_not(string commandLine) =>
        Assert.False(Installation.InstallsPackage(commandLine));

    [Fact]
    public void A_running_process_command_line_is_read()
    {
        string? line = Installation.CommandLineOf(Environment.ProcessId);
        Assert.NotNull(line);
        Assert.Contains(Path.GetFileNameWithoutExtension(Environment.ProcessPath!), line, StringComparison.OrdinalIgnoreCase);
    }
}
