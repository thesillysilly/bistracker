using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lumina.Excel.Sheets;

namespace BisTracker.Services;

/// <summary>One exchange: hand in <see cref="BaseItemId"/> (+ other costs) and receive <see cref="ResultItemId"/>.</summary>
public sealed record UpgradeRoute(
    uint ResultItemId,
    uint BaseItemId,
    IReadOnlyList<(uint ItemId, int Count)> OtherCosts,
    string ShopName);

/// <summary>
/// Builds a map of gear upgrade routes from the game's exchange data (SpecialShop):
/// every exchange that takes a piece of gear and gives back a piece of gear,
/// e.g. "Bygone Brass Choker of Slaying + Twine -> Augmented Bygone Brass Choker of Slaying".
/// This is client-language independent and covers every shop-based upgrade, not just "Augmented" names.
/// Built once on a background thread at plugin load.
/// </summary>
public sealed class UpgradeIndex
{
    private volatile Dictionary<uint, List<UpgradeRoute>>? routesByResult;
    private volatile Dictionary<uint, List<uint>>? resultsByBase;
    private readonly Dictionary<uint, HashSet<uint>> upgradesOfCache = new();
    private volatile bool failed;

    public bool IsReady => routesByResult != null;
    public bool Failed => failed;
    public int RouteCount { get; private set; }

    public void StartBuilding()
    {
        Task.Run(() =>
        {
            try
            {
                Build();
            }
            catch (Exception ex)
            {
                failed = true;
                Plugin.Log.Error(ex, "Building upgrade routes from SpecialShop failed; falling back to name matching.");
            }
        });
    }

    private void Build()
    {
        var equippable = new HashSet<uint>();
        foreach (var item in Plugin.DataManager.GetExcelSheet<Item>())
        {
            if (item.EquipSlotCategory.RowId != 0)
                equippable.Add(item.RowId);
        }

        var result = new Dictionary<uint, List<UpgradeRoute>>();
        var seen = new HashSet<(uint, uint)>();
        int count = 0;

        foreach (var shop in Plugin.DataManager.GetExcelSheet<SpecialShop>())
        {
            string shopName = shop.Name.ExtractText();

            foreach (var entry in shop.Item)
            {
                // What you hand in: split into gear (the thing being upgraded) and everything else (tokens etc.)
                var gearCosts = new List<uint>();
                var otherCosts = new List<(uint, int)>();
                foreach (var cost in entry.ItemCosts)
                {
                    uint costId = cost.ItemCost.RowId;
                    if (costId == 0)
                        continue;
                    if (equippable.Contains(costId))
                        gearCosts.Add(costId);
                    else if (costId < 100)
                        otherCosts.Add((0, (int)cost.CurrencyCost)); // gil / tomestone-style currency code, not a real item id
                    else
                        otherCosts.Add((costId, (int)cost.CurrencyCost));
                }

                if (gearCosts.Count == 0)
                    continue;

                foreach (var receive in entry.ReceiveItems)
                {
                    uint resultId = receive.Item.RowId;
                    if (resultId == 0 || !equippable.Contains(resultId))
                        continue;

                    foreach (var baseId in gearCosts)
                    {
                        if (baseId == resultId || !seen.Add((resultId, baseId)))
                            continue;

                        if (!result.TryGetValue(resultId, out var list))
                            result[resultId] = list = new List<UpgradeRoute>();
                        list.Add(new UpgradeRoute(resultId, baseId, otherCosts, shopName));
                        count++;
                    }
                }
            }
        }

        var forward = new Dictionary<uint, List<uint>>();
        foreach (var routes in result.Values)
        {
            foreach (var r in routes)
            {
                if (!forward.TryGetValue(r.BaseItemId, out var list))
                    forward[r.BaseItemId] = list = new List<uint>();
                list.Add(r.ResultItemId);
            }
        }

        RouteCount = count;
        resultsByBase = forward;
        routesByResult = result;
        Plugin.Log.Info($"BiS Tracker: indexed {count} gear upgrade routes from exchange shops.");
    }

    /// <summary>
    /// Every item this one can be upgraded into (directly or through up to 4 trades),
    /// e.g. Bygone Brass Brais -> { Augmented Bygone Brass Brais }. Empty if none / not built yet.
    /// Cached; call from the UI thread.
    /// </summary>
    public IReadOnlySet<uint> UpgradesOf(uint itemId)
    {
        itemId %= 500_000;
        var forward = resultsByBase;
        if (forward == null)
            return new HashSet<uint>();
        if (upgradesOfCache.TryGetValue(itemId, out var cached))
            return cached;

        var found = new HashSet<uint>();
        var frontier = new List<uint> { itemId };
        for (int depth = 0; depth < 4 && frontier.Count > 0; depth++)
        {
            var next = new List<uint>();
            foreach (var id in frontier)
            {
                if (!forward.TryGetValue(id, out var results))
                    continue;
                foreach (var r in results)
                {
                    if (r != itemId && found.Add(r))
                        next.Add(r);
                }
            }
            frontier = next;
        }

        upgradesOfCache[itemId] = found;
        return found;
    }

    /// <summary>Direct routes that produce this item (empty if none / not built yet).</summary>
    public IReadOnlyList<UpgradeRoute> RoutesTo(uint itemId)
    {
        var map = routesByResult;
        if (map == null)
            return Array.Empty<UpgradeRoute>();
        return map.TryGetValue(itemId % 500_000, out var list) ? list : Array.Empty<UpgradeRoute>();
    }

    /// <summary>
    /// Finds a chain of exchanges that turns an item you have into <paramref name="targetId"/>.
    /// Returned in the order you'd do them (first trade first). Null if no route from anything you own.
    /// </summary>
    public List<UpgradeRoute>? FindChainFromOwned(uint targetId, Func<uint, bool> have, int maxDepth = 4)
    {
        return Search(targetId % 500_000, have, maxDepth, new HashSet<uint>());

        List<UpgradeRoute>? Search(uint id, Func<uint, bool> haveIt, int depth, HashSet<uint> visited)
        {
            if (depth == 0 || !visited.Add(id))
                return null;

            var routes = RoutesTo(id);

            // Prefer a single trade from something you already have.
            foreach (var r in routes)
            {
                if (haveIt(r.BaseItemId))
                    return new List<UpgradeRoute> { r };
            }

            // Otherwise look further back (e.g. relic steps sold as exchanges).
            foreach (var r in routes)
            {
                var earlier = Search(r.BaseItemId, haveIt, depth - 1, visited);
                if (earlier != null)
                {
                    earlier.Add(r);
                    return earlier;
                }
            }

            return null;
        }
    }
}
