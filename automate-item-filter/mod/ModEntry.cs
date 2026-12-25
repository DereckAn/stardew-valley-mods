using System;
using System.Collections;
using System.Reflection;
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

    public override void Entry(IModHelper helper)
    {
        this.Config = helper.ReadConfig<ModConfig>();
        helper.Events.Input.ButtonsChanged += this.OnButtonsChanged;

        helper.Events.GameLoop.GameLaunched += (_, _) =>
            helper.ModRegistry.GetApi<IAutomateAPI>(AutomateId)!.AddFactory(new FilteredBinFactory(this.Monitor));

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

    /// <summary>Warn if Automate's own bin is still on, since it sells everything and that can't be undone after the day ends.</summary>
    private void CheckAutomateSettings()
    {
        bool? enabled;
        int priority;
        try
        {
            (enabled, _) = this.GetAutomateSettings("MiniShippingBin");
            (_, priority) = this.GetAutomateSettings(FilteredBinMachine.TypeId);
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Can't check Automate's settings. Make sure its own mini shipping bin is disabled, or it will sell everything.\n{ex}", LogLevel.Warn);
            return;
        }

        if (enabled != false)
        {
            this.Monitor.Log("Automate's own mini shipping bin is still enabled, so it will sell EVERYTHING and ignore your rules. Disable MiniShippingBin in Automate's settings (see this mod's readme).", LogLevel.Error);
            Game1.addHUDMessage(new HUDMessage("Automate is ignoring your bin rules! See the SMAPI log.", HUDMessage.error_type));
        }
        if (priority >= 0)
            this.Monitor.Log($"Set a negative priority for {FilteredBinMachine.TypeId} in Automate's settings, or bins may take items before kegs and other machines do (see this mod's readme).", LogLevel.Warn);
    }

    /// <summary>Read a machine's settings from Automate's config. Its API doesn't expose them, so this uses reflection. It never changes them.</summary>
    private (bool? Enabled, int Priority) GetAutomateSettings(string machineId)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        object info = this.Helper.ModRegistry.Get(AutomateId)!;
        object mod = info.GetType().GetProperty("Mod", flags)!.GetValue(info)!;
        object config = mod.GetType().GetField("Config", flags)!.GetValue(mod)!;
        var overrides = (IDictionary)config.GetType().GetProperty("MachineOverrides", flags)!.GetValue(config)!;
        object? settings = overrides[machineId];
        return settings == null
            ? (null, 0)
            : ((bool)settings.GetType().GetProperty("Enabled")!.GetValue(settings)!, (int)settings.GetType().GetProperty("Priority")!.GetValue(settings)!);
    }
}
