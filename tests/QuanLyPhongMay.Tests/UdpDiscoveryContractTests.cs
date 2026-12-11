using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Security;
using QuanLyPhongMay.Agent.Discovery;

namespace QuanLyPhongMay.Tests;

public sealed class UdpDiscoveryContractTests
{
    [Fact]
    public void LanDiscoverMetadata_IsCoveredByHmacFields()
    {
        const string key = "room-secret";
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var message = new UdpDiscoverMessage
        {
            ServerName = "server-01",
            TcpPort = 8888,
            TlsPort = 8888,
            SecurityProfile = "lan",
            TimestampUnixMs = timestamp
        };
        message.AuthTag = PacketAuthHelper.ComputeTag(
            key,
            message.ServerName,
            message.TcpPort.ToString(),
            message.SecurityProfile,
            message.TlsPort.ToString(),
            message.TimestampUnixMs.ToString());

        Assert.True(PacketAuthHelper.VerifyTag(
            key,
            message.AuthTag,
            timestamp,
            message.ServerName,
            message.TcpPort.ToString(),
            message.SecurityProfile,
            message.TlsPort.ToString(),
            timestamp.ToString()));
        Assert.False(PacketAuthHelper.VerifyTag(
            key,
            message.AuthTag,
            timestamp,
            message.ServerName,
            message.TcpPort.ToString(),
            "dev",
            message.TlsPort.ToString(),
            timestamp.ToString()));
        Assert.False(PacketAuthHelper.VerifyTag(
            key,
            message.AuthTag,
            timestamp,
            message.ServerName,
            message.TcpPort.ToString(),
            message.SecurityProfile,
            "0",
            timestamp.ToString()));
    }

    [Fact]
    public void DevelopmentDiscoverMetadata_AllowsPlainTcpCompatibility()
    {
        var message = new UdpDiscoverMessage
        {
            SecurityProfile = "dev",
            TcpPort = 8888,
            TlsPort = 0
        };

        Assert.Equal("dev", message.SecurityProfile);
        Assert.Equal(0, message.TlsPort);
        Assert.True(UdpDiscoveryAgent.IsValidDiscoverMessage(message));
    }

    [Fact]
    public void DiscoveryRejectsUnknownProfileAndInvalidPorts()
    {
        var unknownProfile = new UdpDiscoverMessage { SecurityProfile = "staging", TcpPort = 8888 };
        var invalidTcp = new UdpDiscoverMessage { SecurityProfile = "dev", TcpPort = 0 };
        var lanWithoutTls = new UdpDiscoverMessage { SecurityProfile = "lan", TcpPort = 8888, TlsPort = 0 };

        Assert.False(UdpDiscoveryAgent.IsValidDiscoverMessage(unknownProfile));
        Assert.False(UdpDiscoveryAgent.IsValidDiscoverMessage(invalidTcp));
        Assert.False(UdpDiscoveryAgent.IsValidDiscoverMessage(lanWithoutTls));
    }
}
