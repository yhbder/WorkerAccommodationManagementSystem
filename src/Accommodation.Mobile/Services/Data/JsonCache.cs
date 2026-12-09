using System.Text.Json;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// The CachedJson table as a key/value store: every successful list or detail response is written under its route
/// and read back only when the call fails or the device is offline. Shared by the maintenance and preventive stores.
/// </summary>
public sealed class JsonCache(LocalDb db)
{
    public async Task PutAsync<T>(string key, T value)
    {
        var c = await db.TryGetAsync();
        if (c is null) return;
        await c.InsertOrReplaceAsync(new CachedJson { Key = key, Json = JsonSerializer.Serialize(value, ApiJson.Options), AtUtc = DateTime.UtcNow });
    }

    public async Task<(T Value, DateTime AtUtc)?> GetAsync<T>(string key)
    {
        var c = await db.TryGetAsync();
        if (c is null) return null;
        var row = await c.FindAsync<CachedJson>(key);
        return row is null ? null : Parse<T>(row);
    }

    /// <summary>Rewrites every cached value under the prefix with <paramref name="update"/>; an unchanged value (null) is left alone.</summary>
    public async Task UpdateAllAsync<T>(string keyPrefix, Func<T, T?> update)
    {
        var c = await db.TryGetAsync();
        if (c is null) return;
        var rows = await c.Table<CachedJson>().Where(r => r.Key.StartsWith(keyPrefix)).ToListAsync();
        foreach (var row in rows)
        {
            var parsed = Parse<T>(row);
            if (parsed is null) continue;
            var changed = update(parsed.Value.Value);
            if (changed is null) continue;
            row.Json = JsonSerializer.Serialize(changed, ApiJson.Options);   // AtUtc kept: the data is still as old as the server's answer
            await c.UpdateAsync(row);
        }
    }

    private static (T Value, DateTime AtUtc)? Parse<T>(CachedJson row)
    {
        try
        {
            var value = JsonSerializer.Deserialize<T>(row.Json, ApiJson.Options);
            return value is null ? null : (value, row.AtUtc);
        }
        catch (JsonException) { return null; }
    }
}
