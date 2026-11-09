using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace MySystem.Service.Cache;

public class RedisCacheService : ICacheService
{
    private readonly IDistributedCache _cache;
    private readonly ILogger<RedisCacheService> _logger;
    // The application registers DistributedMemoryCache. Track keys because
    // IDistributedCache cannot enumerate them for prefix invalidation.
    private readonly Dictionary<string, DateTimeOffset> _keys = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public RedisCacheService(IDistributedCache cache, ILogger<RedisCacheService> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            var cachedData = await _cache.GetStringAsync(key, cancellationToken);
            if (string.IsNullOrEmpty(cachedData))
            {
                return default;
            }
            return JsonSerializer.Deserialize<T>(cachedData);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis GET failed for key: {Key}. Fallback to database.", key);
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T value, TimeSpan? absoluteExpireTime = null, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            var lifetime = absoluteExpireTime ?? TimeSpan.FromMinutes(10);
            var options = new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = lifetime
            };

            var serializedData = JsonSerializer.Serialize(value);
            await _cache.SetStringAsync(key, serializedData, options, cancellationToken);
            var now = DateTimeOffset.UtcNow;
            foreach (var expiredKey in _keys.Where(entry => entry.Value <= now).Select(entry => entry.Key).ToArray())
                _keys.Remove(expiredKey);
            _keys[key] = now.Add(lifetime);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis SET failed for key: {Key}.", key);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await _cache.RemoveAsync(key, cancellationToken);
            _keys.Remove(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Redis REMOVE failed for key: {Key}.", key);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task RemoveByPrefixAsync(string prefixKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefixKey);
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            var matchingKeys = _keys.Keys.Where(key => key.StartsWith(prefixKey, StringComparison.Ordinal)).ToArray();
            foreach (var key in matchingKeys)
            {
                await _cache.RemoveAsync(key, cancellationToken);
                _keys.Remove(key);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cache prefix invalidation failed for prefix: {Prefix}.", prefixKey);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
