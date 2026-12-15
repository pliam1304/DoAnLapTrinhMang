using System.Text.Json;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Server.State;

internal sealed record LessonInfo(Guid Id, string Title, bool Closed, AssignmentInfo[] Assignments, HelpInfo[] Help);
internal sealed record AssignmentInfo(Guid Id, string Title, DateTimeOffset Deadline, string? PromptName, ProgressInfo[] Progress);
internal sealed record ProgressInfo(string ClientId, DateTimeOffset Deadline, bool Received, bool Reopened,
    string? FileName, DateTimeOffset? SubmittedAt);
internal sealed record HelpInfo(string ClientId, DateTimeOffset RaisedAt, bool Accepted);

internal sealed class LessonStore(string root)
{
    private sealed record Submission(string ClientId, Guid AssignmentId, Guid RequestId, Guid? Blob);
    private sealed record Catalog(List<LessonInfo> Lessons, List<Submission> Receipts);
    private readonly object _gate = new();
    private Catalog? _catalog;
    private string Index => Path.Combine(root, "lessons.json");
    private string Blob(Guid id) => Path.Combine(root, id.ToString("N") + ".bin");
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private Catalog State => _catalog ??= File.Exists(Index)
        ? JsonSerializer.Deserialize<Catalog>(File.ReadAllBytes(Index)) ?? throw new InvalidDataException()
        : new([], []);

    // Publish the new index only after the replacement file is durable. Readers share the same lock.
    private void Commit(Catalog next, Guid? newFile = null, byte[]? data = null)
    {
        Directory.CreateDirectory(root);
        string tmp = Index + ".tmp";
        try
        {
            if (newFile.HasValue) Write(Blob(newFile.Value), data!);
            Write(tmp, JsonSerializer.SerializeToUtf8Bytes(next));
            File.Move(tmp, Index, true);
            _catalog = next;
        }
        catch
        {
            if (newFile.HasValue) File.Delete(Blob(newFile.Value));
            throw;
        }
        finally { File.Delete(tmp); }

        static void Write(string path, byte[] content)
        {
            using var stream = File.Create(path);
            stream.Write(content);
            stream.Flush(true);
        }
    }

    private LessonInfo Find(Guid id, bool allowClosed = false)
    {
        var l = State.Lessons.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("Không tìm thấy buổi học.");
        if (l.Closed && !allowClosed) throw new InvalidOperationException("Buổi học đã đóng.");
        return l;
    }

    private AssignmentInfo Get(Guid id, bool allowClosed = false)
    {
        var l = State.Lessons.FirstOrDefault(x => x.Assignments.Any(a => a.Id == id))
            ?? throw new InvalidOperationException("Không tìm thấy bài tập.");
        if (l.Closed && !allowClosed) throw new InvalidOperationException("Buổi học đã đóng.");
        return l.Assignments.First(a => a.Id == id);
    }

    private Catalog Replace(LessonInfo lesson) => State with
    {
        Lessons = State.Lessons.Select(l => l.Id == lesson.Id ? lesson : l).ToList()
    };

    private Catalog Replace(AssignmentInfo a)
    {
        var l = State.Lessons.First(x => x.Assignments.Any(t => t.Id == a.Id));
        return Replace(l with { Assignments = l.Assignments.Select(t => t.Id == a.Id ? a : t).ToArray() });
    }

    private static ProgressInfo Progress(AssignmentInfo a, string client) =>
        a.Progress.FirstOrDefault(p => Same(p.ClientId, client)) ?? new(client, a.Deadline, false, false, null, null);

    private static AssignmentInfo Update(AssignmentInfo a, ProgressInfo p) =>
        a with { Progress = [.. a.Progress.Where(x => !Same(p.ClientId, x.ClientId)), p] };

    private static string Title(string title) => !string.IsNullOrWhiteSpace(title) && title.Length <= 160
        ? title.Trim() : throw new InvalidOperationException("Tên cần từ 1 đến 160 ký tự.");

