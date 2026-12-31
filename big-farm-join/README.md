# Big Farm Join

SMAPI mod that lets friends join very large farms through Steam.

Without it, a friend picks their character and gets disconnected right away, and the host's SMAPI log says
`Failed to send message (k_EResultInvalidParam). Closing connection.` The game sends the whole farm as one
message, and Steam refuses messages over 512 KB. This mod sends the farm in pieces.

![The joining screen, with how much of the farm has loaded](progress.png)

## Use

1. The host **and** the friend both install the mod.
2. Join like always: the friend opens **Co-op** in the main menu and picks the farm, or accepts a Steam invite.

A very large farm (a 189 MB save) loads in about 20 seconds. The friend sees how much has loaded.

- Smaller farms work like before, also with friends who don't have the mod.
- If a farm is too big and the friend doesn't have the mod, the host sees a message that says so.
- It only changes connections through Steam. Joining by IP address already works with large farms, and GOG
  connections aren't changed.

## Install

1. Install [SMAPI](https://smapi.io).
2. Download `BigFarmJoin` from [Releases](https://github.com/DereckAn/stardew-valley-mods/releases), and unzip it
   into the game's `Mods` folder.

You can remove it at any time. It doesn't change your save.

## For developers

Players don't need this. To build the mod, install the .NET SDK, run `dotnet build mod` and copy `mod/bin`
into the game's `Mods` folder as `BigFarmJoin`.

### How it works

Harmony patches on the game's `SteamSocketUtils`, which every Steam message goes through:

- **Sending:** messages over Steam's limit go out in 128 KB pieces, if the other player has the mod. Each piece is a
  normal game message of a type the game doesn't know, so the game ignores it.
- **Receiving:** the pieces are put together, and the game gets the whole message instead of the last piece.
- **Send buffer:** it's 64 MB instead of 1 MB, so a whole farm can wait in line. Steam sends about 256 KB per second.

### Test

`test/run.sh <save folder>` joins real games on this computer through Steam's own library, which takes under a minute. Steam must
be running. It covers a big farm with and without the mod, a friend without the mod, big changes from the friend
and sleeping until the next day. The games connect by IP instead of a Steam lobby, so it doesn't test the lobby or a real internet connection.
