using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Tests;

public sealed class LessonStoreTests
{
    [Fact]
    public void LessonAndAssignmentPersistAcrossInstances()
    {
        var root = Path.Combine(Path.GetTempPath(), "lesson-store-" + Guid.NewGuid());
        try
        {
            var now = DateTimeOffset.UtcNow.AddMinutes(5);
            var store = new LessonStore(root);
            var lesson = store.Create("Lab");
            var assignment = store.Assign(lesson, "Task", now, "prompt.txt", [1, 2, 3]);
            var reloaded = new LessonStore(root);
            Assert.Equal("Lab", Assert.Single(reloaded.List()).Title);
            Assert.Equal(assignment, Assert.Single(Assert.Single(reloaded.List()).Assignments).Id);
            Assert.Equal(new byte[] { 1, 2, 3 }, reloaded.Read(assignment, null).Data);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void DuplicateReceiptDoesNotReplaceSubmission()
    {
        var root = Path.Combine(Path.GetTempPath(), "lesson-store-" + Guid.NewGuid());
        try
        {
            var store = new LessonStore(root);
            var lesson = store.Create("Lab");
            var aid = store.Assign(lesson, "Task", DateTimeOffset.UtcNow.AddMinutes(5), null, null);
            var start = DateTimeOffset.UtcNow;
            var request = Guid.NewGuid();
            store.Submit(aid, "CLIENT", request, "a.txt", [1], start, start.AddSeconds(1));
            store.Submit(aid, "client", request, "b.txt", [2], start, start.AddSeconds(1));
            Assert.Equal(new byte[] { 1 }, store.Read(aid, "client").Data);
        }
        finally { Directory.Delete(root, true); }
    }
}