    internal LessonInfo[] List() { lock (_gate) return State.Lessons.ToArray(); }

    internal Guid Create(string title)
    {
        lock (_gate)
        {
            if (State.Lessons.Any(l => !l.Closed)) throw new InvalidOperationException("Hãy đóng buổi đang mở trước.");
            var lesson = new LessonInfo(Guid.NewGuid(), Title(title), false, [], []);
            Commit(State with { Lessons = [lesson, .. State.Lessons] });
            return lesson.Id;
        }
    }

    internal Guid Assign(Guid lessonId, string title, DateTimeOffset deadline, string? name, byte[]? data)
    {
        lock (_gate)
        {
            var l = Find(lessonId);
            if (deadline <= DateTimeOffset.UtcNow || deadline.Year > 9998)
                throw new InvalidOperationException("Hạn nộp phải ở tương lai.");
            if ((name is null) != (data is null) || data is not null &&
                (!ClassroomFile.IsSafeName(name) || data.Length > ClassroomFile.MaxBytes))
                throw new InvalidOperationException("Tên tệp đề không hợp lệ hoặc vượt 5 MiB.");
            var a = new AssignmentInfo(Guid.NewGuid(), Title(title), deadline, name, []);
            Commit(Replace(l with { Assignments = [a, .. l.Assignments] }), data is null ? null : a.Id, data);
            return a.Id;
        }
    }

    internal void Close(Guid id)
    {
        lock (_gate) Commit(Replace(Find(id) with { Closed = true, Help = [] }));
    }

    internal void Delete(Guid id)
    {
        lock (_gate)
        {
            var l = Find(id, true);
            var ids = l.Assignments.Select(a => a.Id).ToHashSet();
            var obsolete = State.Receipts.Where(r => ids.Contains(r.AssignmentId) && r.Blob.HasValue).ToArray();
            Commit(new(State.Lessons.Where(x => x.Id != id).ToList(),
                State.Receipts.Where(r => !ids.Contains(r.AssignmentId)).ToList()));
            foreach (var r in obsolete) File.Delete(Blob(r.Blob!.Value));
            foreach (var aid in ids) File.Delete(Blob(aid));
        }
    }

    internal void Extend(Guid id, string? client, int minutes)
    {
        if (minutes is < 1 or > 10080) throw new InvalidOperationException("Số phút phải từ 1 đến 10080.");
        lock (_gate)
        {
            var a = Get(id);
            var now = DateTimeOffset.UtcNow;
            DateTimeOffset Later(DateTimeOffset time) => (time < now ? now : time).AddMinutes(minutes);
            if (client is null)
                Commit(Replace(a with { Deadline = Later(a.Deadline),
                    Progress = a.Progress.Select(p => p with { Deadline = Later(p.Deadline) }).ToArray() }));
            else
            {
                var p = Progress(a, client);
                Commit(Replace(Update(a, p with { Deadline = Later(p.Deadline) })));
            }
        }
    }

    internal void Reopen(Guid id, string client)
    {
        lock (_gate)
        {
            var a = Get(id);
            var p = Progress(a, client);
            if (Receipt(id, client) is null) throw new InvalidOperationException("Máy chưa nộp bài.");
            Commit(Replace(Update(a, p with { Reopened = true })));
        }
    }

    internal void Received(Guid id, string client)
    {
        lock (_gate)
        {
            var a = Get(id);
            var p = Progress(a, client);
            if (!p.Received) Commit(Replace(Update(a, p with { Received = true })));
        }
    }

