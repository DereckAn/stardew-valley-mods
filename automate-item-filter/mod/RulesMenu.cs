using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Objects;
using SObject = StardewValley.Object;

namespace AutomateItemFilter;

/// <summary>Edits the rules of one mini shipping bin. Changes are saved right away. The caller must hold the bin's lock, which also stops it from selling until the menu closes.</summary>
public class RulesMenu : IClickableMenu
{
    /// <summary>A rule in the list.</summary>
    /// <param name="Sample">An example of the item, used for the icon and to offer wider or narrower rules. Null for a saved category rule.</param>
    private record Row(BinRule Rule, Item? Sample)
    {
        public string Name { get; } = GetName(Rule, Sample);
    }

    /// <summary>The farm's mod data key which is set when only the host can edit rules. The game saves mod data with the farm and syncs it in co-op.</summary>
    private const string HostOnlyKey = "DereckAn.AutomateItemFilter/HostOnly";

    private const int VisibleRows = 4;
    private const int RowHeight = 64;
    private const int Pad = 32;
    private const int HintHeight = 72; // the game draws slot numbers just above the inventory

    private static readonly int[] Qualities = { SObject.lowQuality, SObject.medQuality, SObject.highQuality, SObject.bestQuality };

    // ponytail: fixed steps instead of typing a number, add a text box if someone needs an exact amount
    private static readonly int[] KeepSteps = { 0, 1, 5, 10, 20, 50, 100, 200, 500, 999, 2000, 5000 };

    private readonly Chest Bin;
    private readonly List<Row> Rows;
    private InventoryMenu Inventory = null!; // set in Layout
    private int Scroll;
    private string HoverText = "";

    public RulesMenu(Chest bin)
        : base(0, 0, 0, 0, showUpperRightCloseButton: true)
    {
        this.Bin = bin;

        BinRule[] rules;
        try
        {
            rules = BinRule.Parse(bin.modData.TryGetValue(BinRule.DataKey, out string data) ? data : null);
        }
        catch (System.Text.Json.JsonException)
        {
            rules = Array.Empty<BinRule>(); // already logged by the bin, and it isn't replaced unless the player adds a rule
        }
        this.Rows = rules.Select(rule => new Row(rule, GetSample(rule))).ToList();

        this.Layout();
        Game1.playSound("bigSelect");
    }

    /// <summary>Whether only the host can edit the rules of every bin on the farm.</summary>
    private static bool HostOnly
    {
        get => Game1.getFarm().modData.ContainsKey(HostOnlyKey);
        set
        {
            if (value)
                Game1.getFarm().modData[HostOnlyKey] = "true";
            else
                Game1.getFarm().modData.Remove(HostOnlyKey);
        }
    }

    /// <summary>Whether this player can edit rules. The host can change it while the menu is open.</summary>
    private static bool CanEdit => Context.IsMainPlayer || !HostOnly;

    /****
    ** Layout
    ****/
    private void Layout()
    {
        int slots = Math.Max(36, Game1.player.MaxItems); // some mods add a fourth row
        int inventoryRows = slots / 12;

        this.width = 928;
        this.height = Pad * 2 + 56 + VisibleRows * RowHeight + HintHeight + inventoryRows * 68;
        this.xPositionOnScreen = (Game1.uiViewport.Width - this.width) / 2;
        this.yPositionOnScreen = Math.Max(0, (Game1.uiViewport.Height - this.height) / 2);
        this.initializeUpperRightCloseButton();
        this.Inventory = new InventoryMenu(this.xPositionOnScreen + (this.width - 12 * 64) / 2, this.RowsTop + VisibleRows * RowHeight + HintHeight, playerInventory: true, highlightMethod: item => CanEdit && item != null && item.canBeShipped(), capacity: slots, rows: inventoryRows);
    }

    private int RowsTop => this.yPositionOnScreen + Pad + 56;
    private Rectangle Area(int slot, int x, int width, int height = 48) => new(this.xPositionOnScreen + Pad + x, this.RowsTop + slot * RowHeight + (RowHeight - height) / 2, width, height);
    private Rectangle NameArea(int slot) => this.Area(slot, 64, 312);
    private Rectangle QualityArea(int slot) => this.Area(slot, 384, 168);
    private Rectangle LessArea(int slot) => this.Area(slot, 568, 40, 40);
    private Rectangle KeepArea(int slot) => this.Area(slot, 608, 144);
    private Rectangle MoreArea(int slot) => this.Area(slot, 752, 40, 40);
    private Rectangle RemoveArea(int slot) => this.Area(slot, 816, 48);
    private Rectangle AccessArea => new(this.xPositionOnScreen + this.width - Pad - 128 - 312, this.yPositionOnScreen + Pad, 312, 48);
    private Rectangle ScrollUpArea => new(this.xPositionOnScreen + this.width - Pad - 104, this.yPositionOnScreen + Pad, 44, 48);
    private Rectangle ScrollDownArea => new(this.xPositionOnScreen + this.width - Pad - 48, this.yPositionOnScreen + Pad, 44, 48);
    private int MaxScroll => Math.Max(0, this.Rows.Count - VisibleRows);

