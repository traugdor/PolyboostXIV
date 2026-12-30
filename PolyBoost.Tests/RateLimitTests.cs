using PolyBoost.Core;
using Xunit;

namespace PolyBoost.Tests;

public class RateLimitTests
{
    [Fact]
    public void StopsAfterTheLimitAndRecoversLater()
    {
        var limit = new RateLimit(3, TimeSpan.FromMinutes(1));
        var start = new DateTime(2026, 1, 1);
        for (var i = 0; i < 3; i++)
            Assert.True(limit.Allow(start.AddSeconds(i)));
        Assert.False(limit.Allow(start.AddSeconds(10)));
        Assert.True(limit.Allow(start.AddSeconds(61)));
        limit.Reset();
        Assert.True(limit.Allow(start.AddSeconds(61)));
    }
}
