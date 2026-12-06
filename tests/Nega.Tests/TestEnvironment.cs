using System.Runtime.CompilerServices;

namespace Nega.Tests;

/// <summary>
/// Cấu hình môi trường cho cả assembly test, chạy trước khi <c>NegaRuntimeConfig.Current</c> được nạp lần đầu.
/// Đặt NEGA_CLUSTER_KEY để test handshake không phụ thuộc việc máy chạy có .env hay không; không sửa .env của người dùng.
/// </summary>
internal static class TestEnvironment
{
    internal const string ClusterKey = "nega-test-cluster-key";

    [ModuleInitializer]
    internal static void Initialize()
    {
        Environment.SetEnvironmentVariable("NEGA_CLUSTER_KEY", ClusterKey);
    }
}