    public override void gameWindowSizeChanged(Rectangle oldBounds, Rectangle newBounds) => this.Layout();

    /// <summary>Let a controller move the cursor freely.</summary>
    public override bool overrideSnappyMenuCursorMovementBan() => true;

    /****
    ** Input
    ****/
    public override void receiveLeftClick(int x, int y, bool playSound = true)
    {
        base.receiveLeftClick(x, y, playSound);

        if (this.ScrollUpArea.Contains(x, y))
            this.receiveScrollWheelAction(1);
        else if (this.ScrollDownArea.Contains(x, y))
            this.receiveScrollWheelAction(-1);
        else if (Context.IsMainPlayer && this.AccessArea.Contains(x, y))
        {
            HostOnly = !HostOnly;
            Game1.playSound("smallSelect");
        }
        else if (!CanEdit)
            return;
        else if (this.Inventory.getItemAt(x, y) is { } item)
            this.Add(item);
        else
        {
            for (int slot = 0; slot < VisibleRows && this.Scroll + slot < this.Rows.Count; slot++)
            {
                int index = this.Scroll + slot;
                Row row = this.Rows[index];
                BinRule rule = row.Rule;

                if (this.NameArea(slot).Contains(x, y))
                    this.Change(index, GetNextScope(row));
                else if (this.QualityArea(slot).Contains(x, y))
                    this.Change(index, rule with { MinQuality = Qualities.FirstOrDefault(p => p > rule.MinQuality) });
                else if (this.LessArea(slot).Contains(x, y))
                    this.Change(index, rule with { Keep = KeepSteps.LastOrDefault(p => p < rule.Keep) });
                else if (this.MoreArea(slot).Contains(x, y))
                    this.Change(index, rule with { Keep = KeepSteps.FirstOrDefault(p => p > rule.Keep, rule.Keep) });
                else if (this.RemoveArea(slot).Contains(x, y))
                    this.Change(index, null);
                else
                    continue;
                break;
            }
        }
    }

    public override void receiveScrollWheelAction(int direction)
    {
        int scroll = Math.Clamp(this.Scroll - Math.Sign(direction), 0, this.MaxScroll);
        if (scroll != this.Scroll)
            Game1.playSound("shiny4");
        this.Scroll = scroll;
    }

    public override void performHoverAction(int x, int y)
    {
        base.performHoverAction(x, y);
        this.HoverText = "";

        if (!CanEdit)
            return;
        if (Context.IsMainPlayer && this.AccessArea.Contains(x, y))
            this.HoverText = "Who can edit the rules of every bin on this farm";
        if (this.Inventory.getItemAt(x, y) is { } item)
            this.HoverText = item.canBeShipped() ? $"Sell {item.DisplayName}" : $"{item.DisplayName} can't be sold in a bin";

        for (int slot = 0; slot < VisibleRows && this.Scroll + slot < this.Rows.Count; slot++)
        {
            Row row = this.Rows[this.Scroll + slot];
            if (this.NameArea(slot).Contains(x, y))
                this.HoverText = GetNextScope(row) == row.Rule ? row.Name : $"{row.Name}\nClick to change to: {GetName(GetNextScope(row), row.Sample)}";
            else if (this.QualityArea(slot).Contains(x, y))
                this.HoverText = "Lowest quality to sell";
            else if (this.LessArea(slot).Contains(x, y) || this.KeepArea(slot).Contains(x, y) || this.MoreArea(slot).Contains(x, y))
                this.HoverText = "How many to keep in the connected chests";
            else if (this.RemoveArea(slot).Contains(x, y))
                this.HoverText = "Remove this rule";
        }
    }

    /****
    ** Rules
    ****/
    private void Add(Item item)
    {
        BinRule rule = new(item.QualifiedItemId, GetFlavor(item));
        if (!item.canBeShipped() || this.Rows.Any(p => p.Rule with { MinQuality = 0, Keep = 0 } == rule))
        {
            Game1.playSound("cancel");
            return;
        }

        this.Rows.Add(new Row(rule, item.getOne()));
        this.Scroll = this.MaxScroll;
        this.Save("coin");
    }

