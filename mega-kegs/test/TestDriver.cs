using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Internal;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.Tools;
using SObject = StardewValley.Object;

/// <summary>Uses kegs on the loaded farm, checks what goes in and comes out, then quits. See run.sh.</summary>
public class TestDriver : Mod
{
    // 268 starfruit, 348 wine, 433 coffee bean (a keg uses 5), 395 coffee
    private const string Keg = "(BC)12", Large = "(BC)DereckAn.MegaKegs_Keg10", Giant = "(BC)DereckAn.MegaKegs_Keg100", Mega = "(BC)DereckAn.MegaKegs_Keg999";
    private static readonly (string Id, int Size)[] Kegs = { (Large, 10), (Giant, 100), (Mega, 999) };

    private readonly string Mode = Environment.GetEnvironmentVariable("TEST_MODE") ?? "";
    private readonly Queue<(int Wait, Action Run)> Script = new();
    private int Wait = 60;
    private int Step;

    public override void Entry(IModHelper helper)
    {
        if (this.Mode == "")
            return; // never touch a farm unless run.sh started the game

        helper.Events.GameLoop.UpdateTicked += (_, _) =>
        {
            try
            {
                this.Tick();
            }
            catch (Exception ex)
            {
                this.Log($"FAIL {this.Mode}: {ex}");
                Environment.Exit(1);
            }
        };
    }

    private void Tick()
    {
        bool ready = this.Step == 0 ? Game1.activeClickableMenu is TitleMenu : Context.IsWorldReady;
        if (!ready || --this.Wait > 0)
            return;

        switch (this.Step++)
        {
            case 0:
                SaveGame.Load(Path.GetFileName(Directory.GetDirectories(Constants.SavesPath).Single()));
                Game1.exitActiveMenu();
                this.Wait = 30;
                break;

            case 1:
                Game1.options.pauseWhenOutOfFocus = false;
                switch (this.Mode)
                {
                    case "hand": this.TestSameAsKeg(); this.TestHand(); this.TestBuying(); break;
                    case "automate": this.TestAutomate(); break;
                    case "night": this.TestNight(); break;
                    case "nomod": this.Sleep(() => { }); break; // the mod isn't installed, so this checks that the game keeps the kegs
                    case "reload": this.CheckNight("after reload"); break;
                }
                this.Wait = 5;
                break;

            default:
                if (this.Script.TryDequeue(out var next))
                {
                    this.Wait = next.Wait;
                    next.Run();
                }
                else
                    this.Finish();
                break;
        }
    }

    /****
    ** Tests
    ****/
    /// <summary>Put every item in the game (including modded ones) in a normal keg and in each bigger one.</summary>
    private void TestSameAsKeg()
    {
        Farm farm = Game1.getFarm();
        Vector2 tile = FindClear(farm, 3, 3) + new Vector2(1, 1);
        Farmer player = Game1.player;
        int accepted = 0, wrong = 0;
        foreach (string id in Game1.objectData.Keys)
        {
            (string Output, int Count, int Left, bool Ok) Use(string keg)
            {
                SObject machine = Place(farm, tile, keg);
                Item input = ItemRegistry.Create("(O)" + id, 999);
                input.Stack = 999; // some items have a lower limit
                player.Items[0] = input;
                bool ok = machine.performObjectDropInAction(input, false, player);
                SObject? output = machine.heldObject.Value;
                var result = output == null ? ("nothing", 0) : ($"{output.QualifiedItemId} {output.DisplayName} {output.preservedParentSheetIndex.Value} q{output.Quality} {output.sellToStorePrice()}g {(output as ColoredObject)?.color.Value} {machine.MinutesUntilReady}min", output.Stack);
                farm.objects.Remove(tile);
                return (result.Item1, result.Item2, player.Items[0]?.Stack ?? 0, ok);
            }

            var normal = Use(Keg);
            int used = 999 - normal.Left;
            foreach (var (keg, size) in Kegs)
            {
                int times = normal.Ok ? new[] { size, 999 / used, 999 / normal.Count }.Min() : 1; // the output can't be more than one stack
                var expected = (normal.Output, normal.Count * times, normal.Left - used * (times - 1), normal.Ok);
                var actual = Use(keg);
                if (actual != expected && ++wrong <= 10)
                    this.Log($"FAIL same as keg: {id} in {keg}\n   expected: {expected}\n   actual:   {actual}");
            }
            accepted += normal.Ok ? 1 : 0;
        }
        player.Items[0] = null;
        this.Assert($"same product, price and time as a keg ({accepted} of {Game1.objectData.Count} items are accepted)", "0 wrong, some accepted True", $"{wrong} wrong, some accepted {accepted > 50}");
    }

