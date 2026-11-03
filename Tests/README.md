# Modern test layout

The repo now has a layered test layout alongside the legacy NUnit project.

Projects:

- `Tests/Tests.csproj`: legacy NUnit coverage kept in place during migration.
- `Tests/UnitTests/blackthorn/Blackthorn.UnitTests.csproj`: fast xUnit unit tests.
- `Tests/IntegrationTests/Blackthorn.GameServer.IntegrationTests/Blackthorn.GameServer.IntegrationTests.csproj`: xUnit server integration tests.
- `Tests/IntegrationTests/Blackthorn.Database.IntegrationTests/Blackthorn.Database.IntegrationTests.csproj`: xUnit database integration tests using Testcontainers.

Suggested commands:

```powershell
dotnet test .\Tests\UnitTests\blackthorn\Blackthorn.UnitTests.csproj
dotnet test .\Tests\IntegrationTests\Blackthorn.GameServer.IntegrationTests\Blackthorn.GameServer.IntegrationTests.csproj
dotnet test .\Tests\IntegrationTests\Blackthorn.Database.IntegrationTests\Blackthorn.Database.IntegrationTests.csproj --filter Category=Database
dotnet test .\DOLLinux.sln --filter Category!=Database
```

Category conventions:

- `Unit`: isolated logic, no singletons, sockets, timers, or real databases.
- `Integration`: server or subsystem integration.
- `Database`: container-backed database integration.
- `Slow`: long-running tests that should stay out of the default PR lane.