using RconixAgent.Services;

namespace RconixAgent.Tests.Services;

public sealed class BannedPlayersCacheTests
{
    private const ulong First = 76561198000009001;
    private const ulong Second = 76561198000009002;
    private const ulong Third = 76561198000009003;

    private readonly ManualTime _time = new(DateTimeOffset.FromUnixTimeMilliseconds(1_000_000));

    private long Now => _time.GetUtcNow().ToUnixTimeMilliseconds();

    [Fact]
    public void BanIsHeldUntilItExpires()
    {
        BannedPlayersCache cache = new(10, _time);

        cache.Add(First, Now + 1000);
        Assert.True(cache.IsBanned(First));

        _time.Advance(TimeSpan.FromMilliseconds(1000));
        Assert.False(cache.IsBanned(First));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void PermanentBanIsHeldForFiveMinutes()
    {
        BannedPlayersCache cache = new(10, _time);

        cache.Add(First, expiresAt: null);
        _time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromMilliseconds(1));
        Assert.True(cache.IsBanned(First));

        _time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(cache.IsBanned(First));
    }

    [Fact]
    public void LongBanIsHeldForFiveMinutesOnly()
    {
        BannedPlayersCache cache = new(10, _time);

        cache.Add(First, Now + (long)TimeSpan.FromDays(1).TotalMilliseconds);
        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.False(cache.IsBanned(First));
    }

    [Fact]
    public void LookingUpABanDoesNotExtendIt()
    {
        BannedPlayersCache cache = new(10, _time);

        cache.Add(First, expiresAt: null);
        _time.Advance(TimeSpan.FromMinutes(4));
        Assert.True(cache.IsBanned(First));

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.False(cache.IsBanned(First));
    }

    [Fact]
    public void ExpiredBanIsNotAdded()
    {
        BannedPlayersCache cache = new(10, _time);

        cache.Add(First, Now);

        Assert.False(cache.IsBanned(First));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void NewBanReplacesTheOldOne()
    {
        BannedPlayersCache cache = new(10, _time);

        cache.Add(First, expiresAt: null);
        cache.Add(First, Now + 1000);
        _time.Advance(TimeSpan.FromSeconds(2));

        Assert.False(cache.IsBanned(First));
    }

    [Fact]
    public void ExpiredBansAreDroppedFirstWhenFull()
    {
        BannedPlayersCache cache = new(2, _time);
        cache.Add(First, expiresAt: null);
        cache.Add(Second, Now + 1000);
        Assert.True(cache.IsBanned(Second)); // the most recently used, yet dropped once expired
        _time.Advance(TimeSpan.FromSeconds(2));

        cache.Add(Third, expiresAt: null);

        Assert.True(cache.IsBanned(First));
        Assert.True(cache.IsBanned(Third));
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void LeastRecentlyLookedUpBanIsDroppedWhenFull()
    {
        BannedPlayersCache cache = new(2, _time);
        cache.Add(First, expiresAt: null);
        cache.Add(Second, expiresAt: null);
        Assert.True(cache.IsBanned(First)); // looked up, so Second is now the least recently used, though added later

        cache.Add(Third, expiresAt: null);

        Assert.True(cache.IsBanned(First));
        Assert.False(cache.IsBanned(Second));
        Assert.True(cache.IsBanned(Third));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void CacheWithoutCapacityIsDisabled(int capacity)
    {
        BannedPlayersCache cache = new(capacity, _time);

        cache.Add(First, expiresAt: null);

        Assert.False(cache.IsEnabled);
        Assert.False(cache.IsBanned(First));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void BotSteamIdIsNeverBanned()
    {
        BannedPlayersCache cache = new(10, _time);

        cache.Add(0, expiresAt: null);

        Assert.False(cache.IsBanned(0));
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
