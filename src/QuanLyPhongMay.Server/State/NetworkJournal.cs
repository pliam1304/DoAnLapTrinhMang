using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Server.State;

internal sealed record NetworkEvent(long Id, DateTimeOffset At, string Protocol, string Direction,
    string Peer, string Kind, byte? Code, int PayloadBytes, string Detail, string? CommandId, bool Background)
{
    public int Bytes => PayloadBytes + (Code.HasValue ? ProtocolConstants.HeaderSize : 0);
    public long Bits => Bytes * 8L;
}

internal sealed class NetworkJournal
{
    // Keep frequent frames and discovery traffic from evicting commands and their replies.
    private readonly Queue<NetworkEvent> _control = new(), _background = new(), _udp = new();
    private readonly object _gate = new();
    private long _sequence;

    internal void Udp(string direction, string peer, string kind, int bytes, string detail) =>
        Record(_udp, direction, peer, kind, null, bytes, detail, null);

    internal void Tcp(string direction, string peer, PacketEnvelope packet, string detail = "", string? commandId = null)
    {
        bool frequent = packet.Type is PacketType.ScreenFrame or PacketType.TeacherScreenFrame or
            PacketType.PingPong or PacketType.LessonView or PacketType.LessonRequest or PacketType.LessonChunk;
        Record(frequent ? _background : _control, direction, peer, packet.Type.ToString(),
            (byte)packet.Type, packet.Payload.Length, detail, commandId);
    }

    private void Record(Queue<NetworkEvent> queue, string direction, string peer, string kind, byte? code,
        int bytes, string detail, string? commandId)
    {
        lock (_gate)
        {
            if (queue.Count >= 128) queue.Dequeue();
            queue.Enqueue(new(++_sequence, DateTimeOffset.UtcNow, code.HasValue ? "TCP" : "UDP",
                direction, peer, kind, code, bytes, detail, commandId, queue == _background));
        }
    }

    internal NetworkEvent[] Read(long after = 0)
    {
        lock (_gate)
            return _control.Concat(_udp).Concat(_background).Where(x => x.Id > after)
                .OrderByDescending(x => x.Id).ToArray();
    }
}
