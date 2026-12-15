namespace QuanLyPhongMay.Common.Protocol;

public enum FileDestination : byte { Inbox, ZRoot, Classroom }
public enum FileSaveResult : byte { Saved, Unavailable, Denied, WriteFailed, Busy }

public static class FileDelivery
{
    // Transfer ID (16 bytes), destination (1 byte), then the original classroom file.
    public static PacketEnvelope Encode(Guid id, FileDestination destination, PacketEnvelope file)
    {
        if (id == Guid.Empty || !Enum.IsDefined(destination) || file.Type != PacketType.ClassroomFile)
            throw new ArgumentException("Yêu cầu chuyển tệp không hợp lệ.");
        var payload = new byte[17 + file.Payload.Length];
        id.TryWriteBytes(payload);
        payload[16] = (byte)destination;
        file.Payload.CopyTo(payload, 17);
        return new(PacketType.FileDelivery, payload);
    }

    public static bool TryDecode(byte[] payload, out Guid id, out FileDestination destination,
        out string name, out ReadOnlyMemory<byte> data)
    {
        id = default;
        destination = default;
        name = "";
        data = default;
        if (payload.Length < 17 || payload.Length > 17 + sizeof(ushort) + ClassroomFile.MaxNameBytes + ClassroomFile.MaxBytes) return false;
        id = new Guid(payload.AsSpan(0, 16));
        destination = (FileDestination)payload[16];
        return id != Guid.Empty && Enum.IsDefined(destination) &&
            ClassroomFile.TryDecode(payload[17..], out name, out data);
    }

    public static PacketEnvelope Receipt(Guid id, FileSaveResult result)
    {
        var payload = new byte[17];
        id.TryWriteBytes(payload);
        payload[16] = (byte)result;
        return new(PacketType.FileReceipt, payload);
    }
}
