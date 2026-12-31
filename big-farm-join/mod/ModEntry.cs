using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using HarmonyLib;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Network;
using StardewValley.Network.Compress;
using Steamworks;

namespace BigFarmJoin;

/// <summary>Sends messages that are too big for Steam in pieces, and puts them together on the other side.</summary>
/// <remarks>The game sends a whole farm as one message. Steam refuses messages over 512 KB, and then the game disconnects the player.</remarks>
public class ModEntry : Mod
{
    private const string ModId = "DereckAn.BigFarmJoin";

    /// <summary>Steam's limit for one message, in bytes.</summary>
    private const int SteamLimit = 512 * 1024;

    /// <summary>The most bytes that can wait to be sent, and the biggest message to put together.</summary>
    private const int MaxTotal = 64 * 1024 * 1024;

    private const int PieceSize = 128 * 1024;

    /// <summary>The message type for a piece. The game ignores types it doesn't know. Never change it, because both players need the same one.</summary>
    private const byte PieceType = 186;

    private static ModEntry Instance = null!;

    /// <summary>The player the host is sending to, or null if unknown.</summary>
    private static long? SendingTo;

    private static INetCompression Compression = null!;

    /// <summary>The incomplete message from each connection.</summary>
    private static readonly Dictionary<HSteamNetConnection, MemoryStream> Incomplete = new();

    public override void Entry(IModHelper helper)
    {
        Instance = this;
        var harmony = new Harmony(ModId);
        try
        {
            const string utils = "StardewValley.SDKs.Steam.Internal.SteamSocketUtils", server = "StardewValley.SDKs.Steam.SteamNetServer";
            HarmonyMethod Patch(string name) => new(typeof(ModEntry), name);

            Compression = helper.Reflection.GetField<INetCompression>(typeof(Program), "netCompression").GetValue();
            harmony.Patch(AccessTools.Method($"{utils}:GetNetworkingOptions"), postfix: Patch(nameof(RaiseSendBuffer)));
            harmony.Patch(AccessTools.Method($"{utils}:ProcessSteamMessage"), postfix: Patch(nameof(Receive)));
            harmony.Patch(AccessTools.Method($"{utils}:CloseConnection"), prefix: Patch(nameof(Forget)));
            harmony.Patch(AccessTools.Method($"{server}:sendMessage", new[] { typeof(long), typeof(OutgoingMessage) }), prefix: Patch(nameof(BeforeSend)), finalizer: Patch(nameof(AfterSend)));
            harmony.Patch(AccessTools.Method($"{utils}:SendMessage"), transpiler: Patch(nameof(ReplaceSend)));
        }
        catch (Exception ex)
        {
            harmony.UnpatchAll(harmony.Id);
            this.Monitor.Log($"This mod doesn't work with this version of the game, so very large farms can't be joined through Steam. Everything else works like without the mod.\n{ex}", LogLevel.Error);
        }
    }

    /// <summary>Let a whole farm wait to be sent. The game allows 1 MB, and disconnects the player when there's more.</summary>
    private static void RaiseSendBuffer(SteamNetworkingConfigValue_t[] __result)
    {
        for (int i = 0; i < __result.Length; i++)
        {
            if (__result[i].m_eValue == ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendBufferSize)
                __result[i].m_val.m_int32 = MaxTotal;
        }
    }

    private static void BeforeSend(long __0) => SendingTo = __0;
    private static void AfterSend() => SendingTo = null;
    private static void Forget(HSteamNetConnection __0) => Incomplete.Remove(__0);

    private static IEnumerable<CodeInstruction> ReplaceSend(IEnumerable<CodeInstruction> instructions)
    {
        var from = AccessTools.Method(typeof(SteamNetworkingSockets), nameof(SteamNetworkingSockets.SendMessageToConnection));
        var code = instructions.ToList();
        code.Single(p => p.Calls(from)).operand = AccessTools.Method(typeof(ModEntry), nameof(Send));
        return code;
    }

