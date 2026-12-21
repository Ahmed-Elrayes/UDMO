using System.Data;
using DigitalWorldOnline.Commons.Entities;
using DigitalWorldOnline.Commons.Enums.PacketProcessor;
using DigitalWorldOnline.Commons.Interfaces;
using DigitalWorldOnline.Commons.Writers;
using Microsoft.Data.SqlClient;
using Serilog;

namespace DigitalWorldOnline.Game.PacketProcessors;

internal static class ClientOptionStore
{
    public static bool Enabled => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DMO_SQL"));

    private static SqlConnection OpenConnection() =>
        new(Environment.GetEnvironmentVariable("DMO_SQL") ?? throw new InvalidOperationException("DMO_SQL"));

    public static async Task<int> Load(long id)
    {
        if (!Enabled) return 0;
        await using var db = OpenConnection();
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT OptionFlags FROM [Character].ClientOptions WHERE CharacterId=@id";
        cmd.Parameters.Add("@id", SqlDbType.BigInt).Value = id;
        return (int?)await cmd.ExecuteScalarAsync() ?? 0;
    }

    public static async Task Save(long id, int flags)
    {
        await using var db = OpenConnection();
        await db.OpenAsync();
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SET XACT_ABORT ON;
            BEGIN TRAN;
            UPDATE [Character].ClientOptions WITH (UPDLOCK,HOLDLOCK) SET OptionFlags=@flags WHERE CharacterId=@id;
            IF @@ROWCOUNT=0 INSERT [Character].ClientOptions(CharacterId,OptionFlags) VALUES(@id,@flags);
            COMMIT;
            """;
        cmd.Parameters.Add("@id", SqlDbType.BigInt).Value = id;
        cmd.Parameters.Add("@flags", SqlDbType.Int).Value = flags;
        await cmd.ExecuteNonQueryAsync();
    }
}

public sealed class SaveClientOptionProcessor : IGamePacketProcessor
{
    private readonly ILogger log;
    public SaveClientOptionProcessor(ILogger log) => this.log = log;

    public GameServerPacketEnum Type => GameServerPacketEnum.SaveClientOption;

    public async Task Process(GameClient client, byte[] packetData)
    {
        using var request = new GamePacketReader(packetData);
        if (request.Enum != Type || request.Length != 10 || client.TamerId <= 0)
        {
            log.Warning("Rejected 1076 before character selection or with unexpected length {Length}", request.Length);
            return;
        }
        if (!ClientOptionStore.Enabled) return;
        await ClientOptionStore.Save(client.TamerId, request.ReadInt());
        log.Information("1076 preferences saved for {Tamer}", client.TamerId);
    }
}

public sealed class DailyCheckEventProcessor : IGamePacketProcessor
{
    private readonly ILogger log;
    public DailyCheckEventProcessor(ILogger log) => this.log = log;

    public GameServerPacketEnum Type => GameServerPacketEnum.DailyCheckEvent;

    public Task Process(GameClient client, byte[] packetData)
    {
        using var request = new GamePacketReader(packetData);
        if (request.Enum != Type || request.Length != 6 || client.TamerId <= 0)
        {
            log.Warning("Rejected 3136 before character selection or with unexpected length {Length}", request.Length);
            return Task.CompletedTask;
        }
        var sent = client.Send(new DailyCheckEventResponse().Serialize());
        log.Information("3136 daily check for {Tamer}: 0 active groups, {Bytes} bytes sent", client.TamerId, sent);
        return Task.CompletedTask;
    }
}

public sealed class DailyCheckEventResponse : PacketWriter
{
    public DailyCheckEventResponse()
    {
        Type((int)GameServerPacketEnum.DailyCheckEvent);
        // This build has monthly attendance (3133) but no daily-check groups.
        WriteShort(0);
    }
}
