using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Objects;
using SObject = StardewValley.Object;

/// <summary>Builds machine groups on the loaded farm, waits for Automate, checks where the items went, then quits. See run.sh.</summary>
public class TestDriver : Mod
{
    // Items are written as id[:flavor][.quality]*count. 398 grape, 400 strawberry, 348 wine, 344 jelly, 390 stone, 24 parsnip.
    private record Case(string Name, int Kegs, string[] Chests, string?[] Rules, string ExpectChests, string[] ExpectBins, string BinHas = "");

    private const string AnyWine = """[{"Item":"(O)348"}]""";
    private static readonly Case[] Cases =
    {
        new("wine sold, jelly kept, fruit to kegs", 2, new[] { "398*30 348:398*5 348:400.2*3 344:398*10 390*7" }, new[] { AnyWine },
            "344:398*10 390*7 398*28", new[] { "348:398*5 348:400.2*3" }),
        new("bins with different rules in one group", 0, new[] { "348:398*5 348:400*4 344:398*3" },
            new[] { """[{"Item":"(O)390"}]""", """[{"Item":"(O)344"}]""", """[{"Item":"(O)348","Flavor":"400"}]""" },
            "348:398*5", new[] { "", "344:398*3", "348:400*4" }),
        new("category with minimum quality", 0, new[] { "398*5 398.1*4 398.2*3 398.4*2 24.4*6" }, new[] { """[{"Category":-79,"MinQuality":2}]""" },
            "24.4*6 398*5 398.1*4", new[] { "398.2*3 398.4*2" }),
        new("keep 10 across two chests", 0, new[] { "348:398*8", "348:398*7" }, new[] { """[{"Item":"(O)348","Keep":10}]""" },
            "348:398*10", new[] { "348:398*5" }),
        new("overlapping rules respect every keep", 0, new[] { "398*22 400*10" }, new[] { """[{"Category":-79,"Keep":5},{"Item":"(O)398","Keep":20}]""" },
            "398*20", new[] { "398*2 400*10" }),
        new("no rules sells nothing", 0, new[] { "348:398*5" }, new string?[] { null }, "348:398*5", new[] { "" }),
        new("broken rules sell nothing", 0, new[] { "348:398*5" }, new[] { "not json" }, "348:398*5", new[] { "" }),
        new("rule without item or category sells nothing", 0, new[] { "348:398*5" }, new[] { """[{"Keep":0},null]""" }, "348:398*5", new[] { "" }),
        new("full bin leaves the rest in the chest", 0, new[] { "348:398*5 348:400*2" }, new[] { AnyWine },
            "348:398*3 348:400*2", new[] { "16*1 18*1 20*1 22*1 24*1 348:398*999 78*1 80*1 82*1" }, BinHas: "348:398*997 16*1 18*1 20*1 22*1 24*1 78*1 80*1 82*1"),
        new("kegs come before bins", 1, new[] { "398*1" }, new[] { """[{"Category":-79}]""" }, "", new[] { "" }),
        new("open bin waits", 0, new[] { "348:398*5" }, new[] { AnyWine }, "348:398*5", new[] { "" })
    };

    private readonly string Mode = Environment.GetEnvironmentVariable("TEST_MODE") ?? "";
    private int Wait = 60;
    private int Step;
    private IEnumerator<int>? Saving;
    private readonly Queue<(int Wait, Action Run)> Script = new();

    /// <summary>What the script is waiting for, if anything.</summary>
    private (string What, Func<bool> Ready)? WaitingFor;
    private int WaitedTicks;

    private static readonly Stopwatch Timer = new();
    private static readonly Dictionary<object, List<double>> Times = new();

