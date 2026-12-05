using System.Collections.Concurrent;

namespace PenguinPlank.Application.ShopifySync;

/// <summary>Serializes local Shopify stock reconciliation per connection in this process.</summary>
public static class ShopifySyncGate
{
    private static readonly ConcurrentDictionary<Guid, byte> s_running = new();

    public static bool TryEnter(Guid connectionId) => s_running.TryAdd(connectionId, 0);

    public static void Exit(Guid connectionId) => s_running.TryRemove(connectionId, out _);
}
