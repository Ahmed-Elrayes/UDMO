using DigitalWorldOnline.Application;
using DigitalWorldOnline.Application.Separar.Commands.Update;
using DigitalWorldOnline.Commons.DTOs.Base;
using DigitalWorldOnline.Commons.Entities;
using DigitalWorldOnline.Commons.Enums;
using DigitalWorldOnline.Commons.Enums.Account;
using DigitalWorldOnline.Commons.Enums.ClientEnums;
using DigitalWorldOnline.Commons.Enums.PacketProcessor;
using DigitalWorldOnline.Commons.Interfaces;
using DigitalWorldOnline.Commons.Models;
using DigitalWorldOnline.Commons.Models.Base;
using DigitalWorldOnline.Commons.Packets.Chat;
using DigitalWorldOnline.Commons.Packets.GameServer;
using DigitalWorldOnline.Commons.Packets.Items;
using DigitalWorldOnline.Commons.Utils;
using DigitalWorldOnline.GameHost;
using DigitalWorldOnline.Infrastructure.Migrations;
using MediatR;
using Serilog;
using System.Net.Mime;
using DigitalWorldOnline.Application.Separar.Queries;
using DigitalWorldOnline.GameHost.EventsServer;


namespace DigitalWorldOnline.Game.PacketProcessors
{
    public class ItemScanPacketProcessor : IGamePacketProcessor
    {
        public GameServerPacketEnum Type => GameServerPacketEnum.ItemScan;

        private readonly AssetsLoader _assets;
        private readonly MapServer _mapServer;
        private readonly DungeonsServer _dungeonsServer;
        private readonly EventServer _eventServer;
        private readonly PvpServer _pvpServer;
        private readonly ISender _sender;
        private readonly ILogger _logger;

        public ItemScanPacketProcessor(
            AssetsLoader assets,
            MapServer mapServer,
            DungeonsServer dungeonsServer,
            EventServer eventServer,
            PvpServer pvpServer,
            ISender sender,
            ILogger logger)
        {
            _assets = assets;
            _mapServer = mapServer;
            _dungeonsServer = dungeonsServer;
            _eventServer = eventServer;
            _pvpServer = pvpServer;
            _sender = sender;
            _logger = logger;
        }