    public override void Entry(IModHelper helper)
    {
        if (this.Mode == "")
            return; // never touch a farm unless run.sh started the game

        // don't pause when another test's window is in front, also after the game resets its options
        Harmony harmony = new("DereckAn.AutomateItemFilter.Tests");
        harmony.Patch(AccessTools.Method(typeof(Options), nameof(Options.setToDefaults)), postfix: new HarmonyMethod(typeof(TestDriver), nameof(DontPause)));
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

    private void Log(string text) => this.Monitor.Log(text, LogLevel.Info);

    private void Tick()
    {
        if (this.Saving != null)
        {
            if (this.Saving.MoveNext())
                return;
            this.Finish();
        }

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
        if (!ready || --this.Wait > 0 || (this.Step == 2 && this.Mode == "menu" && Game1.currentLocation is not StardewValley.Farm)) // still walking to the farm
            return;

        switch (this.Step++)
        {
            case 0 when this.Mode == "guest":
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
                if (this.Mode == "rules")
                    this.BuildCases();
                else if (this.Mode == "reload")
                {
                    this.Check("after reload: ");
                    this.Assert("after reload: who can edit is kept", "True", HostOnly.ToString());
                    Find(0, "chest").Single().GetItemsForPlayer().Add(Make("348:398*7"));
                }
                else if (this.Mode == "speed")
                    this.BuildSpeedTest();
                else if (this.Mode == "menu")
                    this.BuildMenuTest();
                else if (this.Mode == "night")
                    this.BuildNightTest(helper: this.Helper);
                else if (this.Mode is "settings" or "removed")
                    this.BuildSettingsTest();
                else if (this.Mode == "host")
                    this.BuildHostTest();
                else if (this.Mode == "guest")
                    this.BuildGuestTest();
                this.Wait = 190; // three Automate cycles
                break;

            case 2 when this.Script.TryDequeue(out var next):
                this.Wait = next.Wait;
                next.Run();
                this.Step = 2; // repeat until the script ends
                break;

            case 2:
                if (this.Mode == "rules")
                {
                    this.Check("");
                    Game1.getFarm().modData["DereckAn.AutomateItemFilter/HostOnly"] = "true";
                    this.Saving = SaveGame.Save();
                    return;
                }
                if (this.Mode == "reload")
                    this.Assert("after reload: rules still sell new wine", "348:398*12 348:400.2*3", Describe(Find(0, "bin0")));
                if (this.Mode == "speed")
                {
                    foreach (var (bin, name) in Times.Values.Zip(new[] { "nothing to sell", "bin full", "20 rules" }))
                        this.Log($"SPEED {name}: {string.Join(", ", bin.Select(p => $"{p:0.0}"))} ms per check");
                }
                this.Finish();
                break;
        }
    }

    /// <summary>Open or close the menu of the bin the player is facing.</summary>
    private void PressHotkey() // SMAPI can't fake key events, so mark the key as pressed and call the mod's handler
    {
        var states = (IDictionary<SButton, SButtonState>)AccessTools.Property(Game1.input.GetType(), "ButtonStates").GetValue(Game1.input)!;
        states[SButton.R] = SButtonState.Pressed;
        object info = this.Helper.ModRegistry.Get("DereckAn.AutomateItemFilter")!;
        object mod = AccessTools.Property(info.GetType(), "Mod").GetValue(info)!;
        object cursor = AccessTools.Property(Game1.input.GetType(), "CursorPosition").GetValue(Game1.input)!;
        object args = AccessTools.GetDeclaredConstructors(typeof(ButtonsChangedEventArgs)).Single().Invoke(new[] { cursor, Game1.input });
        AccessTools.Method(mod.GetType(), "OnButtonsChanged").Invoke(mod, new[] { null, args });
        states.Remove(SButton.R);
    }
    private static IClickableMenu Menu() => Game1.activeClickableMenu ?? throw new Exception($"the menu isn't open (at {Game1.currentLocation.Name} {Game1.player.Tile}, free: {Context.IsPlayerFree}, window active: {Game1.game1.IsActive})");
    private static void Click(string area, int slot)
    {
        var bounds = (Rectangle)AccessTools.Method(Menu().GetType(), area).Invoke(Menu(), new object[] { slot })!;
        Menu().receiveLeftClick(bounds.Center.X, bounds.Center.Y);
    }
    private static void ClickItem(int slot)
    {
        var inventory = (InventoryMenu)AccessTools.Field(Menu().GetType(), "Inventory").GetValue(Menu())!;
        Menu().receiveLeftClick(inventory.inventory[slot].bounds.Center.X, inventory.inventory[slot].bounds.Center.Y);
    }
    private static void ClickAccess()
    {
        var bounds = (Rectangle)AccessTools.Property(Menu().GetType(), "AccessArea").GetValue(Menu())!;
        Menu().receiveLeftClick(bounds.Center.X, bounds.Center.Y);
    }

    private static string RulesOf(Chest bin) => bin.modData.TryGetValue("DereckAn.AutomateItemFilter/Rules", out string rules) ? rules : "none";
    private static bool HostOnly => Game1.getFarm().modData.ContainsKey("DereckAn.AutomateItemFilter/HostOnly");

    /// <summary>Open a bin's menu with the hotkey, click through it, and check the saved rules and what gets sold.</summary>
    private void BuildMenuTest()
    {
        Farm farm = Game1.getFarm();
        Vector2 tile = FindClear(farm, 5, 5) + new Vector2(1, 1);
        Chest bin = Place(farm, tile, "248", Chest.SpecialChestTypes.MiniShippingBin, 0, "bin0", "");
        Chest chest = Place(farm, tile + new Vector2(1, 0), "130", Chest.SpecialChestTypes.None, 0, "chest", "348:398*30 348:400.2*3 344:398*4");
        string[] held = { "348:398*1", "398*1", "24*1", "344:400*1", "390*1", "16*1" };
        for (int i = 0; i < Game1.player.Items.Count; i++)
            Game1.player.Items[i] = i == 0 ? ItemRegistry.Create("(T)Pickaxe") : i <= held.Length ? Make(held[i - 1]) : null;
        Game1.warpFarmer("Farm", (int)tile.X, (int)tile.Y + 1, Game1.up);

        void Then(int wait, Action run) => this.Script.Enqueue((wait, run));
        void Repeat(int times, Action run) { for (int i = 0; i < times; i++) run(); }
        void AssertRules(string name, string expected) => this.Assert("menu: " + name, expected, RulesOf(bin));

        const string grapeWine = """[{"Item":"(O)348","Flavor":"398"}]""", anyWine = """[{"Item":"(O)348"}]""";
        Then(5, PressHotkey);
        Then(200, () =>
        {
            this.Assert("menu: hotkey opens it and locks the bin", "RulesMenu True", $"{Menu().GetType().Name} {bin.GetMutex().IsLockHeld()}");
            this.Screenshot("empty");
            ClickItem(0);
            AssertRules("a tool can't be added", "none");
            ClickItem(1);
            AssertRules("clicking an item adds that flavor", grapeWine);
            ClickItem(1);
            AssertRules("the same item isn't added twice", grapeWine);
            Click("NameArea", 0);
            AssertRules("name: any flavor", anyWine);
            Click("NameArea", 0);
            AssertRules("name: whole category", """[{"Category":-26}]""");
            Click("NameArea", 0);
            AssertRules("name: back to one flavor", grapeWine);
            Repeat(3, () => Click("QualityArea", 0));
            AssertRules("quality: iridium", """[{"Item":"(O)348","Flavor":"398","MinQuality":4}]""");
            Click("QualityArea", 0);
            Click("LessArea", 0);
            AssertRules("quality wraps, keep stops at 0", grapeWine);
            Repeat(20, () => Click("MoreArea", 0));
            AssertRules("keep stops at 5000", """[{"Item":"(O)348","Flavor":"398","Keep":5000}]""");
            Repeat(8, () => Click("LessArea", 0));
            AssertRules("keep goes down", """[{"Item":"(O)348","Flavor":"398","Keep":10}]""");
            foreach (int slot in new[] { 2, 3, 4, 5, 6 })
                ClickItem(slot);
            Menu().receiveScrollWheelAction(1);
            Menu().receiveScrollWheelAction(1);
            Click("NameArea", 1);
            Click("QualityArea", 1);
            Repeat(2, () => Click("QualityArea", 2));
            Repeat(3, () => Click("QualityArea", 3));
            this.Screenshot("rules");
            bool before = HostOnly;
            ClickAccess();
            bool after = HostOnly;
            this.Screenshot("host-only");
            ClickAccess();
            this.Assert("menu: the button switches who can edit", "False True False", $"{before} {after} {HostOnly}");
        });
        Then(5, () =>
        {
            this.Assert("menu: nothing is sold while it's open", "", Describe(new[] { bin }));
            Menu().receiveScrollWheelAction(-1);
            Menu().receiveScrollWheelAction(-1);
            Repeat(4, () => Click("RemoveArea", 0));
            Repeat(2, () => Click("RemoveArea", 0));
            AssertRules("removing every rule clears the data", "none");
            ClickItem(1);
            Repeat(3, () => Click("MoreArea", 0));
            PressHotkey();
        });
        Then(150, () => this.Assert("menu: hotkey closes it and unlocks the bin", "closed False", $"{(Game1.activeClickableMenu == null ? "closed" : "open")} {bin.GetMutex().IsLocked()}"));
        Then(5, () =>
        {
            this.Assert("menu: rules apply once it's closed", "344:398*4 348:398*10 348:400.2*3 | 348:398*20", $"{Describe(new[] { chest })} | {Describe(new[] { bin })}");
            bin.modData["DereckAn.AutomateItemFilter/Rules"] = """[{"Item":"(O)348","Flavor":"398","Keep":10},{"Item":"(O)348"},{"Category":-79,"MinQuality":2},{"Item":"(O)340","Flavor":"-1"}]""";
            PressHotkey();
        });
        Then(30, () =>
        {
            this.Screenshot("reopened");
            Menu().exitThisMenu();
            chest.GetItemsForPlayer().Clear();
            bin.GetItemsForPlayer().Clear();
        });
        Then(90, () =>
        {
            var pickaxe = (Tool)Game1.player.Items[0];
            pickaxe.lastUser = Game1.player;
            bin.performToolAction(pickaxe); // drops the bin, which the nearby player then collects
        });
        Then(5, () =>
        {
            Item? item = Game1.player.Items.FirstOrDefault(p => p?.QualifiedItemId == "(BC)248");
            if (farm.objects.ContainsKey(tile) || item == null)
                throw new Exception($"the bin wasn't picked up (still placed: {farm.objects.ContainsKey(tile)}, collected: {item != null})");
            ((SObject)item).placementAction(farm, (int)tile.X * 64, (int)tile.Y * 64, Game1.player);
            this.Assert("a bin that's picked up loses its rules", "True False", $"{farm.objects[tile] is Chest} {farm.objects[tile].modData.ContainsKey("DereckAn.AutomateItemFilter/Rules")}");
        });
    }

    /// <summary>Sleep, so the bin pays out and the game saves the normal way (which other mods prepare for).</summary>
    private void BuildNightTest(IModHelper helper)
    {
        Farm farm = Game1.getFarm();
        Vector2 tile = FindClear(farm, 4, 3) + new Vector2(1, 1);
        Chest bin = Place(farm, tile, "248", Chest.SpecialChestTypes.MiniShippingBin, 0, "bin0", "");
        bin.modData["DereckAn.AutomateItemFilter/Rules"] = """[{"Item":"(O)348","Keep":2}]""";
        Place(farm, tile + new Vector2(1, 0), "130", Chest.SpecialChestTypes.None, 0, "chest", "348:398*5 344:398*4");

        this.Script.Enqueue((1, () =>
        {
            this.Assert("night: bin holds the wine to sell", "348:398*3", Describe(Find(0, "bin0")));
            int money = Game1.player.Money, price = 0; // include anything the save already had waiting to be sold
            Utility.ForEachLocation(location =>
            {
                price += location.objects.Values.OfType<Chest>().Where(p => p.SpecialChestType == Chest.SpecialChestTypes.MiniShippingBin)
                    .SelectMany(p => p.GetItemsForPlayer()).Concat(location is Farm ? farm.getShippingBin(Game1.player) : Array.Empty<Item>())
                    .Sum(p => p.sellToStorePrice() * p.Stack);
                return true;
            });
            helper.Events.GameLoop.UpdateTicked += (_, _) =>
            {
                if (Game1.activeClickableMenu is ShippingMenu menu)
                    menu.receiveLeftClick(menu.okButton.bounds.Center.X, menu.okButton.bounds.Center.Y);
            };
            helper.Events.GameLoop.DayStarted += (_, _) =>
            {
                this.Assert("night: only the wine was paid for", price.ToString(), (Game1.player.Money - money).ToString());
                this.Assert("night: the rest is still in the chest", "344:398*4 348:398*2 | ", $"{Describe(Find(0, "chest"))} | {Describe(Find(0, "bin0"))}");
                this.Assert("night: rules are in the save file", "True", File.ReadAllText(Path.Combine(Constants.CurrentSavePath!, Constants.SaveFolderName!)).Contains("DereckAn.AutomateItemFilter/Rules").ToString());
                this.Finish();
            };
            Game1.NewDay(0);
            this.Wait = int.MaxValue;
        }));
    }

    /****
    ** Co-op: two games on this computer, which tell each other when they're done with a step
    ****/
    private static string FlagPath(string name) => Path.Combine(Environment.GetEnvironmentVariable("COOP_DIR")!, name);
    private void Tell(string name) => this.Script.Enqueue((1, () => File.WriteAllText(FlagPath(name), "")));
    private void WaitFor(string what, Func<bool> ready) => this.Script.Enqueue((1, () =>
    {
        this.WaitingFor = (what, ready);
        this.WaitedTicks = 0;
    }));
    private void WaitForFlag(string name) => this.WaitFor(name, () => File.Exists(FlagPath(name)));
    private void OpenMenu()
    {
        this.Script.Enqueue((1, this.PressHotkey));
        this.WaitFor("the menu to open", () => Game1.activeClickableMenu?.GetType().Name == "RulesMenu");
    }
    private void CloseMenu() => this.Script.Enqueue((10, () => Menu().exitThisMenu()));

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

    private void BuildHostTest()
    {
        Farm farm = Game1.getFarm();
        farm.buildStructure("Cabin", FindClear(farm, 7, 7) + new Vector2(1, 2), Game1.player, out var building, magicalConstruction: true, skipSafetyChecks: true);
        var cabin = (StardewValley.Locations.Cabin)building.GetIndoors();
        if (!cabin.HasOwner)
            cabin.CreateFarmhand();
        cabin.owner.Name = "Friend";
        cabin.owner.isCustomized.Value = true;

        Vector2 tile = FindClear(farm, 6, 5) + new Vector2(2, 2);
        Chest bin = Place(farm, tile, "248", Chest.SpecialChestTypes.MiniShippingBin, 0, "bin0", "");
        Chest chest = Place(farm, tile + new Vector2(1, 0), "130", Chest.SpecialChestTypes.None, 0, "chest", "348:398*5 344:398*4 390*3");
        Game1.warpFarmer("Farm", (int)tile.X, (int)tile.Y - 1, Game1.down);
        string Contents() => $"{Describe(new[] { chest })} | {Describe(new[] { bin })}";

        const string wine = """[{"Item":"(O)348","Flavor":"398"}]""", wineAndJelly = """[{"Item":"(O)348","Flavor":"398"},{"Item":"(O)344","Flavor":"398"}]""";
        this.Script.Enqueue((120, () =>
        {
            Game1.multiplayerMode = 2; // hosting
            AccessTools.Method("StardewValley.Multiplayer:StartLocalMultiplayerServer").Invoke(AccessTools.Field(typeof(Game1), "multiplayer").GetValue(null), null); // no Steam lobby
        }));
        this.Tell("farm is ready");

        this.WaitForFlag("friend added a rule");
        this.WaitFor("the friend's rule", () => RulesOf(bin) == wine);
        this.Script.Enqueue((150, () => { }));
        this.Script.Enqueue((1, this.PressHotkey));
        this.Script.Enqueue((60, () => { }));
        this.Script.Enqueue((1, () =>
        {
            this.Assert("co-op: the friend's rule reaches the host", wine, RulesOf(bin));
            this.Assert("co-op: nothing is sold while the friend has the menu open", "344:398*4 348:398*5 390*3 | ", Contents());
            this.Assert("co-op: the host can't open it at the same time", "True none", $"{bin.GetMutex().IsLocked()} {Game1.activeClickableMenu?.GetType().Name ?? "none"}");
        }));
        this.Tell("host tried");
        this.WaitForFlag("friend closed the menu");
        this.Script.Enqueue((200, () => { }));
        this.Script.Enqueue((1, () => this.Assert("co-op: the friend's rule sells wine", "344:398*4 390*3 | 348:398*5", Contents())));

        this.OpenMenu();
        this.Script.Enqueue((5, ClickAccess));
        this.CloseMenu();
        this.Tell("only the host can edit");
        this.WaitForFlag("friend tried to edit");
        this.Script.Enqueue((60, () => { }));
        this.Script.Enqueue((1, () => this.Assert("co-op: host only, the friend changed nothing", $"{wine} True", $"{RulesOf(bin)} {HostOnly}")));

        this.OpenMenu();
        this.Script.Enqueue((5, ClickAccess));
        this.CloseMenu();
        this.Tell("everyone can edit");
        this.WaitForFlag("friend added another rule");
        this.WaitFor("the friend's second rule", () => RulesOf(bin) == wineAndJelly);
        this.Script.Enqueue((200, () => { }));
        this.Script.Enqueue((1, () => this.Assert("co-op: everyone, the friend's new rule sells jelly", "390*3 | 344:398*4 348:398*5", Contents())));
    }

    private void BuildGuestTest()
    {
        Farmer player = Game1.player;
        Chest bin = Find(0, "bin0").Single();
        for (int i = 0; i < player.Items.Count; i++)
            player.Items[i] = i == 0 ? Make("348:398*1") : i == 1 ? Make("344:398*1") : null;
        Game1.warpFarmer("Farm", (int)bin.TileLocation.X, (int)bin.TileLocation.Y + 1, Game1.up);
        this.WaitFor("the farm", () => Game1.currentLocation is Farm && Context.IsPlayerFree);
        this.Script.Enqueue((60, () => { }));
        this.Script.Enqueue((1, () =>
        {
            bin = Find(0, "bin0").Single();
            this.Assert("co-op: joined as a farmhand", "False True", $"{Context.IsMainPlayer} {Context.IsMultiplayer}");
        }));

        this.OpenMenu();
        this.Script.Enqueue((5, () => ClickItem(0)));
        this.Tell("friend added a rule");
        this.WaitForFlag("host tried");
        this.CloseMenu();
        this.Tell("friend closed the menu");

        this.WaitForFlag("only the host can edit");
        this.WaitFor("the host's choice", () => HostOnly);
        this.OpenMenu();
        this.Script.Enqueue((30, () =>
        {
            string before = RulesOf(bin);
            this.Screenshot("friend-host-only");
            ClickItem(1);
            foreach (string area in new[] { "NameArea", "QualityArea", "MoreArea", "LessArea", "RemoveArea" })
                Click(area, 0);
            ClickAccess();
            this.Assert("co-op: host only, the friend sees the rules but can't change them", "[{\"Item\":\"(O)348\",\"Flavor\":\"398\"}] True True", $"{RulesOf(bin)} {before == RulesOf(bin)} {HostOnly}");
        }));
        this.CloseMenu();
        this.Tell("friend tried to edit");

        this.WaitForFlag("everyone can edit");
        this.WaitFor("the host's second choice", () => !HostOnly);
        this.OpenMenu();
        this.Script.Enqueue((30, () =>
        {
            this.Screenshot("friend-everyone");
            ClickAccess();
            this.Assert("co-op: the friend can't choose who edits", "False", HostOnly.ToString());
            ClickItem(1);
        }));
        this.CloseMenu();
        this.Tell("friend added another rule");
        this.Script.Enqueue((60, () => { }));
    }

    /// <summary>Change Automate's settings during the game, break the patch like an Automate update could, or play without the mod.</summary>
    private void BuildSettingsTest()
    {
        Farm farm = Game1.getFarm();
        Vector2 tile = FindClear(farm, 4, 3) + new Vector2(1, 1);
        Chest bin = Place(farm, tile, "248", Chest.SpecialChestTypes.MiniShippingBin, 0, "bin0", "");
        bin.modData["DereckAn.AutomateItemFilter/Rules"] = AnyWine;
        Place(farm, tile + new Vector2(1, 0), "130", Chest.SpecialChestTypes.None, 0, "chest", "348:398*5 344:398*4");
        string Contents() => $"{Describe(Find(0, "chest"))} | {Describe(Find(0, "bin0"))}";

        if (this.Mode == "removed")
        {
            this.Script.Enqueue((1, () => this.Assert("mod removed: Automate fills the bin like before", " | 344:398*4 348:398*5", Contents())));
            return;
        }

        object Get(string id)
        {
            object info = this.Helper.ModRegistry.Get(id)!;
            return AccessTools.Property(info.GetType(), "Mod").GetValue(info)!;
        }
        this.Script.Enqueue((1, () =>
        {
            this.Assert("settings: works with Automate's default settings", "344:398*4 | 348:398*5", Contents());

            // do what Automate's settings menu does: replace the settings, turn its bin on, and reload
            object automate = Get("Pathoschild.Automate");
            var field = AccessTools.Field(automate.GetType(), "Config");
            object config = Activator.CreateInstance(field.FieldType)!;
            var overrides = (System.Collections.IDictionary)AccessTools.Property(config.GetType(), "MachineOverrides").GetValue(config)!;
            overrides["MiniShippingBin"] = Activator.CreateInstance(overrides.GetType().GetGenericArguments()[1]);
            field.SetValue(automate, config);
            AccessTools.Method(automate.GetType(), "ReloadConfig").Invoke(automate, null);
            Find(0, "chest").Single().GetItemsForPlayer().Add(Make("348:400*2"));
        }));
        this.Script.Enqueue((190, () => { }));
        this.Script.Enqueue((1, () =>
        {
            this.Assert("settings: works when they change during the game", "344:398*4 | 348:398*5 348:400*2", Contents());

            object filter = Get("DereckAn.AutomateItemFilter");
            this.Log("CHECK patched");
            AccessTools.Method(filter.GetType(), "CheckAutomateSettings").Invoke(filter, null);
            new Harmony("DereckAn.AutomateItemFilter.Tests").UnpatchAll("DereckAn.AutomateItemFilter");
            this.Log("CHECK broken");
            AccessTools.Method(filter.GetType(), "CheckAutomateSettings").Invoke(filter, null);
        }));
    }

    private void Screenshot(string name)
    {
        IClickableMenu menu = Game1.activeClickableMenu;
        GraphicsDevice device = Game1.graphics.GraphicsDevice;
        using RenderTarget2D target = new(device, Game1.uiViewport.Width, Game1.uiViewport.Height);
        using SpriteBatch batch = new(device);
        device.SetRenderTarget(target);
        device.Clear(Color.DarkGreen);
        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        menu.draw(batch);
        batch.End();
        device.SetRenderTarget(null);
        using FileStream file = File.Create(Path.Combine(Path.GetDirectoryName(Constants.SavesPath)!, $"menu-{name}.png"));
        target.SaveAsPng(file, target.Width, target.Height);
    }

    private void Finish()
    {
        this.Log($"DONE {this.Mode}");
        Environment.Exit(0);
    }

    private void BuildCases()
    {
        Farm farm = Game1.getFarm();
        for (int i = 0; i < Cases.Length; i++)
        {
            Case test = Cases[i];
            Vector2 tile = FindClear(farm, 9, 3) + new Vector2(1, 1);
            for (int j = 0; j < test.Rules.Length; j++, tile.X++)
            {
                Chest bin = Place(farm, tile, "248", Chest.SpecialChestTypes.MiniShippingBin, i, $"bin{j}", test.BinHas);
                if (test.Rules[j] != null)
                    bin.modData["DereckAn.AutomateItemFilter/Rules"] = test.Rules[j];
                if (test.Name == "open bin waits")
                    bin.GetMutex().RequestLock();
            }
            foreach (string items in test.Chests)
            {
                Place(farm, tile, "130", Chest.SpecialChestTypes.None, i, "chest", items);
                tile.X++;
            }
            for (int j = 0; j < test.Kegs; j++, tile.X++)
                farm.objects.Add(tile, new SObject(tile, "12"));
        }
    }

    private void Check(string prefix)
    {
        for (int i = 0; i < Cases.Length; i++)
        {
            Case test = Cases[i];
            if (this.Mode == "reload" && test.Name == "open bin waits")
                test = test with { Name = "open bin sells once closed", ExpectChests = "", ExpectBins = new[] { "348:398*5" } };
            this.Assert($"{prefix}{test.Name}",
                $"{test.ExpectChests} | {string.Join(" | ", test.ExpectBins)}",
                $"{Describe(Find(i, "chest"))} | {string.Join(" | ", test.Rules.Select((_, j) => Describe(Find(i, $"bin{j}"))))}");
        }
    }

    private void Assert(string name, string expected, string actual)
    {
        this.Log(expected == actual ? $"PASS {name}" : $"FAIL {name}\n   expected: {expected}\n   actual:   {actual}");
    }

    /// <summary>200 full chests connected to three bins: one that sells nothing, one that's always full, and one with many rules.</summary>
    private void BuildSpeedTest()
    {
        GameLocation forest = Game1.getLocationFromName("Forest");
        Vector2 origin = FindClear(forest, 23, 13) + new Vector2(1, 1);
        string full = string.Join(" ", Enumerable.Range(0, 36).Select(i => i % 6 == 0 ? $"348:{(i % 4 == 0 ? 398 : 400)}.{i % 3}*50" : "390*999"));
        for (int i = 0; i < 200; i++)
            Place(forest, origin + new Vector2(i % 20, 1 + i / 20), "130", Chest.SpecialChestTypes.None, 0, "chest", full);

        string manyRules = "[" + string.Join(",", Enumerable.Range(0, 20).Select(i => $$"""{"Item":"(O)348","Flavor":"{{390 + i}}","Keep":999999}""")) + "]";
        string[] rules = { """[{"Item":"(O)348","Keep":999999}]""", AnyWine, manyRules };
        for (int i = 0; i < rules.Length; i++)
        {
            Chest bin = Place(forest, origin + new Vector2(i * 2, 0), "248", Chest.SpecialChestTypes.MiniShippingBin, 0, "bin", i == 1 ? "16*1 18*1 20*1 22*1 24*1 78*1 80*1 82*1 84*1" : "");
            bin.modData["DereckAn.AutomateItemFilter/Rules"] = rules[i];
        }

        new Harmony("DereckAn.AutomateItemFilter.Tests").Patch(
            AccessTools.Method("AutomateItemFilter.FilteredBinMachine:SetInput"),
            prefix: new HarmonyMethod(typeof(TestDriver), nameof(StartTimer)),
            postfix: new HarmonyMethod(typeof(TestDriver), nameof(StopTimer))
        );
    }

    private static void StartTimer() => Timer.Restart();
    private static void StopTimer(object __instance)
    {
        double time = Timer.Elapsed.TotalMilliseconds;
        if (!Times.TryGetValue(__instance, out List<double>? times))
            Times[__instance] = times = new();
        times.Add(time);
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

    private static Chest Place(GameLocation location, Vector2 tile, string id, Chest.SpecialChestTypes type, int test, string role, string items)
    {
        Chest chest = new(true, tile, id) { SpecialChestType = type };
        chest.modData["test"] = $"{test}/{role}";
        foreach (string item in items.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            chest.GetItemsForPlayer().Add(Make(item));
        location.objects.Add(tile, chest);
        return chest;
    }

    private static IEnumerable<Chest> Find(int test, string role)
    {
        return Game1.getFarm().objects.Values.OfType<Chest>().Where(p => p.modData.TryGetValue("test", out string key) && key == $"{test}/{role}");
    }

    private static Item Make(string text)
    {
        string[] stack = text.Split('*'), quality = stack[0].Split('.'), id = quality[0].Split(':');
        var data = ItemRegistry.GetObjectTypeDefinition();
        Item item = id.Length == 1
            ? ItemRegistry.Create("(O)" + id[0])
            : id[0] == "348" ? data.CreateFlavoredWine(ItemRegistry.Create<SObject>("(O)" + id[1])) : data.CreateFlavoredJelly(ItemRegistry.Create<SObject>("(O)" + id[1]));
        item.Stack = int.Parse(stack[1]);
        item.Quality = quality.Length > 1 ? int.Parse(quality[1]) : 0;
        return item;
    }

    /// <summary>Get the combined contents in the same format as <see cref="Make"/>, sorted.</summary>
    private static string Describe(IEnumerable<Chest> chests)
    {
        return string.Join(" ", chests
            .SelectMany(p => p.GetItemsForPlayer())
            .Where(p => p != null)
            .GroupBy(p => p.ItemId + ((p as SObject)?.preservedParentSheetIndex.Value is { } flavor ? $":{flavor}" : "") + (p.Quality > 0 ? $".{p.Quality}" : ""))
            .Select(p => $"{p.Key}*{p.Sum(item => item.Stack)}")
            .OrderBy(p => p, StringComparer.Ordinal));
    }
}
