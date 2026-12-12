using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Server.State;

internal static class ClassroomFileInbox
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuanLyPhongMay", "Submissions");

    internal static Task<string> SaveAsync(
        string clientId, string name, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        string label = new(clientId.Take(24)
            .Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
        return ClassroomFile.SaveAsync(Folder, $"{label}_{name}", content, ct);
    }

    internal static IEnumerable<FileInfo> List() => Directory.Exists(Folder)
        ? new DirectoryInfo(Folder).EnumerateFiles("*_*").Where(file =>
            file.Name.Length > 33 && file.Name[32] == '_' && Guid.TryParseExact(file.Name[..32], "N", out _))
        : Enumerable.Empty<FileInfo>();

    internal static FileInfo? Find(Guid id) => Directory.Exists(Folder)
        ? new DirectoryInfo(Folder).EnumerateFiles(id.ToString("N") + "_*").FirstOrDefault()
        : null;
}
