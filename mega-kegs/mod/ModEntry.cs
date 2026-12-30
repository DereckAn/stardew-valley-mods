using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.BigCraftables;
using StardewValley.GameData.Machines;
using StardewValley.GameData.Shops;
using StardewValley.Inventories;
using SObject = StardewValley.Object;

namespace MegaKegs;

/// <summary>A keg that does the work of several normal kegs.</summary>
/// <param name="Id">The unqualified item ID. Never change it, because saves refer to it.</param>
/// <param name="Size">How many normal kegs it works like.</param>
/// <param name="FarmingLevel">The level that unlocks the recipe.</param>
/// <param name="Ingredients">Pairs of item ID and count, in the recipe data's format.</param>
/// <param name="Price">What Robin charges.</param>
/// <param name="Wood">The darkest and lightest wood colors.</param>
/// <param name="Metal">The darkest and lightest metal colors.</param>
public record Keg(string Id, string Name, int Size, int FarmingLevel, string Ingredients, int Price, (Color Dark, Color Light) Wood, (Color Dark, Color Light) Metal)
{
    public string QualifiedId => "(BC)" + this.Id;
}

public class ModEntry : Mod
{
    private const string ModId = "DereckAn.MegaKegs";
    private const string NormalKeg = "(BC)12";
    private const string TextureName = "Mods/DereckAn.MegaKegs/Kegs";

    /// <summary>The kegs, in the same order as their sprites.</summary>
    public static readonly Keg[] Kegs =
    {
        // 335 iron bar, 336 gold bar, 337 iridium bar, 709 hardwood, 725 oak resin
        new("DereckAn.MegaKegs_Keg10", "Large Keg", 10, 9, $"{NormalKeg} 5 335 10 725 5", 10_000,
            Wood: (new(58, 28, 18), new(196, 124, 78)), Metal: (new(110, 124, 142), new(236, 244, 250))),
        new("DereckAn.MegaKegs_Keg100", "Giant Keg", 100, 10, "(BC)DereckAn.MegaKegs_Keg10 5 336 25 709 50", 100_000,
            Wood: (new(74, 12, 20), new(232, 96, 76)), Metal: (new(190, 122, 20), new(255, 236, 120))),
        new("DereckAn.MegaKegs_Keg999", "Mega Keg", 999, 10, "(BC)DereckAn.MegaKegs_Keg100 5 337 50 709 200", 1_000_000,
            Wood: (new(44, 22, 84), new(186, 136, 246)), Metal: (new(40, 160, 176), new(190, 255, 250)))
    };

    public override void Entry(IModHelper helper)
    {
        helper.Events.Content.AssetRequested += this.OnAssetRequested;

        // the game only teaches these on level up, so also cover players who already had the level
        helper.Events.GameLoop.DayStarted += (_, _) =>
        {
            foreach (Keg keg in Kegs.Where(keg => Game1.player.FarmingLevel >= keg.FarmingLevel))
                Game1.player.craftingRecipes.TryAdd(keg.Id, 0);
        };

        helper.Events.Multiplayer.PeerConnected += this.OnPeerConnected;

        Harmony harmony = new(ModId);
        harmony.Patch(AccessTools.Method(typeof(SObject), nameof(SObject.PlaceInMachine)), prefix: new(typeof(ModEntry), nameof(BeforeLoad)), postfix: new(typeof(ModEntry), nameof(AfterLoad)));
        harmony.Patch(AccessTools.Method(typeof(SObject), nameof(SObject.performRemoveAction)), prefix: new(typeof(ModEntry), nameof(BeforeRemove)));
    }

    /// <summary>Warn the host about players without this mod. They see the kegs as error items, and the game destroys those with their contents when hit. That happens in their game, so this mod can't stop it.</summary>
    private void OnPeerConnected(object? sender, PeerConnectedEventArgs e)
    {
        if (!Context.IsMainPlayer || e.Peer.IsSplitScreen || e.Peer.GetMod(ModId) != null)
            return;

        string name = Game1.GetPlayer(e.Peer.PlayerID)?.Name is { Length: > 0 } playerName ? playerName : "A player";
        string warning = $"{name} doesn't have Mega Kegs. If they hit one, it's destroyed with everything inside!";
        this.Monitor.Log(warning, LogLevel.Warn);

        HUDMessage message = HUDMessage.ForCornerTextbox(warning); // the game draws icons too big on long-lasting messages
        message.timeLeft = 15_000;
        Game1.addHUDMessage(message);
        Game1.playSound("cancel");
    }

