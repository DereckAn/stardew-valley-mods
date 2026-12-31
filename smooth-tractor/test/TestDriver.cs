using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Characters;
using StardewValley.Menus;
using StardewValley.Network;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using Steamworks;
using Constants = StardewModdingAPI.Constants;
using GameServer = StardewValley.Network.GameServer;
using SObject = StardewValley.Object;

/// <summary>One player works the land with a real tractor while the other watches, and both time their frames. They're connected through the game's own Steam code, but by IP on this computer.</summary>
public class TestDriver : Mod
{
    private const string Net = "StardewValley.SDKs.Steam.";
    private static readonly string Role = Environment.GetEnvironmentVariable("TEST_ROLE") ?? "";
    private static readonly string Dir = Environment.GetEnvironmentVariable("TEST_DIR") ?? "";
    private static readonly ushort Port = ushort.Parse(Environment.GetEnvironmentVariable("TEST_PORT") ?? "0");
    private static readonly bool KeepFarm = Environment.GetEnvironmentVariable("TEST_KEEP_FARM") == "1";
    private static readonly string[] Jobs = (Environment.GetEnvironmentVariable("TEST_JOBS") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The most flying pictures at the same time during a job.</summary>
    private int MostFlying;

    /// <summary>Whether this player drives the tractor.</summary>
    private static readonly bool Driving = Role == Environment.GetEnvironmentVariable("TEST_DRIVER");
    private static readonly bool Solo = Environment.GetEnvironmentVariable("TEST_SOLO") == "1";
    private static string Other => Role == "host" ? "guest" : "host";

    /// <summary>Items the tractor made and items the mod dropped, which must be equal.</summary>
    private static long Made, Dropped;
    private static long Bytes;

    private IEnumerator<Func<bool>>? Script;
    private Func<bool>? Ready;
    private int Ticks;
    private long LastTick;
    private readonly List<double> Frames = new();
    private bool HasMod => this.Helper.ModRegistry.IsLoaded("DereckAn.SmoothTractor");

    public override void Entry(IModHelper helper)
    {
        if (Role == "")
            return; // never touch a farm unless run.sh started the game

        var harmony = new Harmony("DereckAn.SmoothTractor.Tests");
        HarmonyMethod Patch(string name) => new(typeof(TestDriver), name);
        harmony.Patch(AccessTools.Method(typeof(Options), nameof(Options.setToDefaults)), postfix: Patch(nameof(DontPause)));
        harmony.Patch(AccessTools.Method(Net + "SteamNetServer:initialize"), prefix: Patch(nameof(ListenByIp)));
        harmony.Patch(AccessTools.Method(Net + "SteamNetClient:ConnectImplSteam"), prefix: Patch(nameof(ConnectByIp)));
        harmony.Patch(AccessTools.Method(Net + "SteamNetClient:getUserID"), prefix: Patch(nameof(NoUserId)));
        harmony.Patch(AccessTools.Method("StardewValley.Network.Compress.LZ4NetCompression:CompressAbove"), postfix: Patch(nameof(CountBytes)));
        helper.Events.GameLoop.GameLaunched += (_, _) =>
        {
            DontPause(Game1.options);
            if (this.HasMod)
                harmony.Patch(AccessTools.Method("SmoothTractor.ModEntry:Stack"), prefix: Patch(nameof(CountMade)), postfix: Patch(nameof(CountDropped)));
        };
        helper.Events.GameLoop.UpdateTicked += (_, _) => this.Tick();
    }

    private static void DontPause(Options __instance) => __instance.pauseWhenOutOfFocus = false;
    private static void CountBytes(byte[] __result) => Bytes += __result.Length;
    private static void CountMade(List<Debris> __0) => Made += __0.Sum(Count);
    private static void CountDropped(List<Debris> __result) => Dropped += __result.Sum(Count);

    /// <summary>Skip the GOG user ID: only one game at a time can sign in with the same Steam account.</summary>
    private static bool NoUserId(ref string __result)
    {
        __result = "";
        return false;
    }

    private int Flying => this.HasMod && AccessTools.Field("SmoothTractor.ModEntry:Flying").GetValue(null) is { } flying ? (int)AccessTools.Property(flying.GetType(), "Count").GetValue(flying)! : 0;

    private void Tick()
    {
        try
        {
            long now = Stopwatch.GetTimestamp();
            this.Frames.Add((now - this.LastTick) * 1000.0 / Stopwatch.Frequency);
            this.LastTick = now;
            Game1.gameTimeInterval = 0; // stop the clock, because other mods can harvest the field when the time changes
            this.MostFlying = Math.Max(this.MostFlying, this.Flying);

            this.Script ??= this.Run().GetEnumerator();
            if (this.Ready != null && !this.Ready())
            {
                if (Told($"{Other} failed"))
                    throw new Exception("the other game failed");
                if (++this.Ticks > 60 * (KeepFarm ? 120 : 45))
                    throw new TimeoutException("waited too long");
                return;
            }
            this.Ticks = 0;
            if (!this.Script.MoveNext())
            {
                this.Log("DONE");
                Environment.Exit(0);
            }
            this.Ready = this.Script.Current;
        }
        catch (Exception ex)
        {
            this.Log($"FAIL {ex}");
            Tell($"{Role} failed");
            Environment.Exit(1);
        }
    }

    /****
    ** Script: each step waits until the returned check is true
    ****/
    private IEnumerable<Func<bool>> Run()
    {
        yield return () => Game1.activeClickableMenu is TitleMenu;
        foreach (var step in Role == "host" ? this.Host() : this.Guest())
            yield return step;
        Tell($"{Role} joined");
        yield return () => Solo || Told($"{Other} joined");

        Point door = Game1.getFarm().GetMainFarmHouseEntry();
        Game1.warpFarmer("Farm", door.X + (Driving ? 0 : 9), door.Y + 3, false);
        int waited = 0;
        yield return () =>
        {
            SkipEvents();
            if (++waited % 300 == 0) // an event can stop the walk
                Game1.warpFarmer("Farm", door.X + (Driving ? 0 : 9), door.Y + 3, false);
            return Game1.currentLocation is Farm && !Game1.isWarping;
        };
        yield return Wait(60);
        SkipEvents();
        if (Driving)
            Ride();

        foreach (string job in Jobs)
        {
            if (Driving)
                ClearLand();
            yield return Wait(60); // other mods can harvest the field when objects change, so don't plant yet
            if (Driving)
                Prepare(job);
            yield return Wait(180); // let the other game get the field
            SkipEvents();
            if (Driving && !Game1.player.isRidingHorse())
                Ride();
            foreach (var step in this.Sync($"{job} ready"))
                yield return step;

            this.Frames.Clear();
            (Made, Dropped, Bytes, this.MostFlying) = (0, 0, 0, 0);
            int before = Driving ? Game1.player.experiencePoints.Sum() : 0;
            if (Driving)
                Hold(job);
            long items = Driving ? Items() : 0;
            int ticks = 0;
            yield return () => { if (Driving) this.SkipEvents(); return ++ticks > 60 * 5; };
            int left = -1, quiet = 0;
            if (Driving)
                yield return () => { SkipEvents(); int n = Game1.getFarm().debris.Count; quiet = n == left ? quiet + 1 : 0; left = n; return quiet > (job == "trees" ? 240 : 60); }; // until everything is picked up, and the trees have fallen
            foreach (var step in this.Sync($"{job} done"))
                yield return step;

            double worst = this.Frames.Skip(1).Max();
            this.Log($"RESULT {job}, {(Driving ? "driver" : "other player")}: worst frame {worst:0} ms, sent {Bytes / 1024} KB{(Driving ? $", got {Items() - items} items and {Game1.player.experiencePoints.Sum() - before} XP" : "")}");
            if (Driving)
                this.Log($"RESULT {job} items: {string.Join(", ", Kinds().OrderBy(p => p.Key).Select(p => $"{p.Value} {p.Key}"))}");
            if (Driving && job != "water")
                this.Assert($"{job}: the tractor worked", "True", (Items() > items).ToString());
            if (Driving && this.HasMod)
                this.Assert($"{job}: no item lost or doubled", Made.ToString(), Dropped.ToString());
            if (Driving && this.HasMod && Made > 0)
                this.Assert($"{job}: all in the bag or on the ground", Made.ToString(), (Items() - items).ToString());
            if (this.HasMod)
            {
                // the full bag has room for nine berries of one quality
                this.Assert($"{job}: flying pictures ({this.MostFlying})", "True", (!Driving || job == "water" ? this.MostFlying == 0 : this.MostFlying > 0 && this.MostFlying <= (job == "fullbag" ? 9 : 150)).ToString());
                this.Assert($"{job}: no picture stays", "0", this.Flying.ToString());
            }
            if (Driving && job == "water")
                this.Log($"COUNT water: {Game1.getFarm().terrainFeatures.Values.OfType<HoeDirt>().Count(p => p.crop != null && p.state.Value == 1 && Near(p.Tile))} wet tiles");
            if (Driving && job == "harvest") // with a full bag, the game itself loses berries at the edge of the map
                this.Log($"COUNT {job}: {Items() - items} items, {Game1.player.experiencePoints.Sum() - before} XP");
            if (this.HasMod)
                this.Assert($"{job}: no freeze", "True", (worst < (Driving || KeepFarm ? 500 : 300)).ToString());
            if (!Solo)
                this.Assert($"{job}: still connected", "2", Game1.getOnlineFarmers().Count.ToString());
        }
        foreach (var step in this.Sync("finished"))
            yield return step;
        yield return Wait(30);
    }

    private IEnumerable<Func<bool>> Sync(string name)
    {
        Tell($"{name} {Role}");
        yield return () => Solo || Told($"{name} {Other}");
    }

    private IEnumerable<Func<bool>> Host()
    {
        SaveGame.Load(Path.GetFileName(Directory.GetDirectories(Constants.SavesPath).Single()));
        Game1.exitActiveMenu();
        yield return () => Context.IsWorldReady;
        DontPause(Game1.options); // the save has its own options
        yield return Wait(30);
        if (Solo)
            yield break;
        if (!KeepFarm)
            AddFriend(Game1.getFarm());

        Game1.multiplayerMode = 2; // hosting
        var server = new GameServer(true);
        var servers = (IList)AccessTools.Field(typeof(GameServer), "servers").GetValue(server)!;
        servers.Clear();
        servers.Add(CallMultiplayer("InitServer", Activator.CreateInstance(AccessTools.TypeByName(Net + "SteamNetServer"), server)!));
        Game1.server = server;
        server.startServer();
        Tell("hosting");
    }

    private IEnumerable<Func<bool>> Guest()
    {
        yield return () => Told("hosting");
        object steam = Activator.CreateInstance(AccessTools.TypeByName(Net + "SteamNetClient"), default(CSteamID))!;
        var menu = new FarmhandMenu((Client)CallMultiplayer("InitClient", steam)); // SMAPI adds its part of the connection here
        TitleMenu.subMenu = menu;
        IList Slots() => (IList)AccessTools.Property(typeof(LoadGameMenu), "MenuSlots").GetValue(menu)!;
        yield return () => Slots().Count > 0;
        ((LoadGameMenu.MenuSlot)Slots()[0]!).Activate();
        yield return () => Context.IsWorldReady;
    }

    /****
    ** The land and the tractor
    ****/
    private static void Ride()
    {
        Farmer player = Game1.player;
        var tractor = new Horse(Guid.NewGuid(), player.TilePoint.X, player.TilePoint.Y) { Name = "Tractor" };
        tractor.modData["Pathoschild.TractorMod"] = "1";
        player.currentLocation.addCharacter(tractor);
        tractor.rider = player;
        tractor.mounting.Value = false;
        player.mount = tractor;
    }

    private static bool Near(Vector2 tile) => Math.Abs(tile.X - Game1.player.TilePoint.X) <= 16 && Math.Abs(tile.Y - Game1.player.TilePoint.Y) <= 16;

    private static void ClearLand()
    {
        Farm farm = Game1.getFarm();
        for (int i = 0; i < Game1.player.Items.Count; i++)
            Game1.player.Items[i] = null;
        farm.debris.Clear();
        farm.resourceClumps.Clear();
        farm.largeTerrainFeatures.Clear();
        foreach (Vector2 tile in farm.objects.Keys.Where(Near).ToArray())
            farm.objects.Remove(tile);
        foreach (Vector2 tile in farm.terrainFeatures.Keys.Where(Near).ToArray())
            farm.terrainFeatures.Remove(tile);
    }

    /// <summary>Fill the tractor's whole area with something to work on.</summary>
    private static void Prepare(string job)
    {
        Farm farm = Game1.getFarm();
        Point center = Game1.player.TilePoint;
        for (int x = center.X - 16; x <= center.X + 16; x++)
        {
            for (int y = center.Y - 16; y <= center.Y + 16; y++)
            {
                var tile = new Vector2(x, y);
                switch (job)
                {
                    case "stones": farm.objects[tile] = new SObject("450", 1) { MinutesUntilReady = 1 }; break;
                    case "weeds": farm.objects[tile] = ItemRegistry.Create<SObject>("(O)674"); break;
                    case "trees" when x % 2 == 0 && y % 2 == 0: farm.terrainFeatures[tile] = new Tree("1", 5); break;
                    case "trees": break;
                    default:
                        var dirt = new HoeDirt(job == "water" ? 0 : 1, farm);
                        farm.terrainFeatures[tile] = dirt;
                        dirt.crop = new Crop("481", x, y, farm); // blueberries
                        dirt.crop.growCompletely();
                        break;
                }
            }
        }
    }

    private static void Hold(string job)
    {
        var tool = ItemRegistry.Create(job switch { "water" => "(T)IridiumWateringCan", "stones" => "(T)IridiumPickaxe", "trees" => "(T)IridiumAxe", _ => "(W)47" });
        if (tool is WateringCan can)
            can.IsBottomless = true;
        Game1.player.Items[0] = tool;
        Game1.player.CurrentToolIndex = 0;
        if (job == "fullbag") // room for nine berries and nothing else
        {
            for (int i = 2; i < Game1.player.Items.Count; i++)
                Game1.player.Items[i] = ItemRegistry.Create("(W)0");
            Game1.player.Items[1] = ItemRegistry.Create("(O)258", 990);
        }
    }

    private static long Count(Debris drop) => drop.item?.Stack ?? (string.IsNullOrEmpty(drop.itemId.Value) ? 0 : drop.Chunks.Count);

    /// <summary>The stackable items in the bag and on the ground.</summary>
    private static long Items() => Game1.player.Items.Where(p => p != null && p is not Tool).Sum(p => (long)p.Stack) + Game1.getFarm().debris.Sum(Count);

    private static Dictionary<string, long> Kinds() => Game1.player.Items.Where(p => p != null && p is not Tool).Select(p => (p.Name, Count: (long)p.Stack))
        .Concat(Game1.getFarm().debris.Where(p => Count(p) > 0).Select(p => ((p.item ?? ItemRegistry.Create(p.itemId.Value)).Name, Count(p))))
        .GroupBy(p => p.Item1).ToDictionary(p => p.Key, p => p.Sum(c => c.Item2));

    /// <summary>Close anything that stops the tractor, like a message in the morning.</summary>
    private void SkipEvents()
    {
        if (Game1.CurrentEvent != null || Game1.activeClickableMenu != null)
            this.Log($"skipped {Game1.CurrentEvent?.id} {Game1.activeClickableMenu}");
        if (Game1.CurrentEvent != null)
            Game1.CurrentEvent.skipEvent();
        if (Game1.activeClickableMenu != null)
            Game1.exitActiveMenu();
        if (Game1.player.freezePause > 0) // holding up the first geode
        {
            Game1.player.completelyStopAnimatingOrDoingAction();
            Game1.player.freezePause = 0;
        }
        Game1.dialogueUp = false;
        Game1.player.CanMove = true;
    }

    /****
    ** Steam by IP
    ****/
    private static bool ListenByIp(object __instance)
    {
        void Set(string name, object value) => AccessTools.Field(__instance.GetType(), name).SetValue(__instance, value);
        foreach (string name in new[] { "LobbyData", "ConnectionDataMap", "FarmerConnectionMap", "CachedDisplayNames", "RecentlyJoined" })
            Set(name, Activator.CreateInstance(AccessTools.Field(__instance.GetType(), name).FieldType)!);
        Set("SteamNetConnectionStatusChangedCallback", Callback<SteamNetConnectionStatusChangedCallback_t>.Create(AccessTools.MethodDelegate<Callback<SteamNetConnectionStatusChangedCallback_t>.DispatchDelegate>(AccessTools.Method(__instance.GetType(), "OnSteamNetConnectionStatusChanged"), __instance)));
        Set("Lobby", new CSteamID(new AccountID_t(1), 0x40000, EUniverse.k_EUniversePublic, EAccountType.k_EAccountTypeChat)); // the game only checks that it looks like a lobby
        SteamNetworkingIPAddr address = Address();
        var options = SteamOptions();
        Set("ListenSocket", SteamNetworkingSockets.CreateListenSocketIP(ref address, options.Length, options));
        Set("JoiningGroup", SteamNetworkingSockets.CreatePollGroup());
        Set("FarmhandGroup", SteamNetworkingSockets.CreatePollGroup());
        return false;
    }

    private static bool ConnectByIp(object __instance)
    {
        SteamNetworkingIPAddr address = Address();
        var options = SteamOptions();
        AccessTools.Field(__instance.GetType(), "Connection").SetValue(__instance, SteamNetworkingSockets.ConnectByIPAddress(ref address, options.Length, options));
        return false;
    }

    private static SteamNetworkingIPAddr Address()
    {
        var address = new SteamNetworkingIPAddr();
        address.Clear();
        address.SetIPv4(0x7f000001, Port);
        return address;
    }

    /// <summary>The game's own options.</summary>
    private static SteamNetworkingConfigValue_t[] SteamOptions() => (SteamNetworkingConfigValue_t[])AccessTools.Method(Net + "Internal.SteamSocketUtils:GetNetworkingOptions").Invoke(null, null)!;

    /****
    ** Helpers
    ****/
    private static object CallMultiplayer(string method, object argument) => AccessTools.Method("StardewValley.Multiplayer:" + method).Invoke(AccessTools.Field(typeof(Game1), "multiplayer").GetValue(null), new[] { argument })!;

    private static void AddFriend(Farm farm)
    {
        farm.buildStructure("Cabin", new Vector2(60, 20), Game1.player, out var building, magicalConstruction: true, skipSafetyChecks: true);
        var cabin = (StardewValley.Locations.Cabin)building.GetIndoors();
        if (!cabin.HasOwner)
            cabin.CreateFarmhand();
        cabin.owner.Name = "Friend";
        cabin.owner.isCustomized.Value = true;
    }

    private static Func<bool> Wait(int ticks) => () => ticks-- <= 0;
    private static string Flag(string name) => Path.Combine(Dir, name);
    private static bool Told(string name) => File.Exists(Flag(name));
    private static void Tell(string name) => File.WriteAllText(Flag(name), "");

    private void Assert(string name, string expected, string actual) => this.Log(expected == actual ? $"PASS {name}: {actual}" : $"FAIL {name}\n  expected: {expected}\n  actual:   {actual}");
    private void Log(string text) => this.Monitor.Log($"{Role}: {text}", LogLevel.Info);
}
