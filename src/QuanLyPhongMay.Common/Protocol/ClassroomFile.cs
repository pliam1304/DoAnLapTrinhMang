using System.Buffers.Binary;
using System.Text;

namespace QuanLyPhongMay.Common.Protocol;

public static class ClassroomFile
{
    public const int MaxBytes = 5 * 1024 * 1024;
    internal const int MaxNameBytes = 180;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static bool IsSafeName(string? name) => IsSafeName(name, MaxNameBytes);

    private static bool IsSafeName(string? name, int maxBytes) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= maxBytes &&
        !name.EndsWith('.') && !name.EndsWith(' ') &&
        !name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)) &&
        Encoding.UTF8.GetByteCount(name) <= maxBytes;

    public static PacketEnvelope Encode(string name, ReadOnlySpan<byte> content)
    {
        if (!IsSafeName(name) || content.Length > MaxBytes)
        {
            throw new ArgumentException("Tên hoặc kích thước tệp không hợp lệ.");
        }

        byte[] fileName = Utf8.GetBytes(name);
        byte[] payload = new byte[sizeof(ushort) + fileName.Length + content.Length];
        BinaryPrimitives.WriteUInt16BigEndian(payload, (ushort)fileName.Length);
        fileName.CopyTo(payload, sizeof(ushort));
        content.CopyTo(payload.AsSpan(sizeof(ushort) + fileName.Length));
        return new PacketEnvelope(PacketType.ClassroomFile, payload);
    }

    public static bool TryDecode(byte[] payload, out string name, out ReadOnlyMemory<byte> content)
    {
        name = string.Empty;
        content = default;
        if (payload.Length < sizeof(ushort))
        {
            return false;
        }

        int length = BinaryPrimitives.ReadUInt16BigEndian(payload);
        int dataStart = sizeof(ushort) + length;
        if (length is 0 or > MaxNameBytes || payload.Length < dataStart ||
            payload.Length - dataStart > MaxBytes)
        {
            return false;
        }

        try
        {
            name = Utf8.GetString(payload, sizeof(ushort), length);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        if (!IsSafeName(name))
        {
            return false;
        }

        content = payload.AsMemory(dataStart);
        return true;
    }

    public static async Task<string> SaveAsync(
        string folder, string name, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        if (!IsSafeName(name, MaxNameBytes + 25) || content.Length > MaxBytes)
        {
            throw new ArgumentException("Tên hoặc kích thước tệp không hợp lệ.");
        }

        Directory.CreateDirectory(folder);
        string id = Guid.NewGuid().ToString("N");
        string temporary = Path.Combine(folder, id + ".part");
        string saved = Path.Combine(folder, id + "_" + name);
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, useAsync: true))
            {
                await file.WriteAsync(content, ct).ConfigureAwait(false);
            }

            File.Move(temporary, saved);
            return saved;
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
