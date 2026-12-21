# UDMO Source
## Game server checks

Run the standalone regression checks from the repository root with a compatible .NET SDK and runtime.

```sh
dotnet run --project tests/ServerChecks -c Release
```

### Optional character preferences

To persist packet 1076 settings, run [client-options.sql](sql/client-options.sql) once in the game database after creating the Character schema. Grant the game service SELECT, INSERT and UPDATE on [Character].[ClientOptions]. Set DMO_SQL in the service environment to a SQL Server connection string for that database. Keep credentials outside source control. If DMO_SQL is unset, the game uses zero flags and skips preference writes.

Packet 3136 returns an empty event list for installations without daily check groups. This is independent of the monthly attendance feature.

The equipment model treats Duration = -1 as a permanent grant for an individual item. Existing items with other duration values keep their usual expiration behavior. No account data or item grants are required to install these fixes.
