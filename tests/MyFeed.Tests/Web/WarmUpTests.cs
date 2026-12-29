using System.Net;
using Microsoft.Extensions.DependencyInjection;
using MyFeed.Core;

namespace MyFeed.Tests.Web;

/// <summary>The front page is put together once before the first request.</summary>
public sealed class WarmUpTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a failure there doesn't stop the app
    public async Task The_front_page_is_prepared_before_the_first_request(bool fails)
    {
        var asked = 0;
        using var app = new WebApp
        {
            MoreServices = s => s.AddSingleton(_ => ++asked == 1 && fails ? throw new InvalidOperationException("Not now.") : new LocalTime("Europe/Prague")),
        };
        using var client = app.CreateClient();
        Assert.Equal(1, asked);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/front")).StatusCode);
    }
}
