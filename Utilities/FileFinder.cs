using System.IO;

namespace Reports.Utilities;

/// <summary>The user's Downloads folder (where FlexOffice files and pasted screenshots are saved).</summary>
public static class FileFinder
{
    public static string DownloadsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
}