    private void TestHand()
    {
        Farm farm = Game1.getFarm();
        Farmer player = Game1.player;
        Vector2 tile = FindClear(farm, 6, 6) + new Vector2(2, 2);
        Game1.currentLocation = player.currentLocation = farm;
        player.Position = (tile + new Vector2(0, 1)) * 64;
        player.CurrentToolIndex = 0;

        void Clear() { for (int i = 0; i < player.Items.Count; i++) player.Items[i] = null; farm.debris.Clear(); farm.objects.Remove(tile); }
        void Click() => farm.checkAction(new xTile.Dimensions.Location((int)tile.X, (int)tile.Y), Game1.viewport, player);
        void Hit() { Pickaxe tool = new() { lastUser = player }; tool.DoFunction(farm, (int)tile.X * 64 + 32, (int)tile.Y * 64 + 32, 1, player); }
        string Bag() => Describe(player.Items);
        string Ground() => Describe(farm.debris.Select(p => p.item));
        SObject Load(string keg, string item, int count)
        {
            Clear();
            SObject machine = Place(farm, tile, keg);
            player.Items[0] = ItemRegistry.Create(item, count);
            Click();
            return machine;
        }

        foreach (var (keg, size) in Kegs)
        {
            SObject machine = Load(keg, "(O)268", 999);
            this.Assert($"by hand: {size} of 999 starfruit", $"348:268*{size} | {(size < 999 ? $"268*{999 - size}" : "")}", $"{Describe(new[] { machine.heldObject.Value })} | {Bag()}");
            Click();
            this.Assert($"by hand: a busy {size} keg takes nothing more", $"348:268*{size} | {(size < 999 ? $"268*{999 - size}" : "")}", $"{Describe(new[] { machine.heldObject.Value })} | {Bag()}");
        }

        SObject giant = Load(Giant, "(O)268", 40);
        this.Assert("by hand: a smaller stack works", "348:268*40 | ", $"{Describe(new[] { giant.heldObject.Value })} | {Bag()}");
        giant = Load(Giant, "(O)433", 43);
        this.Assert("by hand: 43 coffee beans make 8 coffee", "395*8 | 433*3", $"{Describe(new[] { giant.heldObject.Value })} | {Bag()}");
        giant = Load(Giant, "(O)433", 4);
        this.Assert("by hand: 4 coffee beans aren't enough", " | 433*4", $"{Describe(new[] { giant.heldObject.Value })} | {Bag()}");
        giant = Load(Keg, "(O)268", 40);
        this.Assert("a normal keg still takes one", "348:268*1 | 268*39", $"{Describe(new[] { giant.heldObject.Value })} | {Bag()}");

        // collect
        giant = Load(Giant, "(O)268", 100);
        SObject wine = (SObject)giant.heldObject.Value.getOne();
        giant.minutesElapsed(giant.MinutesUntilReady);
        Click();
        this.Assert("collect: all at once, then it's empty", "348:268*100 | True", $"{Bag()} | {giant.heldObject.Value == null}");

        giant = Load(Giant, "(O)268", 100);
        giant.minutesElapsed(giant.MinutesUntilReady);
        for (int i = 0; i < player.Items.Count; i++)
            player.Items[i] = ItemRegistry.Create("(T)Axe");
        wine.Stack = 950;
        player.Items[5] = wine;
        Click();
        this.Assert("collect: nothing is lost if the bag is nearly full", "1050", (player.Items.Concat(new[] { giant.heldObject.Value }).Where(p => p?.QualifiedItemId == "(O)348").Sum(p => p!.Stack)).ToString());

        // pick up
        Load(Giant, "(O)268", 100);
        Hit();
        this.Assert("pick up while working: the fruit comes back", "268*100 DereckAn.MegaKegs_Keg100*1 | False", $"{Ground()} | {farm.objects.ContainsKey(tile)}");
        giant = Load(Giant, "(O)268", 100);
        giant.minutesElapsed(giant.MinutesUntilReady);
        Hit();
        if (farm.objects.ContainsKey(tile)) // the first hit may only drop the drinks
            Hit();
        this.Assert("pick up when ready: the wine comes out once", "348:268*100 DereckAn.MegaKegs_Keg100*1 | False", $"{Ground()} | {farm.objects.ContainsKey(tile)}");
        foreach (bool ready in new[] { false, true })
        {
            giant = Load(Giant, "(O)268", 100);
            if (ready)
                giant.minutesElapsed(giant.MinutesUntilReady);
            farm.explode(tile, 3, player);
            this.Assert($"bomb: the contents survive (ready: {ready})", ready ? "348:268*100" : "268*100", farm.objects.ContainsKey(tile) ? "still placed" : Ground().Replace(" DereckAn.MegaKegs_Keg100*1", ""));
        }
        Clear();

        // look
        for (int i = 0; i < 4; i++)
        {
            Vector2 spot = tile + new Vector2(i - 2, 0);
            farm.objects.Remove(spot);
            Place(farm, spot, i == 0 ? Keg : Kegs[i - 1].Id);
        }
        this.Screenshot(farm, tile);
    }

