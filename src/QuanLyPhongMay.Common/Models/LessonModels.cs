namespace QuanLyPhongMay.Common.Models;

public sealed record LessonView(DateTimeOffset ServerTime, Guid? Id, string? Title, string Help,
    StudentAssignment[] Assignments, string? Message = null);

public sealed record StudentAssignment(Guid Id, string Title, DateTimeOffset Deadline, string? PromptName,
    bool Received, bool Reopened, string? FileName, DateTimeOffset? SubmittedAt, Guid? Receipt);

public sealed record StationDiagnostics(string Version, bool Admin, bool Interactive, bool FolderReady, bool ViewerReady);

public sealed record LessonRequest(string Action, Guid Id = default, StationDiagnostics? Diagnostics = null);