    /// <summary>Replace a rule, or remove it if <paramref name="rule"/> is null.</summary>
    private void Change(int index, BinRule? rule)
    {
        if (rule == null)
        {
            this.Rows.RemoveAt(index);
            this.Scroll = Math.Min(this.Scroll, this.MaxScroll);
            this.Save("trashcan");
        }
        else if (rule != this.Rows[index].Rule)
        {
            this.Rows[index] = new Row(rule, this.Rows[index].Sample);
            this.Save("smallSelect");
        }
    }

    private void Save(string sound)
    {
        BinRule.Save(this.Bin, this.Rows.Select(p => p.Rule).ToArray());
        Game1.playSound(sound);
    }

    /// <summary>Cycle through this flavor, any flavor, and the whole category, skipping what doesn't apply.</summary>
    private static BinRule GetNextScope(Row row)
    {
        if (row.Sample is not { } item)
            return row.Rule;

        List<BinRule> scopes = new();
        if (GetFlavor(item) is { } flavor)
            scopes.Add(row.Rule with { Item = item.QualifiedItemId, Flavor = flavor, Category = null });
        scopes.Add(row.Rule with { Item = item.QualifiedItemId, Flavor = null, Category = null });
        if (GetCategoryName(item.Category) != "")
            scopes.Add(row.Rule with { Item = null, Flavor = null, Category = item.Category });

        return scopes[(scopes.IndexOf(row.Rule) + 1) % scopes.Count];
    }

    private static string? GetFlavor(Item item) => (item as SObject)?.preservedParentSheetIndex.Value is { Length: > 0 } flavor ? flavor : null;

    private static string GetCategoryName(int category) => category == 0 ? "" : SObject.GetCategoryDisplayName(category) ?? "";

    private static string GetName(BinRule rule, Item? sample)
    {
        if (rule.Item == null)
            return rule.Category is { } category ? $"All {GetCategoryName(category)}" : "???";

        string name = ItemRegistry.GetDataOrErrorItem(rule.Item).DisplayName;
        if (rule.Flavor == null)
            return (sample != null && GetFlavor(sample) != null) || CreateFlavored(rule.Item, "24") != null ? $"Any {name}" : name;

        return sample != null && GetFlavor(sample) == rule.Flavor && sample.DisplayName != name
            ? sample.DisplayName
            : $"{name} ({ItemRegistry.GetDataOrErrorItem("(O)" + rule.Flavor).DisplayName})";
    }

    /// <summary>Rebuild an example item for a saved rule.</summary>
    private static Item? GetSample(BinRule rule)
    {
        if (rule.Item == null)
            return null;
        if (rule.Flavor != null && CreateFlavored(rule.Item, rule.Flavor) is { } flavored)
            return flavored;

        Item sample = ItemRegistry.Create(rule.Item);
        if (sample is SObject obj)
            obj.preservedParentSheetIndex.Value = rule.Flavor;
        return sample;
    }

    /// <summary>Create a vanilla flavored item, or null if the item doesn't have flavors.</summary>
    private static SObject? CreateFlavored(string itemId, string flavor)
    {
        if (flavor == "-1") // wild honey
            return ItemRegistry.GetObjectTypeDefinition().CreateFlavoredHoney(null) is { } honey && honey.QualifiedItemId == itemId ? honey : null;
        if (!ItemRegistry.Exists("(O)" + flavor))
            return null;

        SObject ingredient = ItemRegistry.Create<SObject>("(O)" + flavor);
        return Enum.GetValues<SObject.PreserveType>()
            .Select(type => ItemRegistry.GetObjectTypeDefinition().CreateFlavoredItem(type, ingredient))
            .FirstOrDefault(item => item?.QualifiedItemId == itemId);
    }

    /****
    ** Closing
    ****/
    protected override void cleanupBeforeExit()
    {
        this.Bin.GetMutex().ReleaseLock();
        base.cleanupBeforeExit();
    }

    public override void emergencyShutDown()
    {
        this.Bin.GetMutex().ReleaseLock();
        base.emergencyShutDown();
    }