    private void TestBuying()
    {
        Farmer player = Game1.player;
        var stock = ShopBuilder.GetShopStock("Carpenter").ToDictionary(p => p.Key.QualifiedItemId, p => p.Value.Price);
        this.Assert("Robin sells them", "10000 100000 1000000", string.Join(" ", Kegs.Select(p => stock.GetValueOrDefault(p.Id))));

        this.Assert("recipes match the farming level", string.Join(" ", new[] { 9, 10, 10 }.Select(p => player.FarmingLevel >= p)), string.Join(" ", Kegs.Select(p => player.craftingRecipes.ContainsKey(p.Id[4..]))));
        string[] costs = { "12*5 335*10 725*5", "336*25 709*50 DereckAn.MegaKegs_Keg10*5", "337*50 709*200 DereckAn.MegaKegs_Keg100*5" };
        string[][] ingredients = { new[] { Keg, "(O)335", "(O)725" }, new[] { Large, "(O)336", "(O)709" }, new[] { Giant, "(O)337", "(O)709" } };
        for (int i = 0; i < Kegs.Length; i++)
        {
            CraftingRecipe recipe = new(Kegs[i].Id[4..]);
            bool without = recipe.doesFarmerHaveIngredientsInInventory();
            for (int j = 0; j < player.Items.Count; j++)
                player.Items[j] = j < 3 ? ItemRegistry.Create(ingredients[i][j], 300) : null;
            bool with = recipe.doesFarmerHaveIngredientsInInventory();
            recipe.consumeIngredients(null);
            string cost = Describe(player.Items.Take(3).Where(p => p != null).Select(p => { Item used = p.getOne(); used.Stack = 300 - p.Stack; return used; }));
            this.Assert($"craft: {recipe.DisplayName}", $"False True {Kegs[i].Id} {costs[i]}", $"{without} {with} {recipe.createItem().QualifiedItemId} {cost}");
            for (int j = 0; j < player.Items.Count; j++)
                player.Items[j] = null;
        }
    }

    /// <summary>One chest connected to a normal keg and all three bigger ones.</summary>
    private void TestAutomate()
    {
        Farm farm = Game1.getFarm();
        Vector2 tile = FindClear(farm, 7, 3) + new Vector2(1, 1);
        Chest chest = new(true, tile);
        foreach (int quality in new[] { 0, 0, 0, 1 })
            chest.GetItemsForPlayer().Add(ItemRegistry.Create("(O)268", 600, quality));
        farm.objects.Add(tile, chest);
        SObject[] kegs = new[] { Keg, Large, Giant, Mega }.Select((id, i) => Place(farm, tile + new Vector2(i + 1, 0), id)).ToArray();

        this.Script.Enqueue((200, () => { }));
        this.Script.Enqueue((1, () =>
        {
            this.Assert("automate: fills each keg from the chest", "1 10 100 999 | 268*1290", $"{string.Join(" ", kegs.Select(p => p.heldObject.Value?.Stack ?? 0))} | {Describe(chest.GetItemsForPlayer())}");
            chest.GetItemsForPlayer().Clear();
            foreach (SObject keg in kegs)
                keg.minutesElapsed(keg.MinutesUntilReady);
        }));
        this.Script.Enqueue((200, () => { }));
        this.Script.Enqueue((1, () => this.Assert("automate: collects everything", "348:268*1110 | 0", $"{Describe(chest.GetItemsForPlayer())} | {kegs.Count(p => p.heldObject.Value != null)}")));
    }

    /// <summary>Save busy, finished and empty kegs by sleeping, like a player does.</summary>
    private void TestNight()
    {
        Farm farm = Game1.getFarm();
        Vector2 tile = FindClear(farm, 5, 3) + new Vector2(1, 1);
        for (int i = 0; i < Kegs.Length; i++)
        {
            SObject keg = Place(farm, tile + new Vector2(i, 0), Kegs[i].Id);
            keg.modData["test"] = i.ToString();
            if (i > 0)
                keg.performObjectDropInAction(Game1.player.Items[0] = ItemRegistry.Create("(O)268", 999), false, Game1.player);
            if (i == 1)
                keg.minutesElapsed(keg.MinutesUntilReady);
        }
        this.Helper.Events.GameLoop.Saved += (_, _) => Game1.player.farmingLevel.Value = 10; // not saved, or the game waits for clicks on its level up menu
        this.Sleep(() =>
        {
            this.CheckNight("after sleeping");
            this.Assert("a level 10 farmer knows every recipe", "True", Kegs.All(p => Game1.player.craftingRecipes.ContainsKey(p.Id[4..])).ToString());
        });
    }

