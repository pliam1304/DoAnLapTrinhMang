namespace QuanLyPhongMay.Common.Protocol;

// Each chunk is a separate frame so pongs and controls can use the same connection.
public sealed record LessonChunk(Guid AssignmentId, Guid RequestId, string Name, int Size, int Offset, byte[] Data)
{
    public const int ChunkSize = 64 * 1024;

    public static IEnumerable<PacketEnvelope> Encode(Guid assignmentId, Guid requestId, string name, byte[] data)
    {
        if (assignmentId == Guid.Empty || requestId == Guid.Empty || !ClassroomFile.IsSafeName(name)
            || data.Length > ClassroomFile.MaxBytes)
            throw new ArgumentException("Tệp hoặc mã lượt truyền không hợp lệ.");
        int offset = 0;
        do
        {
            var part = data[offset..Math.Min(offset + ChunkSize, data.Length)];
            yield return PacketEnvelope.FromJson(PacketType.LessonChunk,
                new LessonChunk(assignmentId, requestId, name, data.Length, offset, part));
            offset += part.Length;
        } while (offset < data.Length);
    }
}

public sealed class LessonTransfer
{
    private LessonChunk? _first;
    private MemoryStream? _buffer;
    public DateTimeOffset Started { get; private set; }

    public byte[]? Append(LessonChunk part, DateTimeOffset received)
    {
        if (part.AssignmentId == Guid.Empty || part.RequestId == Guid.Empty ||
            !ClassroomFile.IsSafeName(part.Name) || part.Size is < 0 or > ClassroomFile.MaxBytes ||
            part.Offset < 0 || part.Offset > part.Size || part.Data is null ||
            part.Data.Length != Math.Min(LessonChunk.ChunkSize, part.Size - part.Offset))
            throw new InvalidDataException("Phần tệp không hợp lệ.");
        if (part.Offset == 0)
        {
            _first = part;
            _buffer = new MemoryStream();
            Started = received;
        }
        if (_first is null || _buffer is null || part.Offset != _buffer.Length ||
            part.AssignmentId != _first.AssignmentId || part.RequestId != _first.RequestId ||
            part.Name != _first.Name || part.Size != _first.Size)
            throw new InvalidDataException("Sai thứ tự hoặc mã lượt truyền.");
        _buffer.Write(part.Data);
        if (_buffer.Length < part.Size) return null;
        var bytes = _buffer.ToArray();
        _buffer.Dispose();
        _buffer = null;
        _first = null;
        return bytes;
    }
}
