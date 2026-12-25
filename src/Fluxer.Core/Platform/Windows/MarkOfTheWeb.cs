using Serilog;

namespace Fluxer.Core.Platform.Windows;

public static class MarkOfTheWeb
{
    /// Writes the Zone.Identifier ADS (Internet zone) so SmartScreen/Office treat the file as downloaded.
    public static void Apply(string path, string? hostUrl, string? referrerUrl)
    {
        var lines = new List<string> { "[ZoneTransfer]", "ZoneId=3" };
        if (!string.IsNullOrEmpty(referrerUrl)) lines.Add("ReferrerUrl=" + referrerUrl);
        if (!string.IsNullOrEmpty(hostUrl)) lines.Add("HostUrl=" + hostUrl);
        try { File.WriteAllLines(path + ":Zone.Identifier", lines); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // FAT32/exFAT have no ADS, a read-only file refuses one; not fatal
    }

    /// Gives every file under "directory" the mark "source" carries, as Explorer does when it unpacks a downloaded
    /// archive: without it a program inside a zip would start with no SmartScreen check. A source without a mark
    /// (the user unblocked it, or it was never downloaded) leaves the files alone.
    public static void CopyToTree(string source, string directory)
    {
        byte[] mark;
        try { mark = File.ReadAllBytes(source + ":Zone.Identifier"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var file in Directory.EnumerateFiles(directory, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            try { File.WriteAllBytes(file + ":Zone.Identifier", mark); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning("Not marked as downloaded: {File}: {Error}", file, e.Message); }
    }
}
