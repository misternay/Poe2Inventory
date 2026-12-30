# Release builds

## Local build

Use Windows, .NET 10 SDK and a GameHelper 3.1.0 installation. From the repository root, set the GameHelper path and run the build and planner tests.

```powershell
'D:\GameHelper' | Set-Content gamehelper.txt -Encoding UTF8
dotnet build -c Release -p:SkipInstall=true
dotnet run --project tests/Tests.csproj -c Release
```

`Planning/Planner.cs` handles grouping and move routes. `Game/InventoryReader.cs` reads inventory and stash snapshots, and `Game/AutoSort.cs` verifies the live board and cursor before each click. The `UI/` folder contains the planner view, layout controls and overlay. When changing sort behavior, test inventory and stash in GameHelper and verify that changing tabs or pressing Esc stops the sort.

## Automated releases

Update the project Version and plugin.json together. Push a matching vX.Y.Z tag. Actions builds against the official GameHelper 3.1.0 ZIP pinned by SHA-256, runs the planner tests and publishes the DLL package, plugin.json and SHA256SUMS.txt.