        public async Task Process(GameClient client, byte[] packetData)
        {
            var packet = new GamePacketReader(packetData);

            var vipEnabled = packet.ReadByte();
            var u2 = packet.ReadInt();
            var npcId = packet.ReadInt();
            var slotToScan = packet.ReadInt();
            var amountToScan = packet.ReadShort();

            var scannedItem = client.Tamer.Inventory.Items.FirstOrDefault(x => x.Slot == slotToScan);
            if (scannedItem == null || scannedItem.ItemId == 0 || scannedItem.ItemInfo == null) //fazer aqui
            {
                Fail(client, slotToScan, scannedItem?.ItemId ?? 0);
                var banProcessor = SingletonResolver.GetService<BanForCheating>();
                var banMessage = banProcessor.BanAccountWithMessage(client.AccountId, client.Tamer.Name,
                    AccountBlockEnum.Permanent, "Cheating", client, "You tried to scan an invalid item using a cheat method, So be happy with ban!");

                var chatPacket = new NoticeMessagePacket(banMessage).Serialize();
                client.SendToAll(chatPacket); // Envia a mensagem no chat

                client.Send(new SystemMessagePacket($"Invalid item at slot {slotToScan}."));
                _logger.Warning($"Invalid item on slot {slotToScan} for tamer {client.TamerId} on scanning.");

                // client.Send(new DisconnectUserPacket($"YOU HAVE BEEN PERMANENTLY BANNED").Serialize());

                return;
            }

            if (client.Tamer.Inventory.CountItensById(scannedItem.ItemId) < amountToScan)
            {
                Fail(client, slotToScan, scannedItem?.ItemId ?? 0);
                var banProcessor = SingletonResolver.GetService<BanForCheating>();
                var banMessage = banProcessor.BanAccountWithMessage(client.AccountId, client.Tamer.Name,
                    AccountBlockEnum.Permanent, "Cheating", client, "You tried to scan an invalid amount of item using a cheat method, So be happy with ban!");

                /*Console.WriteLine(
                    $"[DISCONNECTED] {client.Tamer.Name} try DUPPING in SCANN {amountToScan}x {scannedItem.ItemInfo.Name}, but he has {scannedItem.Amount}x!");
                client.Disconnect();*/
                return;
            }

            if (amountToScan <= 0 || amountToScan > scannedItem.Amount)
            {
                _logger.Warning("Invalid scan slot or quantity for {Tamer}", client.TamerId);
                Fail(client, slotToScan, scannedItem?.ItemId ?? 0);
                return;
            }

            var scanAsset = _assets.ScanDetail.FirstOrDefault(x => x.ItemId == scannedItem.ItemId);

            if (scanAsset == null)
            {
                client.Send(
                    UtilitiesFunctions.GroupPackets(
                        new SystemMessagePacket($"No scan configuration for item id {scannedItem.ItemId}.").Serialize(),
                        new ItemScanFailPacket(client.Tamer.Inventory.Bits, slotToScan, scannedItem.ItemId).Serialize(),
                        new LoadInventoryPacket(client.Tamer.Inventory, InventoryTypeEnum.Inventory).Serialize()
                    )
                );
                _logger.Warning($"No scan configuration for item id {scannedItem.ItemId}");
                return;
            }

            var receivedRewards = new Dictionary<int, ItemModel>();
            short scannedItens = 0;
            long cost = 0;
            var error = false;

            int misses = 0;
            while (scannedItens < amountToScan && !error && misses++ < 1000)
            {
                if (!scanAsset.Rewards.Any())
                {
                    _logger.Warning($"Scan config for item {scanAsset.ItemId} has incorrect rewards configuration.");
                    client.Send(new SystemMessagePacket(
                        $"Scan config for item {scanAsset.ItemId} has incorrect rewards configuration."));
                    break;
                }

                var possibleRewards = scanAsset.Rewards.OrderBy(x => Guid.NewGuid()).ToList();
                foreach (var possibleReward in possibleRewards)
                {
                    if (cost + scannedItem.ItemInfo.ScanPrice > client.Tamer.Inventory.Bits)
                    {
                        _logger.Warning($"No more bits after start scanning for tamer {client.TamerId}.");
                        error = true;
                        break;
                    }

                    if (possibleReward.Chance >= UtilitiesFunctions.RandomDouble())
                    {
                        var itemRewardAmount =
                            UtilitiesFunctions.RandomInt(possibleReward.MinAmount, possibleReward.MaxAmount);

                        var contentItem = new ItemModel();
                        contentItem.SetItemId(possibleReward.ItemId);
                        contentItem.SetAmount(itemRewardAmount);
                        contentItem.SetItemInfo(
                            _assets.ItemInfo.FirstOrDefault(x => x.ItemId == possibleReward.ItemId));

                        if (contentItem.ItemInfo == null)
                        {
                            _logger.Warning(
                                $"Invalid item info for item {possibleReward.ItemId} in tamer {client.TamerId} scan.");
                            client.Send(
                                new SystemMessagePacket($"Invalid item info for item {possibleReward.ItemId}."));
                            error = true;
                            break;
                        }

                        if (contentItem.ItemInfo.Section == 5200 && !ApplyValuesChipset(contentItem))
                        {
                            _logger.Warning("Missing chipset parameters for {Item}", contentItem.ItemId);
                            error = true;
                            break;
                        }

                        if (contentItem.IsTemporary)
                            contentItem.SetRemainingTime((uint)contentItem.ItemInfo.UsageTimeMinutes);

                        var inventory = client.Tamer.Inventory;
                        var before = inventory.Items.Where(x => x.ItemId == contentItem.ItemId)
                            .ToDictionary(x => x.Slot, x => x.Amount);
                        if (inventory.AddItem(contentItem))
                        {
                            misses = 0;
                            foreach (var added in inventory.Items.Where(x => x.ItemId == contentItem.ItemId))
                                if (!before.TryGetValue(added.Slot, out var oldAmount) || added.Amount > oldAmount)
                                    receivedRewards[added.Slot] = (ItemModel)added.Clone();
                            if (possibleReward.Rare)
                                client.SendToAll(new NeonMessagePacket(NeonMessageTypeEnum.Item, client.Tamer.Name,
                                    scanAsset.ItemId,
                                    possibleReward.ItemId).Serialize());
                            cost += scannedItem.ItemInfo.ScanPrice;
                            scannedItens++;
                        }
                        else
                        {
                            _logger.Warning($"No more space after start scanning for tamer {client.TamerId}.");
                            error = true;
                            break;
                        }
                    }

                    if (scannedItens >= amountToScan || error)
                        break;
                }
            }

            if (scannedItens == 0)
            {
                Fail(client, slotToScan, scannedItem.ItemId);
                return;
            }

            var reply = new ItemScanSuccessPacket(
                cost,
                client.Tamer.Inventory.Bits - cost,
                slotToScan,
                scannedItem.ItemId,
                scannedItens,
                receivedRewards);

            var dropList = string.Join(',', receivedRewards.Select(x => $"{x.Value.ItemId} x{x.Value.Amount}"));

            if (vipEnabled == 1)
            {
                _logger.Verbose(
                    $"Character {client.TamerId} scanned {scannedItem.ItemId} x{scannedItens} with VIP and obtained {dropList}");
            }
            else
            {
                _logger.Verbose(
                    $"Character {client.TamerId} scanned {scannedItem.ItemId} x{scannedItens} at {client.TamerLocation} with NPC {npcId} and obtained {dropList}");
            }

            client.Tamer.Inventory.RemoveBits(cost);
            client.Tamer.Inventory.RemoveOrReduceItem(scannedItem, scannedItens, slotToScan);

            var scanQuest = client.Tamer.Progress.InProgressQuestData.FirstOrDefault(x => x.QuestId == 4021);
            if (scanQuest != null && scanAsset.ItemId == 9071)
            {
                scanQuest.UpdateCondition(0, 1);
                client.Send(new QuestGoalUpdatePacket(4021, 0, 1));
                var questToUpdate = client.Tamer.Progress.InProgressQuestData.FirstOrDefault(x => x.QuestId == 4021);
                _sender.Send(new UpdateCharacterInProgressCommand(questToUpdate));
            }

            await _sender.Send(new UpdateItemListBitsCommand(client.Tamer.Inventory));
            await _sender.Send(new UpdateItemsCommand(client.Tamer.Inventory));
            client.Send(reply);
            _logger.Information("Scan {Source} completed x{Count} for {Tamer}", scanAsset.ItemId, scannedItens, client.TamerId);
        }

