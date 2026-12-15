using WindowSwitcher.ViewModels;
using Xunit;

namespace WindowSwitcher.Tests.Windows;

public sealed class FilesViewModelTests
{
    [Fact]
    public void Folders_AreExposed()
    {
        var sut = new FilesViewModel("/logs", "/config", _ => { });

        Assert.Equal("/logs", sut.LogsFolder);
        Assert.Equal("/config", sut.ConfigFolder);
    }

    [Fact]
    public void OpenCommands_OpenTheMatchingFolder()
    {
        var opened = new List<string>();
        var sut = new FilesViewModel("/logs", "/config", opened.Add);

        sut.OpenLogsFolderCommand.Execute(null);
        sut.OpenConfigFolderCommand.Execute(null);

        Assert.Equal(["/logs", "/config"], opened);
    }

    [Theory]
    [InlineData("", "/config")]
    [InlineData("/logs", " ")]
    public void Constructor_RejectsAnEmptyFolder(string logsFolder, string configFolder)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            new FilesViewModel(logsFolder, configFolder, _ => { })
        );
    }
}
