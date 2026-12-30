# JEI

Item browser for SPT 5.0.x. Source of the client plugin and the server mod.

## Build

Needs .NET SDK 10.0.403 and an installed SPT 5.0. Set `SPT_RUNTIME` to its `SPT_Runtime` folder.

```
dotnet build src/game/Jei.csproj -c Release -p:Out=<full path, forward slashes>
dotnet build src/server/JeiServer.csproj -c Release -p:Out=<the same path>
```

The dlls are in `client` and `server` of that folder.

## Bugs

Report them in the Issues tab of this repository.

## License

MIT, see [LICENSE.txt](LICENSE.txt). The icons are from Tabler Icons, MIT, see [TABLER-LICENSE.txt](TABLER-LICENSE.txt).
