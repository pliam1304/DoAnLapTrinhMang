using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Agent.Control;

internal static class FileReceiver
{
    internal static string? Resolve(FileDestination destination) => destination switch
    {
        FileDestination.Inbox => Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "QuanLyPhongMay", "ReceivedFiles"),
        FileDestination.ZRoot when OperatingSystem.IsWindows() && Directory.Exists(@"Z:\") => @"Z:\",
        FileDestination.Classroom => DriveMonitor.ResolveClassroomPath(),
        _ => null
    };

    internal static async Task<FileSaveResult> SaveAsync(FileDestination destination, string name,
        ReadOnlyMemory<byte> data, CancellationToken ct, Action<string>? saved = null)
    {
        try
        {
            var folder = Resolve(destination);
            if (folder == null) return FileSaveResult.Unavailable;
            string path = await ClassroomFile.SaveAsync(folder, name, data, ct).ConfigureAwait(false);
            saved?.Invoke(path);
            Console.WriteLine($"[Tệp lớp học] Đã lưu: {path}");
            return FileSaveResult.Saved;
        }
        catch (UnauthorizedAccessException) { return FileSaveResult.Denied; }
        catch (DirectoryNotFoundException) { return FileSaveResult.Unavailable; }
        catch (IOException) { return FileSaveResult.WriteFailed; }
    }
}
