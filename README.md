# JEI

Item browser for SPT 5.0.x. Source of the client plugin and the server mod.

| Folder | What is in it |
|---|---|
| `src/core` | The browser itself: search, pages, links between items, layout. No game code. Used by both dlls. |
| `src/core/icons` | The icons, as PNG files. |
| `src/game` | The client plugin, `xicarus-JEI.dll`. Draws the browser in the game and handles input. |
| `src/server` | The server mod, `xicarus-JEI-Server.dll`. Collects prices, trades and recipes and adds items to the stash. |

## Build

Needs .NET SDK 10.0.403 and an installed SPT 5.0. Set `SPT_RUNTIME` to its `SPT_Runtime` folder.

```
dotnet build src/game/Jei.csproj -c Release -p:Out=<full path, forward slashes>
dotnet build src/server/JeiServer.csproj -c Release -p:Out=<the same path>
```

The dlls are in `client` and `server` of that folder.

## Check a release

The build is deterministic. With the SDK version above and SPT 5.0.0 it gives the same files as the release.

| File | SHA-256 of 1.0.1 |
|---|---|
| `xicarus-JEI.dll` | `6ef90040c747ff0e42490c770b18fbb940467e8ec3ee75d0346dbe5da84c34f9` |
| `xicarus-JEI-Server.dll` | `0a2c21e195911027439be90147f87ed2f909ccfe7f88dfe6bedf035b5bebc4f6` |

## Bugs

Report them in the Issues tab of this repository.

## License

MIT, see [LICENSE.txt](LICENSE.txt). The icons are from Tabler Icons, MIT, see [TABLER-LICENSE.txt](TABLER-LICENSE.txt).
