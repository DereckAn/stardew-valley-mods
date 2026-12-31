using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Network;
using Steamworks;
using Constants = StardewModdingAPI.Constants;
using GameServer = StardewValley.Network.GameServer;
using SObject = StardewValley.Object;

/// <summary>Joins a host and a friend through the game's own Steam code, but by IP on this computer, so there's no lobby and one Steam account is enough.</summary>
public class TestDriver : Mod
{
    private const string Net = "StardewValley.SDKs.Steam.";
    private static readonly string Role = Environment.GetEnvironmentVariable("TEST_ROLE") ?? "";
    private static readonly string Test = Environment.GetEnvironmentVariable("TEST_NAME") ?? "";
    private static readonly string Dir = Environment.GetEnvironmentVariable("TEST_DIR") ?? "";
    private static readonly ushort Port = ushort.Parse(Environment.GetEnvironmentVariable("TEST_PORT") ?? "0");
    private static readonly bool KeepFarm = Environment.GetEnvironmentVariable("TEST_KEEP_FARM") == "1";

    private IEnumerator<Func<bool>>? Script;
    private Func<bool>? Ready;
    private int Ticks;
    private string Status = "";

    public override void Entry(IModHelper helper)
    {
        if (Role == "")
            return; // never touch a farm unless run.sh started the game

        var harmony = new Harmony("DereckAn.BigFarmJoin.Tests");
        harmony.Patch(AccessTools.Method(typeof(Options), nameof(Options.setToDefaults)), postfix: new HarmonyMethod(typeof(TestDriver), nameof(DontPause)));
        harmony.Patch(AccessTools.Method(Net + "SteamNetServer:initialize"), prefix: new HarmonyMethod(typeof(TestDriver), nameof(ListenByIp)));
        harmony.Patch(AccessTools.Method(Net + "SteamNetClient:ConnectImplSteam"), prefix: new HarmonyMethod(typeof(TestDriver), nameof(ConnectByIp)));
        harmony.Patch(AccessTools.Method(Net + "SteamNetClient:getUserID"), prefix: new HarmonyMethod(typeof(TestDriver), nameof(NoUserId)));
        helper.Events.GameLoop.GameLaunched += (_, _) => DontPause(Game1.options);
        helper.Events.GameLoop.UpdateTicked += (_, _) => this.Tick();
    }

    private static void DontPause(Options __instance) => __instance.pauseWhenOutOfFocus = false;

    /// <summary>Skip the GOG user ID: only one game at a time can sign in with the same Steam account.</summary>
    private static bool NoUserId(ref string __result)
    {
        __result = "";
        return false;
    }

