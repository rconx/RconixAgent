namespace RconixAgent.Services;

/// <summary>
/// Remembers the players the agent server has banned, so that a banned player who joins again is kicked right away,
/// without asking the server. A ban is remembered until it expires, but for no longer than 5 minutes,
/// so that a ban lifted on the server soon stops being enforced here. Holds at most a set number of bans: once full,
/// the expired bans are dropped first, then the ban looked up least recently. A capacity of 0 disables the cache.
/// Safe to use from any thread.
/// </summary>
public sealed class BannedPlayersCache
{
    /// <summary>
    /// The longest a ban is remembered, permanent bans included.
    /// </summary>
    private const long MaxBanAgeMilliseconds = 5 * 60 * 1000;

    private readonly int _capacity;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<ulong, Ban> _bans = [];

    /// <summary>
    /// Counts the lookups and additions, stamping each ban with when it was last used. Guarded by the lock.
    /// </summary>
    private long _useCount;

    private sealed class Ban(long expiresAt, long lastUsed)
    {
        /// <summary>
        /// When the cached ban expires, in Unix epoch milliseconds.
        /// </summary>
        public long ExpiresAt { get; } = expiresAt;

        /// <summary>
        /// The <see cref="_useCount"/> when the ban was last looked up or added.
        /// </summary>
        public long LastUsed { get; set; } = lastUsed;
    }

    /// <param name="capacity">The most bans the cache holds; 0 or less disables it.</param>
    public BannedPlayersCache(int capacity, TimeProvider? time = null)
    {
        _capacity = Math.Max(capacity, 0);
        _time = time ?? TimeProvider.System;
    }

    public bool IsEnabled => _capacity > 0;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _bans.Count;
            }
        }
    }

    /// <summary>
    /// Records the ban of the player, replacing the one recorded before. An expired ban is not recorded.
    /// </summary>
    /// <param name="expiresAt">When the ban expires, in Unix epoch milliseconds, or null for a permanent ban.</param>
    public void Add(ulong steamId, long? expiresAt)
    {
        if (!IsEnabled || steamId == 0)
        {
            return;
        }

        long now = Now();
        long cachedUntil = Math.Min(expiresAt ?? long.MaxValue, now + MaxBanAgeMilliseconds);
        lock (_lock)
        {
            _bans.Remove(steamId);
            if (cachedUntil <= now)
            {
                return;
            }

            if (_bans.Count >= _capacity)
            {
                MakeRoom(now);
            }
            _bans[steamId] = new Ban(cachedUntil, ++_useCount);
        }
    }

    /// <summary>
    /// Whether the player is banned and the ban has not expired yet.
    /// </summary>
    public bool IsBanned(ulong steamId)
    {
        if (!IsEnabled || steamId == 0)
        {
            return false;
        }

        long now = Now();
        lock (_lock)
        {
            if (!_bans.TryGetValue(steamId, out Ban? ban))
            {
                return false;
            }
            if (ban.ExpiresAt <= now)
            {
                _bans.Remove(steamId);
                return false;
            }

            ban.LastUsed = ++_useCount;
            return true;
        }
    }

    private long Now() => _time.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>
    /// Frees a place for one more ban in a full cache, in a single pass: drops the expired bans, then the ban looked up
    /// least recently should none have expired.
    /// </summary>
    private void MakeRoom(long now)
    {
        ulong? leastRecentlyUsed = null;
        long leastRecentlyUsedAt = long.MaxValue;
        foreach ((ulong steamId, Ban ban) in _bans)
        {
            if (ban.ExpiresAt <= now)
            {
                // Removing while enumerating a Dictionary is allowed
                _bans.Remove(steamId);
            }
            else if (ban.LastUsed < leastRecentlyUsedAt)
            {
                leastRecentlyUsed = steamId;
                leastRecentlyUsedAt = ban.LastUsed;
            }
        }

        if (_bans.Count >= _capacity && leastRecentlyUsed is ulong evicted)
        {
            _bans.Remove(evicted);
        }
    }
}
