# Storage Core – Valheim mod

A standalone storage network for Valheim, inspired by Magic Storage (Terraria) and Refined Storage (Minecraft):
a **Storage Core** connects every chest you can access around it, and one window searches, takes, stores and crafts
from all of them. **Rune Vaults** are stone storage blocks for the core that you upgrade in place. Only needs BepInEx.

- **Download, full description and changelog:** [Storage Core on Thunderstore](https://thunderstore.io/c/valheim/p/The_Party_of_the_Square_Faced_God/StorageCore/)
  (the same text is in [package/README.md](package/README.md))
- **Bug reports and ideas:** [Issues](https://github.com/theSquareFacedGod/ValheimStorageCore/issues) – please use
  the form. A `storagecore_dump` (console or `/storagecore_dump` in chat) in the attached log helps a lot.
- **License:** [LICENSE.md](LICENSE.md) – free to use on any server; no re-uploads; if a Valheim update breaks the mod,
  anyone may publish a fixed version right away (under another name, see section 4).

## Building from source

Needs the .NET 8 SDK, Valheim and BepInExPack_Valheim (e.g. installed with r2modman). `build.bat` copies the game's
DLLs into `libs\` (read-only, the game is not changed) and builds `bin\StorageCore.dll` and
`dist\StorageCore-<version>.zip`; `build-quick.bat` skips the copying. If the game is not found:
`build.bat -ValheimPath "D:\Games\Valheim"`. Game DLLs and decompiled game code are never part of this repository.

Code: `src/` (one namespace, one file per feature), notes and test plans: `docs/`, Thunderstore files: `package/`.
In-game tests (test worlds only): `storagecore_selftest run` (single player, needs `devcommands`) and
`storagecore_mptest` (two players, or a local dedicated server check – see [docs/mp-testplan.md](docs/mp-testplan.md)).
