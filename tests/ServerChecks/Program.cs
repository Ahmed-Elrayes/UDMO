using DigitalWorldOnline.Game;
using DigitalWorldOnline.Game.PacketProcessors;
using DigitalWorldOnline.Commons.Entities;
using DigitalWorldOnline.Commons.Models.Base;
using DigitalWorldOnline.Commons.Models.Asset;
using DigitalWorldOnline.Commons.Utils;

static void Check(bool passed, string name)
{
    if (!passed) throw new InvalidOperationException(name);
    Console.WriteLine($"Passed {name}");
}

var reply = new DailyCheckEventResponse().Serialize();
using var reader = new GamePacketReader(reply);
Check(reader.Type == 3136 && reader.Length == 8 && reader.ReadShort() == 0, "empty daily check");

var pair = reply.Concat(reply).ToArray();
for (int split = 0; split <= pair.Length; split++)
{
    var frames = new GameFrames();
    var first = frames.Read(pair, split).ToList();
    var rest = pair[split..];
    first.AddRange(frames.Read(rest, rest.Length));
    if (first.Count != 2 || first.Any(frame => !frame.SequenceEqual(reply)))
        throw new InvalidOperationException($"Frame split at {split}");
}
Console.WriteLine("Passed every split of two adjacent frames");

try
{
    new GameFrames().Read(new byte[] { 5, 0 }, 2).ToList();
    throw new InvalidOperationException("Accepted a short frame");
}
catch (InvalidDataException) { Console.WriteLine("Passed invalid frame length"); }

var info = new ItemAssetModel();
typeof(ItemAssetModel).GetProperty(nameof(ItemAssetModel.UseTimeType))!.SetValue(info, 2);
var grant = new ItemModel { ItemInfo = info, Duration = -1 };
var regular = new ItemModel { ItemInfo = info, Duration = 60 };
Check(!grant.IsTemporary && grant.RemainingMinutes() == 0 && regular.IsTemporary, "per-item duration");
Check(UtilitiesFunctions.MapGroup(210) == 209 && UtilitiesFunctions.MapGroup(214) == 209 &&
      UtilitiesFunctions.MapGroup(17) == 3, "dungeon exits");
