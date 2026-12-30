using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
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

    /// <summary>What the script is waiting for, if anything.</summary>
    private (string What, Func<bool> Ready)? WaitingFor;
    private int WaitedTicks;

    public override void Entry(IModHelper helper)
    {
        if (this.Mode == "")
            return; // never touch a farm unless run.sh started the game

        // don't pause when another test's window is in front, also after the game resets its options
        new Harmony("DereckAn.MegaKegs.Tests").Patch(AccessTools.Method(typeof(Options), nameof(Options.setToDefaults)), postfix: new HarmonyMethod(typeof(TestDriver), nameof(DontPause)));
        helper.Events.GameLoop.GameLaunched += (_, _) => DontPause(Game1.options);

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

    private static void DontPause(Options __instance) => __instance.pauseWhenOutOfFocus = false;

    private void Tick()
    {
        if (this.WaitingFor is { } wait)
        {
            if (!wait.Ready())
            {
                if (++this.WaitedTicks > 60 * 40)
                    throw new TimeoutException($"still waiting for: {wait.What}");
                return;
            }
            this.WaitingFor = null;
        }

        bool ready = this.Step == 0 ? Game1.activeClickableMenu is TitleMenu : Context.IsWorldReady;
        if (!ready || --this.Wait > 0)
            return;

        switch (this.Step++)
        {
            case 0 when this.Mode.StartsWith("guest"):
                if (!Join())
                {
                    this.Step = 0; // try again
                    this.Wait = 10;
                }
                break;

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
                    case "host": this.TestHost(); break;
                    case "guest": this.TestGuest(); break;
                    case "host-warned": this.TestWarning(); break;
                    case "guest-without-mod": this.WaitForFlag("host is done"); break;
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
    ** Co-op: two games on this computer, which tell each other when they're done with a step
    ****/
    private static string FlagPath(string name) => Path.Combine(Environment.GetEnvironmentVariable("COOP_DIR")!, name);
    private void Do(int wait, Action run) => this.Script.Enqueue((wait, run));
    private void Tell(string name) => this.Do(1, () => File.WriteAllText(FlagPath(name), ""));
    private void WaitForFlag(string name) => this.WaitFor(name, () => File.Exists(FlagPath(name)));
    private void WaitFor(string what, Func<bool> ready) => this.Do(1, () =>
    {
        this.WaitingFor = (what, ready);
        this.WaitedTicks = 0;
    });

    /// <summary>Join the other game like a player does from the co-op menu.</summary>
    /// <returns>Whether the player picked a character.</returns>
    private static bool Join()
    {
        if (!File.Exists(FlagPath("farm is ready")))
            return false;
        if (TitleMenu.subMenu is not FarmhandMenu menu)
        {
            // through the game's own method, where SMAPI adds its part of the connection
            object client = AccessTools.Method("StardewValley.Multiplayer:InitClient").Invoke(AccessTools.Field(typeof(Game1), "multiplayer").GetValue(null), new object[] { new StardewValley.Network.LidgrenClient("127.0.0.1") })!;
            TitleMenu.subMenu = new FarmhandMenu((StardewValley.Network.Client)client);
            return false;
        }
        var slots = (System.Collections.IList)AccessTools.Property(typeof(LoadGameMenu), "MenuSlots").GetValue(menu)!;
        if (slots.Count == 0)
            return false;
        ((LoadGameMenu.MenuSlot)slots[0]!).Activate();
        return true;
    }

    private static SObject? FindKeg(string name) => Game1.getFarm().objects.Values.FirstOrDefault(p => p.modData.TryGetValue("test", out string value) && value == name);
    private static string Contents(string name) => FindKeg(name) is { } keg ? $"{Describe(new[] { keg.heldObject.Value })} {(keg.heldObject.Value == null ? "empty" : keg.readyForHarvest.Value ? "ready" : "busy")}" : "gone";
    private static void Finish(string name) => FindKeg(name)!.minutesElapsed(FindKeg(name)!.MinutesUntilReady);

    /// <summary>Everything this player can see that isn't in a keg.</summary>
    private static string Loose() => Describe(Game1.player.Items.Concat(Game1.getFarm().debris.Select(p => p.item)).Where(p => p is not Tool));
    private static void Clear()
    {
        for (int i = 0; i < Game1.player.Items.Count; i++)
            Game1.player.Items[i] = null;
    }
    private static void Click(string name) => Game1.getFarm().checkAction(new xTile.Dimensions.Location((int)FindKeg(name)!.TileLocation.X, (int)FindKeg(name)!.TileLocation.Y), Game1.viewport, Game1.player);
    private static void Hit(string name)
    {
        Vector2 tile = FindKeg(name)!.TileLocation;
        new Pickaxe { lastUser = Game1.player }.DoFunction(Game1.getFarm(), (int)tile.X * 64 + 32, (int)tile.Y * 64 + 32, 1, Game1.player);
    }

    /// <summary>Build a cabin for a friend named "Friend".</summary>
    private static Farmer AddFriend(Farm farm)
    {
        farm.buildStructure("Cabin", FindClear(farm, 7, 7) + new Vector2(1, 2), Game1.player, out var building, magicalConstruction: true, skipSafetyChecks: true);
        var cabin = (StardewValley.Locations.Cabin)building.GetIndoors();
        if (!cabin.HasOwner)
            cabin.CreateFarmhand();
        cabin.owner.Name = "Friend";
        cabin.owner.isCustomized.Value = true;
        return cabin.owner;
    }

    private static void StartHosting()
    {
        Game1.multiplayerMode = 2; // hosting
        AccessTools.Method("StardewValley.Multiplayer:StartLocalMultiplayerServer").Invoke(AccessTools.Field(typeof(Game1), "multiplayer").GetValue(null), null); // no Steam lobby
    }

    private static string Warnings() => string.Join(", ", Game1.hudMessages.Select(p => string.Join(" ", p.message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).Where(p => p.Contains("Mega Kegs")));

    /// <summary>Host a friend who doesn't have the mod.</summary>
    private void TestWarning()
    {
        AddFriend(Game1.getFarm());
        this.Do(60, StartHosting);
        this.Tell("farm is ready");
        this.WaitFor("the friend", () => Game1.getOnlineFarmers().Count > 1);
        this.Do(120, () => { });
        this.Do(1, () =>
        {
            this.Assert("co-op: warns the host about a friend without the mod", "Friend doesn't have Mega Kegs. If they hit one, it's destroyed with everything inside!", Warnings());
            this.ScreenshotHud();
        });
        this.Tell("host is done");
        this.Do(60, () => { });
    }

    private void TestHost()
    {
        Farm farm = Game1.getFarm();
        Farmer friend = AddFriend(farm);
        friend.farmingLevel.Value = 10;
        friend.newLevels.Clear();

        // far enough from the host that dropped items only go to the friend
        Vector2 tile = FindClear(farm, 16, 5) + new Vector2(1, 2);
        string[] names = { "friend loads", "host loads", "friend empties", "friend takes finished" };
        for (int i = 0; i < names.Length; i++)
            Place(farm, tile + new Vector2(i, 0), i == 1 ? Mega : Giant).modData["test"] = names[i];
        Game1.warpFarmer("Farm", (int)tile.X + 13, (int)tile.Y, Game1.down);

        this.Do(120, () =>
        {
            StartHosting();
            foreach (var (name, count) in new[] { ("host loads", 999), ("friend empties", 100), ("friend takes finished", 100) })
            {
                Game1.player.Items[0] = ItemRegistry.Create("(O)268", count);
                Game1.player.CurrentToolIndex = 0;
                Click(name);
            }
            Finish("friend takes finished");
        });
        this.Tell("farm is ready");

        this.WaitForFlag("friend loaded a keg");
        this.Do(60, () => { });
        this.Do(1, () =>
        {
            this.Assert("co-op: no warning about a friend with the mod", "", Warnings());
            this.Assert("co-op: the host sees what the friend loaded", "348:268*100 busy", Contents("friend loads"));
            this.Assert("co-op: the host sees the fruit inside too", "268*100", Describe(new[] { FindKeg("friend loads")!.lastInputItem.Value }));
            Finish("friend loads");
        });
        this.Tell("host finished the keg");

        this.WaitForFlag("friend is done");
        this.Do(60, () => { });
        this.Do(1, () =>
        {
            this.Assert("co-op: the friend's changes reach the host", "empty, gone, gone, gone", string.Join(", ", names.Select(p => Contents(p).Trim())));
            this.Assert("co-op: the friend took everything once", "268*1099 348:268*200", Describe(Game1.getOnlineFarmers().Where(p => !p.IsMainPlayer).SelectMany(p => p.Items).Concat(farm.debris.Select(p => p.item)).Where(p => p is SObject { bigCraftable.Value: false })));
        });
        this.Tell("host is done");
        this.Do(60, () => { });
    }

    private void TestGuest()
    {
        Farmer player = Game1.player;
        Vector2 tile = FindKeg("friend loads")!.TileLocation;
        Clear();
        Game1.warpFarmer("Farm", (int)tile.X + 1, (int)tile.Y + 1, Game1.up);
        this.WaitFor("the farm", () => Game1.currentLocation is Farm && Context.IsPlayerFree);
        this.Do(60, () => { });
        this.Do(1, () =>
        {
            this.Assert("co-op: joined as a farmhand", "False True", $"{Context.IsMainPlayer} {Context.IsMultiplayer}");
            this.Assert("co-op: a level 10 farmhand knows every recipe", "True", Kegs.All(p => player.craftingRecipes.ContainsKey(p.Id[4..])).ToString());
            this.Assert("co-op: the friend sees what the host loaded", " empty, 348:268*999 busy, 348:268*100 busy, 348:268*100 ready", string.Join(", ", new[] { "friend loads", "host loads", "friend empties", "friend takes finished" }.Select(Contents)));

            player.CurrentToolIndex = 0;
            player.Items[0] = ItemRegistry.Create("(O)268", 150);
            Click("friend loads");
            this.Assert("co-op: the friend loads 100 of 150", "348:268*100 busy | 268*50", $"{Contents("friend loads")} | {Loose()}");
            Clear();
        });
        this.Tell("friend loaded a keg");

        this.WaitForFlag("host finished the keg");
        this.WaitFor("the finished keg", () => FindKeg("friend loads")!.readyForHarvest.Value);
        this.Do(1, () =>
        {
            Click("friend loads");
            this.Assert("co-op: the friend collects it", " empty | 348:268*100", $"{Contents("friend loads")} | {Loose()}");
            Hit("host loads");
        });
        this.Do(120, () => { });
        this.Do(1, () => this.Assert("co-op: the friend picks up the host's busy keg and gets the fruit", "gone | 268*999 348:268*100 DereckAn.MegaKegs_Keg999*1", $"{Contents("host loads")} | {Loose()}"));
        this.Do(1, () => Hit("friend empties"));
        this.Do(120, () => { });
        this.Do(1, () =>
        {
            Hit("friend takes finished");
            if (FindKeg("friend takes finished") != null) // the first hit may only drop the drinks
                Hit("friend takes finished");
        });
        this.Do(120, () => { });
        this.Do(1, () => this.Assert("co-op: nothing is lost or doubled", "268*1099 348:268*200 DereckAn.MegaKegs_Keg100*2 DereckAn.MegaKegs_Keg999*1", Loose()));
        this.Tell("friend is done");
        this.WaitForFlag("host is done");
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

    private void ScreenshotHud()
    {
        GraphicsDevice device = Game1.graphics.GraphicsDevice;
        using RenderTarget2D target = new(device, Game1.uiViewport.Width, Game1.uiViewport.Height);
        using SpriteBatch batch = new(device);
        device.SetRenderTarget(target);
        device.Clear(new Color(116, 170, 80));
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        int height = 0;
        for (int i = 0; i < Game1.hudMessages.Count; i++)
            Game1.hudMessages[i].draw(batch, i, ref height);
        batch.End();
        device.SetRenderTarget(null);
        using FileStream file = File.Create(Path.Combine(Path.GetDirectoryName(Constants.SavesPath)!, "warning.png"));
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
