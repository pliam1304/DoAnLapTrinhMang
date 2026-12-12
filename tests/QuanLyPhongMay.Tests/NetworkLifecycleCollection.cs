namespace QuanLyPhongMay.Tests;

/// <summary>
/// Các test này dùng loopback listeners/long-lived lifecycle tasks; chạy tuần tự với nhau để
/// scheduler contention không biến barrier của test này thành timeout của test kia.
/// </summary>
[CollectionDefinition("NetworkLifecycle")]
public sealed class NetworkLifecycleCollection
{
}
