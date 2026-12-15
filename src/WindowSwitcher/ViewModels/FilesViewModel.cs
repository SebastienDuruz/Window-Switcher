using System;
using CommunityToolkit.Mvvm.Input;

namespace WindowSwitcher.ViewModels;

/// <summary>
/// Backs the Files page of the settings window: shows the logs and config folders and
/// opens them. Opening a folder is delegated, so the view model stays UI-agnostic.
/// </summary>
public sealed class FilesViewModel
{
    /// <summary>
    /// Gets the folder that contains the log files.
    /// </summary>
    public string LogsFolder { get; }

    /// <summary>
    /// Gets the folder that contains <c>config.json</c>.
    /// </summary>
    public string ConfigFolder { get; }

    public IRelayCommand OpenLogsFolderCommand { get; }
    public IRelayCommand OpenConfigFolderCommand { get; }

    /// <param name="logsFolder">Folder that contains the log files.</param>
    /// <param name="configFolder">Folder that contains <c>config.json</c>.</param>
    /// <param name="openFolder">Opens a folder in the system file manager.</param>
    public FilesViewModel(string logsFolder, string configFolder, Action<string> openFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logsFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(configFolder);
        ArgumentNullException.ThrowIfNull(openFolder);

        LogsFolder = logsFolder;
        ConfigFolder = configFolder;
        OpenLogsFolderCommand = new RelayCommand(() => openFolder(LogsFolder));
        OpenConfigFolderCommand = new RelayCommand(() => openFolder(ConfigFolder));
    }
}
