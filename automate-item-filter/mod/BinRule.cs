using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using StardewValley;
using StardewValley.Objects;
using SObject = StardewValley.Object;

namespace AutomateItemFilter;

/// <summary>One "sell this" rule on a mini shipping bin.</summary>
/// <param name="Item">The qualified item ID, like <c>(O)348</c> for any wine.</param>
/// <param name="Flavor">The unqualified ID of the ingredient, like <c>398</c> for grape wine. Null for any flavor.</param>
/// <param name="Category">The item category, like <c>-79</c> for fruit.</param>
/// <param name="MinQuality">The lowest quality to sell: 0 normal, 1 silver, 2 gold, 4 iridium.</param>
/// <param name="Keep">How many matching items to leave in the connected chests.</param>
public record BinRule(string? Item = null, string? Flavor = null, int? Category = null, int MinQuality = 0, int Keep = 0)
{
    /// <summary>The bin's mod data key. The game saves mod data with the farm and syncs it in co-op.</summary>
    public const string DataKey = "DereckAn.AutomateItemFilter/Rules";

    private static readonly JsonSerializerOptions JsonOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public bool Matches(Item item)
    {
        return
            (this.Item != null || this.Category != null) // an empty rule must never mean "sell everything"
            && item.Quality >= this.MinQuality
            && (this.Item == null || this.Item == item.QualifiedItemId)
            && (this.Category == null || this.Category == item.Category)
            && (this.Flavor == null || this.Flavor == (item as SObject)?.preservedParentSheetIndex.Value);
    }

    /// <summary>Read rules from mod data.</summary>
    /// <exception cref="JsonException">The data isn't valid.</exception>
    public static BinRule[] Parse(string? json)
    {
        return string.IsNullOrEmpty(json)
            ? Array.Empty<BinRule>()
            : (JsonSerializer.Deserialize<BinRule?[]>(json) ?? Array.Empty<BinRule?>()).OfType<BinRule>().ToArray();
    }

    /// <summary>Save rules on a bin.</summary>
    public static void Save(Chest bin, IReadOnlyCollection<BinRule> rules)
    {
        if (rules.Count == 0)
            bin.modData.Remove(DataKey);
        else
            bin.modData[DataKey] = JsonSerializer.Serialize(rules, JsonOptions);
    }
}
