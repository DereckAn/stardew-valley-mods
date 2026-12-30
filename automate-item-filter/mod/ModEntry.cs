using System;
using System.Reflection;
using HarmonyLib;
using Pathoschild.Stardew.Automate;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Objects;
using SObject = StardewValley.Object;

namespace AutomateItemFilter;

public class ModConfig
{
    /// <summary>The key which opens the rules of the bin under the cursor, or the one the player is facing.</summary>
    public KeybindList EditRules { get; set; } = KeybindList.Parse("R");
}

public class ModEntry : Mod
{
    private ModConfig Config = null!; // set in Entry

    private const string AutomateId = "Pathoschild.Automate";

    /// <summary>The ID of Automate's own mini shipping bin.</summary>
    private const string AutomateBinId = "MiniShippingBin";

    /// <summary>What Automate should read for its own bin and for this mod's bin.</summary>
    private static object? AutomateBinSettings, FilteredBinSettings;

    public override void Entry(IModHelper helper)
    {
        this.Config = helper.ReadConfig<ModConfig>();
        helper.Events.Input.ButtonsChanged += this.OnButtonsChanged;

        helper.Events.GameLoop.GameLaunched += (_, _) =>
        {
            helper.ModRegistry.GetApi<IAutomateAPI>(AutomateId)!.AddFactory(new FilteredBinFactory(this.Monitor));
            this.ReplaceAutomateBin();
        };

        helper.Events.GameLoop.DayStarted += (_, _) =>
        {
            if (Context.IsMainPlayer) // Automate only runs for the host
                this.CheckAutomateSettings();
        };
    }

    private void OnButtonsChanged(object? sender, ButtonsChangedEventArgs e)
    {
        if (!Context.IsWorldReady || !this.Config.EditRules.JustPressed())
            return;

        if (Game1.activeClickableMenu is RulesMenu menu)
            menu.exitThisMenu();
        else if (Context.IsPlayerFree && this.FindBin(e.Cursor) is { } bin)
        {
            // the lock stops two players from editing at once, and stops the bin from selling with half-finished rules
            bin.GetMutex().RequestLock(
                () => Game1.activeClickableMenu = new RulesMenu(bin),
                () => Game1.addHUDMessage(new HUDMessage("Someone else is using this bin.", HUDMessage.error_type))
            );
        }
    }

    private Chest? FindBin(ICursorPosition cursor)
    {
        // the bin is drawn one tile taller than the tile it's on
        Vector2 facing = Utility.getTranslatedVector2(Game1.player.Tile, Game1.player.FacingDirection, 1);
        foreach (Vector2 tile in new[] { cursor.Tile, cursor.Tile + new Vector2(0, 1), facing })
        {
            if (Game1.currentLocation.objects.TryGetValue(tile, out SObject obj) && obj is Chest { SpecialChestType: Chest.SpecialChestTypes.MiniShippingBin } bin)
                return bin;
        }
        return null;
    }

    /// <summary>Turn off Automate's own mini shipping bin while the game runs, so this mod's bin is used instead.</summary>
    /// <remarks>Automate always prefers its own bin and its API can't turn it off, so this answers for the bin when Automate reads its settings. Nothing is saved, so Automate's bin works again when this mod is removed.</remarks>
    private void ReplaceAutomateBin()
    {
        try
        {
            MethodInfo method = AccessTools.Method("Pathoschild.Stardew.Automate.Framework.MachineManager:GetMachineOverride") ?? throw new MissingMethodException("Automate's GetMachineOverride method wasn't found.");
            AutomateBinSettings = CreateSettings(method.ReturnType, enabled: false, priority: 0);
            FilteredBinSettings = CreateSettings(method.ReturnType, enabled: true, priority: -2);
            new Harmony("DereckAn.AutomateItemFilter").Patch(method, postfix: new HarmonyMethod(typeof(ModEntry), nameof(AfterGetMachineOverride)));
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Can't turn off Automate's own mini shipping bin. This mod may need an update.\n{ex}", LogLevel.Error);
        }
    }

    private static object CreateSettings(Type type, bool enabled, int priority)
    {
        object settings = Activator.CreateInstance(type)!;
        type.GetProperty("Enabled")!.SetValue(settings, enabled);
        type.GetProperty("Priority")!.SetValue(settings, priority);
        return settings;
    }

    private static void AfterGetMachineOverride(string id, ref object? __result)
    {
        if (id == AutomateBinId)
            __result = AutomateBinSettings;
        else if (id == FilteredBinMachine.TypeId)
            __result ??= FilteredBinSettings; // the player can still choose another priority
    }

    /// <summary>Warn if Automate's own bin is still on, since it sells everything and that can't be undone after the day ends.</summary>
    private void CheckAutomateSettings()
    {
        bool? enabled;
        int priority;
        try
        {
            (enabled, _) = this.GetAutomateSettings(AutomateBinId);
            (_, priority) = this.GetAutomateSettings(FilteredBinMachine.TypeId);
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Can't check Automate's settings, so its own mini shipping bin may sell EVERYTHING. Look for an update of this mod.\n{ex}", LogLevel.Error);
            Game1.addHUDMessage(new HUDMessage("Automate may ignore your bin rules! See the SMAPI log.", HUDMessage.error_type));
            return;
        }

        if (enabled != false)
        {
            this.Monitor.Log("Automate's own mini shipping bin is still enabled, so it will sell EVERYTHING and ignore your rules. Disable MiniShippingBin in Automate's settings, and look for an update of this mod.", LogLevel.Error);
            Game1.addHUDMessage(new HUDMessage("Automate is ignoring your bin rules! See the SMAPI log.", HUDMessage.error_type));
        }
        if (priority >= 0)
            this.Monitor.Log($"Set a negative priority for {FilteredBinMachine.TypeId} in Automate's settings, or bins may take items before kegs and other machines do.", LogLevel.Warn);
    }

    /// <summary>Get a machine's settings the way Automate reads them. Its API doesn't expose them, so this uses reflection.</summary>
    private (bool? Enabled, int Priority) GetAutomateSettings(string machineId)
    {
        object info = this.Helper.ModRegistry.Get(AutomateId)!;
        object mod = AccessTools.Property(info.GetType(), "Mod").GetValue(info)!;
        object manager = AccessTools.Field(mod.GetType(), "MachineManager").GetValue(mod)!;
        object? settings = AccessTools.Method(manager.GetType(), "GetMachineOverride").Invoke(manager, new object[] { machineId });
        return settings == null
            ? (null, 0)
            : ((bool)AccessTools.Property(settings.GetType(), "Enabled").GetValue(settings)!, (int)AccessTools.Property(settings.GetType(), "Priority").GetValue(settings)!);
    }
}
