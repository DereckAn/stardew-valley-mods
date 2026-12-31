using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;

namespace SmoothTractor;

/// <summary>Pictures of items that fly to the player, so it looks like every item is picked up on its own.</summary>
/// <remarks>They're only drawn on this player's screen. They aren't items, so they can't be picked up, saved or sent to other players.</remarks>
public class FlyingItems
{
    /// <summary>The most pictures at the same time.</summary>
    private const int Max = 150;

    private class Picture
    {
        public Item Item = null!;
        public Vector2 From;
        public int Age; // in ticks, and negative until it starts
        public int Duration;
        public int Hop;
    }

    private readonly PerScreen<List<Picture>> Pictures = new(() => new());

    /// <summary>The items that were stacked, and where the plant or stone was.</summary>
    private readonly List<(Item Item, Vector2 From)> Stacked = new();

    /// <summary>How many pictures are on the screen.</summary>
    public int Count => this.Pictures.Value.Count;

    public void Add(Item item, Vector2 from) => this.Stacked.Add((item, from));

    public void Clear() => this.Pictures.Value.Clear();

    /// <summary>Show some of the stacked items, spread evenly. Call this before the player picks up the real ones.</summary>
    public void Launch()
    {
        int count = Math.Min(this.Stacked.Count, Max - this.Count);
        var kinds = new List<(Item Item, int Room)>();
        for (int i = 0; i < count; i++)
        {
            var (item, from) = this.Stacked[(int)((long)i * this.Stacked.Count / count)];

            // only as many as fit in the bag, because the rest stays on the ground
            int kind = kinds.FindIndex(p => p.Item.canStackWith(item));
            if (kind < 0)
            {
                kind = kinds.Count;
                kinds.Add((item, GetRoom(item)));
            }
            if (kinds[kind].Room <= 0)
                continue;
            kinds[kind] = (kinds[kind].Item, kinds[kind].Room - 1);

            int distance = (int)Vector2.Distance(from, Target);
            this.Pictures.Value.Add(new Picture { Item = item, From = from, Age = -Game1.random.Next(15), Duration = 30 + Math.Min(40, distance / 30), Hop = Game1.random.Next(32, 128) });
        }
        this.Stacked.Clear();
    }

    public void Update() => this.Pictures.Value.RemoveAll(p => ++p.Age >= p.Duration);

    public void Draw(SpriteBatch batch)
    {
        foreach (Picture picture in this.Pictures.Value)
        {
            // hop out of the ground, then fly to the player faster and faster
            float progress = Math.Max(0, picture.Age) / (float)picture.Duration;
            Vector2 position = Vector2.Lerp(picture.From, Target, progress * progress * progress);
            position.Y -= picture.Hop * MathF.Sin(MathF.PI * progress);
            if (Utility.isOnScreen(position, 64))
                picture.Item.drawInMenu(batch, Game1.GlobalToLocal(Game1.viewport, position), 0.75f, 1, 1, StackDrawType.Hide, Color.White, drawShadow: false);
        }
    }

    /// <summary>The middle of the player, for the top left corner of a picture.</summary>
    private static Vector2 Target => Game1.player.getStandingPosition() - new Vector2(32, 64);

    private static int GetRoom(Item item) => Game1.player.Items.Sum(p => p == null ? item.maximumStackSize() : p.canStackWith(item) ? item.maximumStackSize() - p.Stack : 0);
}
