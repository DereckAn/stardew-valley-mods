using System;
using System.Linq;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Pathoschild.Stardew.Automate;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Inventories;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using SObject = StardewValley.Object;

namespace AutomateItemFilter;

/// <summary>Adds a <see cref="FilteredBinMachine"/> on each tile with a mini shipping bin.</summary>
/// <remarks>Automate's own bin always wins the per-object lookups, so this uses the per-tile one, and <see cref="ModEntry"/> turns off Automate's bin.</remarks>
public class FilteredBinFactory : IAutomationFactory
{
    private readonly IMonitor Monitor;

    public FilteredBinFactory(IMonitor monitor) => this.Monitor = monitor;

    public IAutomatable? GetFor(SObject obj, GameLocation location, in Vector2 tile) => null;
    public IAutomatable? GetFor(TerrainFeature feature, GameLocation location, in Vector2 tile) => null;
    public IAutomatable? GetFor(Building building, GameLocation location, in Vector2 tile) => null;

    /// <remarks>Called for every map tile when Automate rescans a location, so keep it to one lookup.</remarks>
    public IAutomatable? GetForTile(GameLocation location, in Vector2 tile)
    {
        return location.objects.TryGetValue(tile, out SObject obj) && obj is Chest { SpecialChestType: Chest.SpecialChestTypes.MiniShippingBin } bin
            ? new FilteredBinMachine(bin, location, tile, this.Monitor)
            : null;
    }
}

/// <summary>A mini shipping bin which only takes items that match its rules. Anything else stays in the connected chests.</summary>
public class FilteredBinMachine : IMachine
{
    public const string TypeId = "DereckAn.AutomateItemFilter/MiniShippingBin";

    private readonly Chest Bin;
    private readonly IMonitor Monitor;

    /// <summary>The raw data that <see cref="Rules"/> was read from, to notice when a player edits it.</summary>
    private string? RulesData;
    private BinRule[] Rules = Array.Empty<BinRule>();

    public string MachineTypeID => TypeId;
    public GameLocation Location { get; }
    public Rectangle TileArea { get; }

    public FilteredBinMachine(Chest bin, GameLocation location, Vector2 tile, IMonitor monitor)
    {
        this.Bin = bin;
        this.Monitor = monitor;
        this.Location = location;
        this.TileArea = new Rectangle((int)tile.X, (int)tile.Y, 1, 1);
    }

    public MachineState GetState()
    {
        this.UpdateRules();
        return this.Rules.Length == 0 || this.Bin.GetMutex().IsLocked() // locked while a player has it open
            ? MachineState.Disabled
            : MachineState.Empty;
    }

    public ITrackedStack? GetOutput() => null;

    /// <returns>Always true. If this returned false, Automate would skip the group's other bins, which may have different rules.</returns>
    public bool SetInput(IStorage input)
    {
        BinRule[] rules = this.Rules;

        // how many items each rule can sell
        int[] canSell = Array.ConvertAll(rules, rule => -Math.Max(0, rule.Keep));
        foreach (IContainer container in input.OutputContainers)
        {
            foreach (Item? item in container.Inventory)
            {
                for (int i = 0; item != null && i < rules.Length; i++)
                {
                    if (rules[i].Matches(item))
                        canSell[i] += item.Stack;
                }
            }
        }
        if (canSell.All(count => count <= 0))
            return true;

        // sell
        foreach (IContainer container in input.OutputContainers)
        {
            foreach (Item? item in container.Inventory.ToArray())
            {
                if (item == null || !item.canBeShipped())
                    continue;

                // if several rules match, respect each one's "keep"
                int count = 0;
                bool matched = false;
                for (int i = 0; i < rules.Length; i++)
                {
                    if (rules[i].Matches(item))
                    {
                        count = Math.Min(matched ? count : item.Stack, canSell[i]);
                        matched = true;
                    }
                }
                if (count <= 0)
                    continue;

                int sold = this.Sell(container, item, count);
                for (int i = 0; i < rules.Length; i++)
                {
                    if (rules[i].Matches(item))
                        canSell[i] -= sold;
                }
            }
        }

        return true;
    }

    /// <summary>Move part of a stack into the bin.</summary>
    /// <returns>The number moved, which is less than <paramref name="count"/> if the bin is full.</returns>
    private int Sell(IContainer container, Item item, int count)
    {
        // a full bin would otherwise make every matching stack get cloned each cycle
        IInventory inBin = this.Bin.GetItemsForPlayer();
        if (inBin.CountItemStacks() >= this.Bin.GetActualCapacity() && !inBin.Any(other => other != null && other.Stack < other.maximumStackSize() && other.canStackWith(item)))
            return 0;

        ITrackedStack? stack = container.Get(other => ReferenceEquals(other, item), 1);
        if (stack == null)
            return 0;

        Item toSell = item.getOne();
        toSell.Stack = count;
        int sold = count - (this.Bin.addItem(toSell)?.Stack ?? 0);
        stack.Reduce(sold);
        return sold;
    }

    private void UpdateRules()
    {
        this.Bin.modData.TryGetValue(BinRule.DataKey, out string? data);
        if (data == this.RulesData)
            return;

        this.RulesData = data;
        try
        {
            this.Rules = BinRule.Parse(data);
        }
        catch (JsonException ex)
        {
            this.Rules = Array.Empty<BinRule>();
            this.Monitor.Log($"Can't read the rules of the mini shipping bin at {this.Location.NameOrUniqueName} ({this.TileArea.X}, {this.TileArea.Y}), so it won't sell anything: {ex.Message}", LogLevel.Warn);
        }
    }
}