    private void Tick()
    {
        try
        {
            if (TitleMenu.subMenu is FarmhandMenu { client.connectionMessage: { } status } && status != this.Status)
                this.Log($"status: {this.Status = status}");
            this.Script ??= (Role == "host" ? this.Host() : this.Guest()).GetEnumerator();
            if (this.Ready != null && !this.Ready())
            {
                if (Told("host failed") || Told("guest failed"))
                    throw new Exception("the other game failed");
                if (++this.Ticks > 60 * (KeepFarm ? 150 : 40))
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
    ** Scripts: each step waits until the returned check is true
    ****/
    private IEnumerable<Func<bool>> Host()
    {
        yield return () => Game1.activeClickableMenu is TitleMenu;
        SaveGame.Load(Path.GetFileName(Directory.GetDirectories(Constants.SavesPath).Single()));
        Game1.exitActiveMenu();
        yield return () => Context.IsWorldReady;
        yield return Wait(30);
        Farm farm = Game1.getFarm();
        if (!KeepFarm)
        {
            AddFriend(farm);
            for (int i = 0; i < (Test == "small" ? 5 : 1500); i++) // about 1.5 MB, which can't be compressed
                farm.objects[new Vector2(1000 + i, 1000)] = new SObject("390", 1) { modData = { ["test"] = RandomText(750) } };
        }

        Game1.multiplayerMode = 2; // hosting
        var server = new GameServer(true);
        var servers = (IList)AccessTools.Field(typeof(GameServer), "servers").GetValue(server)!;
        servers.Clear();
        servers.Add(CallMultiplayer("InitServer", Activator.CreateInstance(AccessTools.TypeByName(Net + "SteamNetServer"), server)!));
        Game1.server = server;
        server.startServer();
        Tell("hosting");

        yield return () => Told("picked");
        if (Test is "both" or "small")
        {
            yield return () => Told("joined");
            this.Assert("the friend has the same farm", Hash(farm), File.ReadAllText(Flag("joined")));
            if (Test == "both")
            {
                yield return () => Told("sent") && farm.objects.ContainsKey(new Vector2(1000, 2000));
                this.Assert("a big change from the friend arrives", Hash(farm), File.ReadAllText(Flag("sent")));
            }
            foreach (var step in this.Sleep())
                yield return step;
            yield return () => Told("guest is done");
            this.Assert("the friend is still connected", "1", Game1.getOnlineFarmers().Count(p => p != Game1.player).ToString());
        }
        else
        {
            yield return Wait(60 * 5);
            this.Assert("the friend can't join", "0", Game1.getOnlineFarmers().Count(p => p != Game1.player).ToString());
            this.Assert("messages", Test == "warn" ? "Friend can't join: this farm is too big for Steam. They need the Big Farm Join mod too." : "", string.Join(", ", Game1.hudMessages.Select(p => p.message).Where(p => p.Contains("Steam"))));
        }
        Tell("host is done");
        yield return Wait(30);
    }

    private IEnumerable<Func<bool>> Guest()
    {
        yield return () => Game1.activeClickableMenu is TitleMenu && Told("hosting");
        object steam = Activator.CreateInstance(AccessTools.TypeByName(Net + "SteamNetClient"), default(CSteamID))!;
        var menu = new FarmhandMenu((Client)CallMultiplayer("InitClient", steam)); // SMAPI adds its part of the connection here
        TitleMenu.subMenu = menu;
        IList Slots() => (IList)AccessTools.Property(typeof(LoadGameMenu), "MenuSlots").GetValue(menu)!;
        yield return () => Slots().Count > 0;
        ((LoadGameMenu.MenuSlot)Slots()[0]!).Activate();
        Tell("picked");

        if (Test is "both" or "small")
        {
            var time = System.Diagnostics.Stopwatch.StartNew();
            yield return () => Context.IsWorldReady;
            this.Log($"joined in {time.Elapsed.TotalSeconds:0.0}s");
            Game1.warpFarmer("Farm", 64, 15, false);
            yield return () => Game1.currentLocation is Farm && !Game1.isWarping;
            yield return Wait(30);
            Tell("joined", Hash(Game1.getFarm()));
            if (Test == "both")
            {
                yield return Wait(60);
                Game1.getFarm().objects[new Vector2(1000, 2000)] = new SObject("390", 1) { modData = { ["test"] = RandomText(700_000) } };
                Tell("sent", Hash(Game1.getFarm()));
            }
            foreach (var step in this.Sleep())
                yield return step;
            Tell("guest is done");
        }
        yield return () => Told("host is done");
    }

    /// <summary>End the day, which both players have to do.</summary>
    private IEnumerable<Func<bool>> Sleep()
    {
        yield return Wait(120);
        int day = Game1.dayOfMonth;
        bool started = false;
        this.Helper.Events.GameLoop.DayStarted += (_, _) => started = true;
        Game1.netReady.SetLocalReady("sleep", true);
        yield return () => Game1.netReady.IsReady("sleep");
        Game1.player.isInBed.Value = true;
        Game1.NewDay(0);
        yield return () => started;
        yield return Wait(120);
        this.Assert("slept until the next day", (day % 28 + 1).ToString(), Game1.dayOfMonth.ToString());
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

    /// <summary>The game's own options, with the mod's change if it's installed.</summary>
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

    private static string RandomText(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));

    /// <summary>Sums up every object on the farm, to compare both players' farms.</summary>
    private static string Hash(Farm farm)
    {
        var objects = farm.objects.Pairs.OrderBy(p => p.Key.X).ThenBy(p => p.Key.Y).Select(p => $"{p.Key} {p.Value.QualifiedItemId} {p.Value.Stack} {p.Value.heldObject.Value?.QualifiedItemId} {string.Join(",", p.Value.modData.Pairs.OrderBy(m => m.Key).Select(m => m.Key + m.Value))}").ToList();
        return $"{objects.Count} objects {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", objects))))[..16]}";
    }

    private static Func<bool> Wait(int ticks) => () => ticks-- <= 0;
    private static string Flag(string name) => Path.Combine(Dir, name);
    private static bool Told(string name) => File.Exists(Flag(name));
    private static void Tell(string name, string text = "")
    {
        File.WriteAllText(Flag(name) + ".tmp", text);
        File.Move(Flag(name) + ".tmp", Flag(name));
    }

    private void Assert(string name, string expected, string actual) => this.Log(expected == actual ? $"PASS {name}: {actual}" : $"FAIL {name}\n  expected: {expected}\n  actual:   {actual}");
    private void Log(string text) => this.Monitor.Log($"{Role}: {text}", LogLevel.Info);
}