    /// <summary>Send a message like the game does, in pieces if it's too big.</summary>
    private static EResult Send(HSteamNetConnection connection, IntPtr data, uint size, int flags, out long messageNumber)
    {
        if (size <= SteamLimit || size > MaxTotal || !OtherPlayerHasMod())
        {
            EResult result = SteamNetworkingSockets.SendMessageToConnection(connection, data, size, flags, out messageNumber);
            if (size > SteamLimit)
                Instance.WarnTooBig(size);
            return result;
        }

        messageNumber = 0;
        Instance.Monitor.Log($"Sending {size:N0} bytes in pieces.");
        for (int offset = 0; offset < size; offset += PieceSize)
        {
            byte[] bytes = new byte[Math.Min(PieceSize, (int)size - offset)];
            Marshal.Copy(data + offset, bytes, 0, bytes.Length);

            // the game's own message format: type, player, length, content
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(PieceType);
            writer.Write(0L);
            writer.Write(8 + bytes.Length);
            writer.Write((int)size);
            writer.Write(offset);
            writer.Write(bytes);

            EResult result = SendBytes(connection, stream.ToArray(), flags, out messageNumber);
            if (result != EResult.k_EResultOK)
                return result; // the game logs it and disconnects
        }
        return EResult.k_EResultOK;
    }

    private static EResult SendBytes(HSteamNetConnection connection, byte[] bytes, int flags, out long messageNumber)
    {
        GCHandle handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            return SteamNetworkingSockets.SendMessageToConnection(connection, handle.AddrOfPinnedObject(), (uint)bytes.Length, flags, out messageNumber);
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>Add a piece to its message. After the last one, the game gets the whole message instead of the piece.</summary>
    private static void Receive(IncomingMessage __1, HSteamNetConnection __2)
    {
        if (__1.MessageType != PieceType)
            return;

        int total = __1.Reader.ReadInt32(), offset = __1.Reader.ReadInt32();
        byte[] bytes = __1.Reader.ReadBytes(PieceSize);
        if (offset == 0)
            Incomplete[__2] = new MemoryStream();
        if (!Incomplete.TryGetValue(__2, out MemoryStream? message) || message.Length != offset || total > MaxTotal || offset + bytes.Length > total)
        {
            Incomplete.Remove(__2);
            Instance.Monitor.Log("Ignored a piece of a message that doesn't fit with the others.", LogLevel.Warn);
            return;
        }

        message.Write(bytes);
        if (TitleMenu.subMenu is FarmhandMenu { client: { } client }) // the friend is joining
            client.connectionMessage = message.Length < total ? $"Loading the farm: {message.Length * 100 / total}%" : null;
        if (message.Length < total)
            return;

        Incomplete.Remove(__2);
        using var reader = new BinaryReader(new MemoryStream(Compression.DecompressBytes(message.ToArray())));
        __1.Read(reader);
    }

    private static bool OtherPlayerHasMod()
    {
        IMultiplayerPeer? player = Game1.IsClient
            ? Instance.Helper.Multiplayer.GetConnectedPlayers().FirstOrDefault(p => p.IsHost)
            : SendingTo is { } id ? Instance.Helper.Multiplayer.GetConnectedPlayer(id) : null;
        return player?.GetMod(ModId) != null;
    }

    private void WarnTooBig(uint size)
    {
        string name = SendingTo is { } id ? Game1.GetPlayer(id)?.Name ?? "" : "";
        string text = size > MaxTotal
            ? "This farm is too big to send through Steam."
            : $"{(name == "" ? "The other player" : name)} can't join: this farm is too big for Steam. They need the Big Farm Join mod too.";
        this.Monitor.Log($"{text} ({size:N0} bytes)", LogLevel.Warn);
        if (Context.IsWorldReady && !Game1.hudMessages.Any(p => p.message == text))
            Game1.addHUDMessage(new HUDMessage(text, HUDMessage.error_type) { timeLeft = 15_000 });
    }
}
