using System.Net;
using YourFeed.Channels.Fetching;

namespace YourFeed.Tests.Fetching;

public class AddressRulesTests
{
    [Theory]
    [InlineData("127.0.0.1")] [InlineData("127.8.8.8")] [InlineData("0.0.0.0")] [InlineData("0.1.2.3")]
    [InlineData("10.0.0.1")] [InlineData("172.16.0.1")] [InlineData("172.31.255.255")] [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")] [InlineData("100.64.0.1")] [InlineData("100.127.255.255")] [InlineData("168.63.129.16")]
    [InlineData("224.0.0.1")] [InlineData("239.1.1.1")] [InlineData("240.0.0.1")] [InlineData("255.255.255.255")]
    [InlineData("192.0.0.1")] [InlineData("192.0.2.1")] [InlineData("198.18.0.1")] [InlineData("198.51.100.1")] [InlineData("203.0.113.1")]
    [InlineData("::")] [InlineData("::1")] [InlineData("fe80::1")] [InlineData("fec0::1")] [InlineData("fc00::1")] [InlineData("fd12:3456::1")] [InlineData("ff02::1")]
    [InlineData("::ffff:127.0.0.1")] [InlineData("::ffff:10.0.0.1")] [InlineData("::ffff:169.254.169.254")] [InlineData("::127.0.0.1")]
    [InlineData("64:ff9b::7f00:1")] [InlineData("64:ff9b::a9fe:a9fe")] [InlineData("2002:7f00:1::")] [InlineData("2002:a00:1::1")] [InlineData("2001:db8::1")] [InlineData("2001:0:1::1")]
    public void Internal_addresses_are_refused(string address) => Assert.False(AddressRules.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")] [InlineData("1.1.1.1")] [InlineData("172.15.0.1")] [InlineData("172.32.0.1")] [InlineData("100.63.0.1")] [InlineData("100.128.0.1")]
    [InlineData("185.199.108.153")] [InlineData("2606:4700:4700::1111")] [InlineData("2a00:1450:4001::1")] [InlineData("::ffff:8.8.8.8")]
    public void Public_addresses_are_allowed(string address) => Assert.True(AddressRules.IsPublic(IPAddress.Parse(address)));
}