        private static void Fail(GameClient client, int slot, int id)
        {
            client.Send(new ItemScanFailPacket(client.Tamer.Inventory.Bits, slot, id));
            client.Send(new LoadInventoryPacket(client.Tamer.Inventory, InventoryTypeEnum.Inventory));
        }

        private bool ApplyValuesChipset(ItemModel item)
        {
            var info = item.ItemInfo;
            var code = info?.SkillInfo;
            var apply = code?.Apply?.FirstOrDefault(x => x.Type > 0);
            var stat = item.AccessoryStatus?.FirstOrDefault(x => x.Slot == 0);
            if (info == null || apply == null || stat == null || info.ApplyValueMin < 0 ||
                info.ApplyValueMax < info.ApplyValueMin || info.ApplyValueMax > 255) return false;
            byte family = _assets.SkillInfo.FirstOrDefault(x => x.SkillId == info.SkillCode)?.FamilyType ?? 0;
            if (family == 0)
            {
                var tag = code?.Comment?.Split(']')[0].Trim().ToUpperInvariant();
                family = (byte)(tag switch
                {
                    "[DR" => DigimonFamilyEnum.DragonRoar, "[NSP" => DigimonFamilyEnum.NatureSpirit,
                    "[ME" => DigimonFamilyEnum.MetalEmpire, "[WG" => DigimonFamilyEnum.WindGuardian,
                    "[UK" => DigimonFamilyEnum.Unknown, "[DS" => DigimonFamilyEnum.DeepSaver,
                    "[DA" => DigimonFamilyEnum.DarkArea, "[JT" => DigimonFamilyEnum.JungleTrooper,
                    "[NSO" => DigimonFamilyEnum.NightmareSoldier, "[VB" => DigimonFamilyEnum.VirusBuster,
                    "[TBD" => DigimonFamilyEnum.Tbd, "[ALL" => DigimonFamilyEnum.All,
                    _ => DigimonFamilyEnum.None
                });
                if (family == 0) return false;
            }
            int rate = Random.Shared.Next(info.ApplyValueMin, info.ApplyValueMax + 1);
            int value = (int)((apply.Value + info.TypeN * apply.AdditionalValue) * rate / 100.0);
            if (value is < 0 or > short.MaxValue) return false;
            stat.SetType((AccessoryStatusTypeEnum)apply.Attribute);
            stat.SetValue((short)value);
            item.SetPower((byte)rate);
            item.SetReroll(100);
            item.SetFamilyType(family);
            return true;
        }
    }
}
