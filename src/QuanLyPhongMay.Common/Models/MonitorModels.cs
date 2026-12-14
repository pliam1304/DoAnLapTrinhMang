namespace QuanLyPhongMay.Common.Models;

public sealed record MonitorCommand(string Mode, Guid Id);
public sealed record MonitorEvent(string Kind, string Name, DateTimeOffset Start,
    DateTimeOffset? End = null, string? Detail = null);
public sealed record MonitorReport(Guid Id, MonitorEvent Event);