    internal void Help(Guid id, string client, string action)
    {
        lock (_gate)
        {
            var l = Find(id);
            var h = l.Help.FirstOrDefault(x => Same(x.ClientId, client));
            HelpInfo[] queue = action switch
            {
                "raise" when h is null => [.. l.Help, new(client, DateTimeOffset.UtcNow, false)],
                "raise" => l.Help,
                "accept" when h is not null => l.Help.Select(x => x == h ? h with { Accepted = true } : x).ToArray(),
                "cancel" or "complete" => l.Help.Where(x => x != h).ToArray(),
                _ => throw new InvalidOperationException("Yêu cầu hỗ trợ không hợp lệ.")
            };
            if (!queue.SequenceEqual(l.Help)) Commit(Replace(l with { Help = queue }));
        }
    }

    private Submission? Latest(Guid id, string client) =>
        State.Receipts.LastOrDefault(r => r.AssignmentId == id && Same(r.ClientId, client));

    internal Guid? Receipt(Guid id, string client) { lock (_gate) return Latest(id, client)?.RequestId; }

    internal void Submit(Guid id, string client, Guid request, string name, byte[] data,
        DateTimeOffset started, DateTimeOffset finished)
    {
        lock (_gate)
        {
            var a = Get(id);
            if (request == Guid.Empty || !ClassroomFile.IsSafeName(name) || data.Length > ClassroomFile.MaxBytes)
                throw new InvalidOperationException("Tệp hoặc mã lượt nộp không hợp lệ.");
            if (State.Receipts.Any(r => r.AssignmentId == id && Same(r.ClientId, client) && r.RequestId == request))
                return;
            var p = Progress(a, client);
            var old = Latest(id, client);
            if (old is not null && !p.Reopened) throw new InvalidOperationException("Máy đã nộp bài. Cần giáo viên mở lại.");
            if (started >= p.Deadline || finished > p.Deadline.AddSeconds(30) || finished < started)
                throw new InvalidOperationException("Đã quá hạn nhận bài.");
            var blob = Guid.NewGuid();
            var next = Replace(Update(a, p with { FileName = name, SubmittedAt = finished, Reopened = false }));
            var receipts = State.Receipts.Select(r => r == old ? r with { Blob = null } : r).ToList();
            receipts.Add(new(client, id, request, blob));
            Commit(next with { Receipts = receipts }, blob, data);
            if (old?.Blob is Guid obsolete) File.Delete(Blob(obsolete));
        }
    }

    internal void DeleteSubmission(Guid id, string client)
    {
        lock (_gate)
        {
            var a = Get(id, true);
            var old = Latest(id, client);
            if (old?.Blob is not Guid blob) throw new InvalidOperationException("Không có tệp bài nộp.");
            var next = Replace(Update(a, Progress(a, client) with { FileName = null, Reopened = false }));
            Commit(next with { Receipts = State.Receipts.Select(r => r == old ? r with { Blob = null } : r).ToList() });
            File.Delete(Blob(blob));
        }
    }

    internal (string Name, byte[] Data) Read(Guid id, string? client)
    {
        lock (_gate)
        {
            var a = Get(id, true);
            if (client is null && a.PromptName is string prompt) return (prompt, File.ReadAllBytes(Blob(id)));
            if (client is not null && Latest(id, client)?.Blob is Guid blob)
                return (Progress(a, client).FileName!, File.ReadAllBytes(Blob(blob)));
            throw new InvalidOperationException("Không có tệp.");
        }
    }

    internal LessonView ViewFor(string client, string? message = null)
    {
        lock (_gate)
        {
            var l = State.Lessons.FirstOrDefault(x => !x.Closed);
            var h = l?.Help.FirstOrDefault(x => Same(x.ClientId, client));
            return new(DateTimeOffset.UtcNow, l?.Id, l?.Title, h is null ? "off" : h.Accepted ? "accepted" : "raised",
                l?.Assignments.Select(a =>
                {
                    var p = Progress(a, client);
                    return new StudentAssignment(a.Id, a.Title, p.Deadline, a.PromptName, p.Received,
                        p.Reopened, p.FileName, p.SubmittedAt, Receipt(a.Id, client));
                }).ToArray() ?? [], message);
        }
    }
}