    private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(TextureName))
            e.LoadFrom(this.DrawKegs, AssetLoadPriority.Medium);

        else if (e.NameWithoutLocale.IsEquivalentTo("Data/BigCraftables"))
        {
            e.Edit(asset =>
            {
                for (int i = 0; i < Kegs.Length; i++)
                {
                    asset.AsDictionary<string, BigCraftableData>().Data[Kegs[i].Id] = new BigCraftableData
                    {
                        Name = Kegs[i].Id,
                        DisplayName = Kegs[i].Name,
                        Description = $"Works like {Kegs[i].Size} kegs. Place up to {Kegs[i].Size} fruits or vegetables in here at once. They will turn into drinks.",
                        Price = 50, // same as a normal keg
                        Texture = TextureName,
                        SpriteIndex = i
                    };
                }
            });
        }

        // use the normal keg's own rules, after every other mod has changed them
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Machines"))
        {
            e.Edit(asset =>
            {
                IDictionary<string, MachineData> data = asset.AsDictionary<string, MachineData>().Data;
                if (data.TryGetValue(NormalKeg, out MachineData? normal))
                {
                    foreach (Keg keg in Kegs)
                        data[keg.QualifiedId] = normal;
                }
            }, (AssetEditPriority)int.MaxValue);
        }

        else if (e.NameWithoutLocale.IsEquivalentTo("Data/CraftingRecipes"))
        {
            e.Edit(asset =>
            {
                foreach (Keg keg in Kegs)
                    asset.AsDictionary<string, string>().Data[keg.Id] = $"{keg.Ingredients}/Home/{keg.Id}/true/Farming {keg.FarmingLevel}/";
            });
        }

        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Shops"))
        {
            e.Edit(asset =>
            {
                if (asset.AsDictionary<string, ShopData>().Data.TryGetValue(Game1.shop_carpenter, out ShopData? robin))
                    robin.Items.AddRange(Kegs.Select(keg => new ShopItemData { Id = keg.Id, ItemId = keg.QualifiedId, Price = keg.Price }));
            });
        }
    }

    /// <summary>Recolor the game's own keg sprite, so the mod doesn't need a copy of it.</summary>
    private Texture2D DrawKegs()
    {
        const int width = 16, height = 32;
        Texture2D sheet = this.Helper.GameContent.Load<Texture2D>("TileSheets/Craftables");
        Color[] pixels = new Color[width * height];
        sheet.GetData(0, SObject.getSourceRectForBigCraftable(sheet, 12), pixels, 0, pixels.Length);

        Texture2D result = new(Game1.graphics.GraphicsDevice, width * Kegs.Length, height);
        for (int i = 0; i < Kegs.Length; i++)
        {
            Color[] recolored = Array.ConvertAll(pixels, pixel =>
            {
                if (pixel.A < 255)
                    return pixel; // the shadow and background
                float brightness = pixel.R * 0.3f + pixel.G * 0.59f + pixel.B * 0.11f;
                return pixel.R > pixel.B + 20
                    ? Color.Lerp(Kegs[i].Wood.Dark, Kegs[i].Wood.Light, (brightness - 65) / 140)
                    : Color.Lerp(Kegs[i].Metal.Dark, Kegs[i].Metal.Light, (brightness - 45) / 75); // the metal is darker than the wood
            });
            result.SetData(0, new Rectangle(i * width, 0, width, height), recolored, 0, recolored.Length);
        }
        return result;
    }

    /****
    ** Patches
    ****/
    private static void BeforeLoad(Item? inputItem, out int __state) => __state = inputItem?.Stack ?? 0;

    /// <summary>The game just loaded one keg's worth of items. Load the rest of the stack, up to the keg's size.</summary>
    /// <remarks>Players and Automate both go through this method.</remarks>
    private static void AfterLoad(SObject __instance, MachineData machineData, Item inputItem, bool probe, Farmer who, bool __result, int __state)
    {
        if (!__result || probe || GetKeg(__instance) is not { } keg || __instance.heldObject.Value is not { } output)
            return;

        // The game lowers the stack by the amount used, or removes the item without changing its stack if everything was used.
        int left = inputItem.Stack < __state ? inputItem.Stack : 0;
        int used = __state - left;

        // by hand, only use the held stack. From a chest, use every stack of the same item and quality.
        IInventory items = SObject.autoLoadFrom ?? who.Items;
        Item[] stacks = SObject.autoLoadFrom != null
            ? items.Where(item => item != null && item.canStackWith(inputItem)).ToArray()
            : left > 0 ? new[] { inputItem } : Array.Empty<Item>();
        left = stacks.Sum(item => item.Stack);

        int more = new[] { keg.Size - 1, left / used, output.maximumStackSize() / output.Stack - 1 }.Min();
        foreach (var extra in machineData.AdditionalConsumedItems ?? new()) // none for normal kegs, but a mod could add some
            more = Math.Min(more, items.CountId(extra.ItemId) / extra.RequiredCount);

        if (more > 0)
        {
            output.Stack *= 1 + more;
            int toUse = more * used;
            foreach (Item stack in stacks.TakeWhile(_ => toUse > 0))
            {
                int count = Math.Min(toUse, stack.Stack);
                toUse -= count;
                SObject.ConsumeInventoryItem(who, stack, count);
            }
            foreach (var extra in machineData.AdditionalConsumedItems ?? new())
                items.ReduceId(extra.ItemId, more * extra.RequiredCount);
        }
        __instance.lastInputItem.Value.Stack = (1 + more) * used; // see BeforeRemove
    }

    /// <summary>Drop what's inside when a keg is picked up. A normal keg destroys an unfinished item, but here that could be a whole stack.</summary>
    private static void BeforeRemove(SObject __instance)
    {
        if (GetKeg(__instance) == null || __instance.heldObject.Value is not { } output || __instance.Location is not { } location)
            return;

        Item? contents = __instance.readyForHarvest.Value ? output : __instance.lastInputItem.Value;
        __instance.heldObject.Value = null;
        __instance.lastInputItem.Value = null;
        __instance.readyForHarvest.Value = false;
        if (contents != null && !location.debris.Any(p => ReferenceEquals(p.item, contents))) // the game drops a finished item itself when a tool is used
            location.debris.Add(new Debris(contents, __instance.TileLocation * 64 + new Vector2(32)));
    }

    private static Keg? GetKeg(SObject machine)
    {
        foreach (Keg keg in Kegs)
        {
            if (keg.QualifiedId == machine.QualifiedItemId)
                return keg;
        }
        return null;
    }
}
