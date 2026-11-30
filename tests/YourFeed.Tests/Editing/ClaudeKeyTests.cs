using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.UserSecrets;
using YourFeed.Claude;
using YourFeed.Collector;
using YourFeed.Core.Asking;
using YourFeed.Web;

namespace YourFeed.Tests.Editing;

public class ClaudeKeyTests
{
    private static IClaudeApi Open(string? key) =>
        ClaudeApi.Open(new ConfigurationBuilder().AddInMemoryCollection([KeyValuePair.Create("Claude:ApiKey", key)]).Build());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("<paste your Claude API key here>")]
    public void Without_a_key_or_with_the_placeholder_Claude_is_not_called(string? key) => Assert.IsType<NoClaude>(Open(key));

    [Fact]
    public void A_key_is_used() => Assert.IsType<ClaudeApi>(Open("some-key"));

    [Theory]
    [InlineData(typeof(WebProgram))]
    [InlineData(typeof(CollectorProgram))]
    public void Both_programs_share_one_place_for_secrets(Type program) =>
        Assert.Equal("yourfeed", program.Assembly.GetCustomAttribute<UserSecretsIdAttribute>()?.UserSecretsId);
}
