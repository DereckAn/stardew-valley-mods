using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Netcode;
using StardewModdingAPI;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace SmoothTractor;

/// <summary>Drops a few full stacks when the tractor works, instead of thousands of single items.</summary>
/// <remarks>The game moves, collects and sends every dropped item on its own, which freezes it when there are thousands.</remarks>
public class ModEntry : Mod
{
    /// <summary>The pictures of items that fly to the player, or null if they're turned off.</summary>
    private static FlyingItems? Flying;

    private const string TractorId = "Pathoschild.TractorMod";

    /// <summary>The most splashes and chips to show for one tractor action. They're only decoration, but each one is sent to the other players.</summary>
    private const int MaxDecoration = 40;

    private static readonly FieldInfo DebrisField = AccessTools.Field(typeof(GameLocation), nameof(GameLocation.debris));

    /// <summary>Where new drops are being caught, and the location's real list, or null if nothing is being caught.</summary>
    private static (GameLocation Location, NetCollection<Debris> Real)? Catching;

    private static readonly List<NetCollection<Debris>> Lists = new();

    /// <summary>What was caught since the last update.</summary>
    private static readonly List<(GameLocation Location, Debris Debris)> Caught = new();

    private static int Sprites;

    public override void Entry(IModHelper helper)
    {
        var harmony = new Harmony("DereckAn.SmoothTractor");
        try
        {
            HarmonyMethod Patch(string name) => new(typeof(ModEntry), name);
            harmony.Patch(AccessTools.Method("Pathoschild.Stardew.TractorMod.Framework.TractorManager:UpdateAttachmentEffects"), prefix: Patch(nameof(BeforeTractor)), finalizer: Patch(nameof(StopCatching)));
            harmony.Patch(AccessTools.Method(typeof(Tree), nameof(Tree.tickUpdate)), prefix: Patch(nameof(BeforeTree)), finalizer: Patch(nameof(StopCatching)));
            harmony.Patch(AccessTools.Method(typeof(Game1), nameof(Game1.createItemDebris)), prefix: Patch(nameof(BeforeItem)));
            harmony.Patch(AccessTools.Method("StardewValley.Multiplayer:broadcastSprites", new[] { typeof(GameLocation), typeof(TemporaryAnimatedSprite[]) }), prefix: Patch(nameof(BeforeSprites)));
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(harmony.Id);
            this.Monitor.Log($"This mod doesn't work with this version of the game or Tractor Mod. The tractor works like without this mod.\n{ex}", LogLevel.Error);
            return;
        }
        if (helper.ReadConfig<ModConfig>().FlyingItems)
        {
            Flying = new FlyingItems();
            helper.Events.GameLoop.UpdateTicked += (_, _) => Flying.Update();
            helper.Events.Display.RenderedWorld += (_, e) => Flying.Draw(e.SpriteBatch);
            helper.Events.Player.Warped += (_, e) =>
            {
                if (e.IsLocalPlayer)
                    Flying.Clear();
            };
        }
        helper.Events.GameLoop.UpdateTicked += (_, _) => DropCaught();
    }

    /****
    ** Catch what the tractor drops
    ****/
    private static void BeforeTractor(out bool __state)
    {
        Sprites = 0;
        __state = StartCatching(Game1.currentLocation);
    }

    /// <summary>Trees drop their wood when they land, which is after the tractor cut them.</summary>
    private static void BeforeTree(Tree __instance, out bool __state)
    {
        __state = __instance.falling.Value && __instance.Location == Game1.currentLocation && Game1.player.mount?.modData.ContainsKey(TractorId) == true && StartCatching(__instance.Location);
    }

    /// <summary>Send the location's new drops to a temporary list, which isn't synced with other players.</summary>
    private static bool StartCatching(GameLocation? location)
    {
        if (Catching != null || location == null)
            return false;
        Catching = (location, location.debris);
        CatchInNewList();
        return true;
    }

    /// <summary>Catch the next drops in a new list. The game's lists get slower with each item, so none gets long.</summary>
    private static void CatchInNewList()
    {
        var list = new NetCollection<Debris>();
        list.OnValueAdded += _ =>
        {
            if (list.Count == 64)
                CatchInNewList();
        };
        Lists.Add(list);
        DebrisField.SetValue(Catching!.Value.Location, list);
    }

