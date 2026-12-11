using System.Runtime.CompilerServices;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// Cấu hình môi trường cho cả assembly test, chạy trước khi <c>QuanLyPhongMayRuntimeConfig.Current</c> được nạp lần đầu.
/// Đặt PHONGMAY_CLUSTER_KEY để test handshake không phụ thuộc việc máy chạy có .env hay không; không sửa .env của người dùng.
/// </summary>
internal static class TestEnvironment
{
    internal const string ClusterKey = "phongmay-test-cluster-key";

    [ModuleInitializer]
    internal static void Initialize()
    {
        Environment.SetEnvironmentVariable("PHONGMAY_CLUSTER_KEY", ClusterKey);
    }
}