    /****
    ** Drawing
    ****/
    public override void draw(SpriteBatch b)
    {
        if (!Game1.options.showClearBackgrounds)
            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.uiViewport.Width, Game1.uiViewport.Height), Color.Black * 0.6f);

        drawTextureBox(b, this.xPositionOnScreen, this.yPositionOnScreen, this.width, this.height, Color.White);
        Utility.drawTextWithShadow(b, "This bin sells", Game1.dialogueFont, new Vector2(this.xPositionOnScreen + Pad, this.yPositionOnScreen + Pad), Game1.textColor);
        if (Context.IsMainPlayer)
            this.DrawButton(b, this.AccessArea, HostOnly ? "Only the host can edit" : "Everyone can edit");

        if (this.Rows.Count == 0)
            Utility.drawTextWithShadow(b, CanEdit ? "Nothing yet. Click an item below to sell it." : "Nothing yet.", Game1.smallFont, new Vector2(this.xPositionOnScreen + Pad, this.RowsTop + 16), Game1.textColor);
        for (int slot = 0; slot < VisibleRows && this.Scroll + slot < this.Rows.Count; slot++)
            this.DrawRow(b, slot, this.Rows[this.Scroll + slot]);

        if (this.MaxScroll > 0)
        {
            b.Draw(Game1.mouseCursors, this.ScrollUpArea, new Rectangle(421, 459, 11, 12), Color.White * (this.Scroll > 0 ? 1f : 0.3f));
            b.Draw(Game1.mouseCursors, this.ScrollDownArea, new Rectangle(421, 472, 11, 12), Color.White * (this.Scroll < this.MaxScroll ? 1f : 0.3f));
        }

        Utility.drawTextWithShadow(b, CanEdit ? "Click an item to add it. Anything not listed stays in the chests." : "Only the host can edit the rules on this farm.", Game1.smallFont, new Vector2(this.Inventory.xPositionOnScreen, this.Inventory.yPositionOnScreen - 60), Game1.textColor);
        this.Inventory.draw(b);

        base.draw(b);
        if (this.HoverText != "")
            drawHoverText(b, this.HoverText, Game1.smallFont);
        this.drawMouse(b);
    }

    private void DrawRow(SpriteBatch b, int slot, Row row)
    {
        BinRule rule = row.Rule;
        row.Sample?.drawInMenu(b, new Vector2(this.xPositionOnScreen + Pad - 4, this.RowsTop + slot * RowHeight), 0.75f, 1f, 0.9f, StackDrawType.Hide);

        this.DrawButton(b, this.NameArea(slot), row.Name);

        // quality
        Rectangle quality = this.QualityArea(slot);
        this.DrawButton(b, quality, rule.MinQuality == 0 ? "Any quality" : "");
        if (rule.MinQuality > 0)
        {
            Rectangle star = rule.MinQuality >= SObject.bestQuality ? new Rectangle(346, 392, 8, 8) : new Rectangle(338 + (rule.MinQuality - 1) * 8, 400, 8, 8);
            b.Draw(Game1.mouseCursors, new Rectangle(quality.X + 60, quality.Y + 12, 24, 24), star, Color.White);
            if (rule.MinQuality < SObject.bestQuality)
                Utility.drawTextWithShadow(b, "+", Game1.smallFont, new Vector2(quality.X + 92, quality.Y + 8), Game1.textColor);
        }

        // keep
        DrawCentered(b, this.KeepArea(slot), $"Keep {rule.Keep}");
        if (!CanEdit)
            return;
        b.Draw(Game1.mouseCursors, this.LessArea(slot), new Rectangle(177, 345, 7, 8), Color.White * (rule.Keep > 0 ? 1f : 0.3f));
        b.Draw(Game1.mouseCursors, this.MoreArea(slot), new Rectangle(184, 345, 7, 8), Color.White * (rule.Keep < KeepSteps[^1] ? 1f : 0.3f));

        // remove
        b.Draw(Game1.mouseCursors, this.RemoveArea(slot), new Rectangle(337, 494, 12, 12), Color.White);
    }

    private void DrawButton(SpriteBatch b, Rectangle area, string text)
    {
        bool hovered = CanEdit && area.Contains(Game1.getMouseX(true), Game1.getMouseY(true));
        drawTextureBox(b, Game1.mouseCursors, new Rectangle(432, 439, 9, 9), area.X, area.Y, area.Width, area.Height, hovered ? Color.Wheat : Color.White, 4f, drawShadow: false);
        DrawCentered(b, area, text);
    }

    private static void DrawCentered(SpriteBatch b, Rectangle area, string text)
    {
        while (text.Length > 4 && Game1.smallFont.MeasureString(text).X > area.Width - 24)
            text = text.TrimEnd('.')[..^1] + "...";
        Vector2 size = Game1.smallFont.MeasureString(text);
        Utility.drawTextWithShadow(b, text, Game1.smallFont, new Vector2(area.Center.X - (int)size.X / 2, area.Center.Y - (int)size.Y / 2 + 2), Game1.textColor);
    }
}