    private static void StopCatching(bool __state)
    {
        if (!__state || Catching is not { } catching)
            return;
        DebrisField.SetValue(catching.Location, catching.Real);
        Catching = null;
        foreach (NetCollection<Debris> list in Lists)
        {
            Caught.AddRange(list.Select(p => (catching.Location, p)));
            list.Clear(); // so the drops can go in the real list
        }
        Lists.Clear();
    }

    /// <summary>Add an item to one that was just dropped. The rest is stacked later, but this saves the time to create each drop.</summary>
    private static bool BeforeItem(Item __0, Vector2 __1, ref Debris __result)
    {
        if (Catching == null || Lists.Count < 2 || __0 == null) // the first ones, so a small area looks like without the mod
            return true;
        foreach (Debris drop in Lists[0])
        {
            if (CanStack(drop) && drop.item is { } item && item.canStackWith(__0) && item.Stack + __0.Stack <= item.maximumStackSize())
            {
                item.Stack += __0.Stack;
                Flying?.Add(__0, __1);
                __result = drop;
                return false;
            }
        }
        return true;
    }

    /// <summary>Skip most of the splashes, except any that do something when they end.</summary>
    private static bool BeforeSprites(TemporaryAnimatedSprite[] __1) => Catching == null || __1.Any(p => p.endFunction != null) || (Sprites += __1.Length) <= MaxDecoration;

    /****
    ** Drop it as stacks
    ****/
    private static void DropCaught()
    {
        if (Caught.Count == 0)
            return;
        var groups = Caught.GroupBy(p => p.Location, p => p.Debris).ToArray();
        Caught.Clear();
        foreach (var group in groups)
        {
            var drops = Stack(group.ToList());
            Flying?.Launch();
            foreach (Debris drop in drops)
                group.Key.debris.Add(drop);
        }
    }

    /// <summary>Put equal items together, and leave out most of the decoration.</summary>
    public static List<Debris> Stack(List<Debris> drops)
    {
        if (drops.Count <= MaxDecoration)
            return drops; // a small area looks like without the mod

        var result = new List<Debris>();
        var piles = new List<Item>(); // the last pile of each kind, which may have room left
        int decoration = 0;
        foreach (Debris drop in drops)
        {
            if (IsDecoration(drop))
            {
                if (++decoration <= MaxDecoration)
                    result.Add(drop);
                continue;
            }
            if (!CanStack(drop))
            {
                result.Add(drop);
                continue;
            }

            // a drop without an item has one per chunk, and creates it when it's picked up
            Item item = drop.item ?? ItemRegistry.Create(drop.itemId.Value, drop.Chunks.Count, drop.itemQuality);
            Flying?.Add(item, drop.Chunks.Count > 0 ? drop.Chunks[0].position.Value : Game1.player.getStandingPosition());
            int index = piles.FindIndex(p => p.canStackWith(item));
            if (index >= 0)
            {
                Item pile = piles[index];
                int moved = Math.Min(item.Stack, pile.maximumStackSize() - pile.Stack);
                pile.Stack += moved;
                if (moved == item.Stack)
                    continue;
                item.Stack -= moved;
                piles[index] = item;
            }
            else
                piles.Add(item);

            // next to the tractor, because a drop at the edge of the map can fall off it, and this is a whole stack
            Vector2 position = Game1.player.getStandingPosition();
            result.Add(new Debris(item, position, position));
        }
        return result;
    }

    private static bool IsDecoration(Debris drop) => drop.item == null && string.IsNullOrEmpty(drop.itemId.Value) && drop.debrisType.Value switch
    {
        Debris.DebrisType.CHUNKS => drop.chunkType.Value != Debris.coinsDebris,
        Debris.DebrisType.SPRITECHUNKS or Debris.DebrisType.LETTERS or Debris.DebrisType.NUMBERS => true,
        _ => false
    };

    /// <summary>Whether the drop is a normal item. Artifacts and quest items do more when they're picked up, so they stay as they are.</summary>
    private static bool CanStack(Debris drop) =>
        drop.debrisType.Value is Debris.DebrisType.OBJECT or Debris.DebrisType.RESOURCE
        && !drop.isEssentialItem()
        && (drop.item != null ? drop.item.maximumStackSize() > 1 : !string.IsNullOrEmpty(drop.itemId.Value) && drop.itemId.Value != "(O)102" && drop.Chunks.Count > 0);
}

public class ModConfig
{
    /// <summary>Whether to show items flying to the player. They're only pictures.</summary>
    public bool FlyingItems { get; set; } = true;
}