    private void CheckNight(string when)
    {
        var kegs = Game1.getFarm().objects.Values.Where(p => p.modData.ContainsKey("test")).OrderBy(p => p.modData["test"]).ToArray();
        this.Assert($"{when}: contents are kept", $"{Large} , {Giant} 348:268*100 True, {Mega} 348:268*999 False",
            string.Join(", ", kegs.Select(p => $"{p.QualifiedItemId} {(p.heldObject.Value is { } held ? $"{Describe(new[] { held })} {p.readyForHarvest.Value}" : "")}")));
        this.Assert($"{when}: the fruit inside is still known", "268*999", Describe(new[] { kegs[2].lastInputItem.Value }));
    }

    private void Sleep(Action check)
    {
        this.Helper.Events.GameLoop.UpdateTicked += (_, _) =>
        {
            if (Game1.activeClickableMenu is ShippingMenu menu)
                menu.receiveLeftClick(menu.okButton.bounds.Center.X, menu.okButton.bounds.Center.Y);
        };
        this.Helper.Events.GameLoop.DayStarted += (_, _) =>
        {
            check();
            this.Finish();
        };
        this.Script.Enqueue((int.MaxValue, () => Game1.NewDay(0)));
    }

    /****
    ** Helpers
    ****/
    private void Log(string text) => this.Monitor.Log(text, LogLevel.Info);

    private void Assert(string name, string expected, string actual)
    {
        this.Log(expected == actual ? $"PASS {name}" : $"FAIL {name}\n   expected: {expected}\n   actual:   {actual}");
    }

    private void Finish()
    {
        this.Log($"DONE {this.Mode}");
        Environment.Exit(0);
    }

    private static SObject Place(GameLocation location, Vector2 tile, string id)
    {
        ((SObject)ItemRegistry.Create(id)).placementAction(location, (int)tile.X * 64, (int)tile.Y * 64, Game1.player);
        return location.objects[tile];
    }

    private void Screenshot(GameLocation location, Vector2 tile)
    {
        GraphicsDevice device = Game1.graphics.GraphicsDevice;
        using RenderTarget2D target = new(device, 448, 256);
        using SpriteBatch batch = new(device);
        var viewport = Game1.viewport;
        Game1.viewport = new xTile.Dimensions.Rectangle((int)tile.X * 64 - 192, (int)tile.Y * 64 - 128, 448, 256);
        device.SetRenderTarget(target);
        device.Clear(new Color(116, 170, 80));
        batch.Begin(SpriteSortMode.FrontToBack, BlendState.AlphaBlend, SamplerState.PointClamp);
        foreach (var (spot, obj) in location.objects.Pairs)
        {
            if (Vector2.Distance(spot, tile) < 4)
                obj.draw(batch, (int)spot.X, (int)spot.Y);
        }
        batch.End();
        device.SetRenderTarget(null);
        Game1.viewport = viewport;
        using FileStream file = File.Create(Path.Combine(Path.GetDirectoryName(Constants.SavesPath)!, "kegs.png"));
        target.SaveAsPng(file, target.Width, target.Height);
    }

    private static Vector2 FindClear(GameLocation location, int width, int height)
    {
        HashSet<Vector2> used = location.objects.Keys.Concat(location.terrainFeatures.Keys).Concat(location.largeTerrainFeatures.Select(p => p.Tile)).ToHashSet();
        for (int y = 1; y < location.map.Layers[0].LayerHeight - height; y++)
        {
            for (int x = 1; x < location.map.Layers[0].LayerWidth - width; x++)
            {
                var area = Enumerable.Range(0, width * height).Select(i => new Vector2(x + i % width, y + i / width));
                if (area.All(p => !used.Contains(p) && location.getBuildingAt(p) == null))
                    return new Vector2(x, y);
            }
        }
        throw new Exception($"no clear {width}x{height} area in {location.Name}");
    }

    /// <summary>Combine items as <c>id[:flavor]*count</c>, sorted.</summary>
    private static string Describe(IEnumerable<Item?> items)
    {
        return string.Join(" ", items
            .OfType<Item>()
            .GroupBy(p => p.ItemId + ((p as SObject)?.preservedParentSheetIndex.Value is { } flavor ? $":{flavor}" : ""))
            .Select(p => $"{p.Key}*{p.Sum(item => item.Stack)}")
            .OrderBy(p => p, StringComparer.Ordinal));
    }
}
