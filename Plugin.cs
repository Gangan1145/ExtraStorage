using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Terraria;
using TerrariaApi.Server;
using TShockAPI;

namespace ExtraStoragePlugin
{
    [ApiVersion(2, 1)]
    public class ExtraStorage : TerrariaPlugin
    {
        public override string Name => "ExtraStorage";
        public override string Author => "淦";
        public override string Description => "为每个玩家提供额外的存储空间（基于JSON文件）。";
        public override Version Version => new(1, 0, 0, 4);

        private static readonly string StoragePath = Path.Combine(TShock.SavePath, "ExtraStorage");
        private readonly Dictionary<int, List<StorageItem>> _playerStorage = new();

        public ExtraStorage(Main game) : base(game)
        {
        }

        public override void Initialize()
        {
            if (!Directory.Exists(StoragePath))
                Directory.CreateDirectory(StoragePath);

            // 注册命令，增加多个主命令别名
            Commands.ChatCommands.Add(new Command("storage.use", StorageCommand, "storage", "store", "st", "s")
            {
                HelpText = "管理个人额外存储。可用子命令: store/put, take/get, delete/del, list/ls, adminlist/al(管理员)。输入 /st help 查看详细用法。"
            });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Commands.ChatCommands.RemoveAll(c => c.CommandDelegate == StorageCommand);
            }
            base.Dispose(disposing);
        }

        private void StorageCommand(CommandArgs args)
        {
            TSPlayer player = args.Player;
            if (player.Account == null)
            {
                player.SendErrorMessage("你需要登录才能使用存储。");
                return;
            }

            if (args.Parameters.Count == 0 || IsHelpCommand(args.Parameters[0]))
            {
                ShowHelp(player);
                return;
            }

            string subcmd = args.Parameters[0].ToLowerInvariant();
            switch (subcmd)
            {
                // store 及其别名
                case "store":
                case "put":
                case "p":
                    HandleStore(player, args);
                    break;

                // take 及其别名
                case "take":
                case "get":
                case "g":
                    HandleTake(player, args);
                    break;

                // delete 及其别名
                case "delete":
                case "del":
                case "d":
                case "remove":
                case "rm":
                    HandleDelete(player, args);
                    break;

                // list 及其别名
                case "list":
                case "ls":
                case "l":
                    HandleList(player, args);
                    break;

                // adminlist 及其别名
                case "adminlist":
                case "al":
                case "a":
                    HandleAdminList(player, args);
                    break;

                default:
                    player.SendErrorMessage($"未知子命令 '{subcmd}'。输入 /st help 查看可用命令。");
                    break;
            }
        }

        private bool IsHelpCommand(string arg)
        {
            return arg.ToLowerInvariant() == "help" || arg == "?" || arg == "h";
        }

        private void ShowHelp(TSPlayer player)
        {
            player.SendInfoMessage("=== 额外存储插件帮助（简化版） ===");
            player.SendInfoMessage("/st store <槽位>  或 /st p <槽位>  - 存储手中物品");
            player.SendInfoMessage("/st take <槽位>   或 /st g <槽位>  - 取出物品");
            player.SendInfoMessage("/st delete <槽位> 或 /st d <槽位>  - 删除物品");
            player.SendInfoMessage("/st list          或 /st l        - 列出我的物品");
            if (player.HasPermission("storage.admin"))
            {
                player.SendInfoMessage("/st adminlist <玩家名> 或 /st al <玩家名> - 查看玩家存储（管理员）");
            }
            player.SendInfoMessage("/st help - 显示本帮助");
        }

        #region 存储逻辑

        private List<StorageItem> GetPlayerStorage(int accountId)
        {
            if (_playerStorage.TryGetValue(accountId, out var list))
                return list;

            string filePath = Path.Combine(StoragePath, $"{accountId}.json");
            if (File.Exists(filePath))
            {
                try
                {
                    string json = File.ReadAllText(filePath);
                    list = JsonSerializer.Deserialize<List<StorageItem>>(json) ?? new List<StorageItem>();
                }
                catch
                {
                    list = new List<StorageItem>();
                }
            }
            else
            {
                list = new List<StorageItem>();
            }
            _playerStorage[accountId] = list;
            return list;
        }

        private void SavePlayerStorage(int accountId)
        {
            if (_playerStorage.TryGetValue(accountId, out var list))
            {
                string filePath = Path.Combine(StoragePath, $"{accountId}.json");
                string json = JsonSerializer.Serialize(list);
                File.WriteAllText(filePath, json);
            }
        }

        private StorageItem GetStorageItem(int accountId, int slot)
        {
            var list = GetPlayerStorage(accountId);
            return list.FirstOrDefault(i => i.Slot == slot);
        }

        private bool InsertStorageItem(int accountId, int slot, int itemId, int stack, int prefix)
        {
            var list = GetPlayerStorage(accountId);
            if (list.Any(i => i.Slot == slot))
                return false;

            list.Add(new StorageItem
            {
                Slot = slot,
                ItemId = itemId,
                Stack = stack,
                Prefix = prefix
            });
            SavePlayerStorage(accountId);
            return true;
        }

        private bool DeleteStorageItem(int accountId, int slot)
        {
            var list = GetPlayerStorage(accountId);
            var item = list.FirstOrDefault(i => i.Slot == slot);
            if (item == null)
                return false;

            list.Remove(item);
            SavePlayerStorage(accountId);
            return true;
        }

        #endregion

        #region 命令处理

        private void HandleStore(TSPlayer player, CommandArgs args)
        {
            if (args.Parameters.Count < 2)
            {
                player.SendErrorMessage("用法: /st store <槽位> 或 /st p <槽位>");
                return;
            }

            if (!int.TryParse(args.Parameters[1], out int slot) || slot <= 0)
            {
                player.SendErrorMessage("槽位必须是正整数。");
                return;
            }

            Item heldItem = player.TPlayer.inventory[player.TPlayer.selectedItem];
            if (heldItem == null || heldItem.type == 0 || heldItem.stack <= 0)
            {
                player.SendErrorMessage("你手中没有物品可以存储。");
                return;
            }

            var existing = GetStorageItem(player.Account.ID, slot);
            if (existing != null)
            {
                player.SendErrorMessage($"槽位 {slot} 已存储有物品: {GetItemName(existing.ItemId, existing.Prefix)}。如需覆盖请先删除。");
                return;
            }

            bool success = InsertStorageItem(player.Account.ID, slot, heldItem.type, heldItem.stack, heldItem.prefix);
            if (success)
            {
                player.TPlayer.inventory[player.TPlayer.selectedItem].TurnToAir();
                player.SendSuccessMessage($"已存储 {GetItemName(heldItem.type, heldItem.prefix)} x{heldItem.stack} 到槽位 {slot}。");
                NetMessage.SendData((int)PacketTypes.PlayerSlot, -1, -1, null, player.Index, player.TPlayer.selectedItem);
            }
            else
            {
                player.SendErrorMessage("存储失败，请稍后重试。");
            }
        }

        private void HandleTake(TSPlayer player, CommandArgs args)
        {
            if (args.Parameters.Count < 2)
            {
                player.SendErrorMessage("用法: /st take <槽位> 或 /st g <槽位>");
                return;
            }

            if (!int.TryParse(args.Parameters[1], out int slot) || slot <= 0)
            {
                player.SendErrorMessage("槽位必须是正整数。");
                return;
            }

            Item heldItem = player.TPlayer.inventory[player.TPlayer.selectedItem];
            if (heldItem != null && heldItem.type != 0 && heldItem.stack > 0)
            {
                player.SendErrorMessage("请先清空手中的物品再取出。");
                return;
            }

            var stored = GetStorageItem(player.Account.ID, slot);
            if (stored == null)
            {
                player.SendErrorMessage($"槽位 {slot} 中没有物品。");
                return;
            }

            Item newItem = new Item();
            newItem.SetDefaults(stored.ItemId);
            newItem.stack = stored.Stack;
            newItem.prefix = (byte)stored.Prefix;

            player.TPlayer.inventory[player.TPlayer.selectedItem] = newItem;
            player.SendSuccessMessage($"已取出 {GetItemName(stored.ItemId, stored.Prefix)} x{stored.Stack} 到手中。");

            DeleteStorageItem(player.Account.ID, slot);
            NetMessage.SendData((int)PacketTypes.PlayerSlot, -1, -1, null, player.Index, player.TPlayer.selectedItem);
        }

        private void HandleDelete(TSPlayer player, CommandArgs args)
        {
            if (args.Parameters.Count < 2)
            {
                player.SendErrorMessage("用法: /st delete <槽位> 或 /st d <槽位>");
                return;
            }

            if (!int.TryParse(args.Parameters[1], out int slot) || slot <= 0)
            {
                player.SendErrorMessage("槽位必须是正整数。");
                return;
            }

            var stored = GetStorageItem(player.Account.ID, slot);
            if (stored == null)
            {
                player.SendErrorMessage($"槽位 {slot} 中没有物品。");
                return;
            }

            if (DeleteStorageItem(player.Account.ID, slot))
            {
                player.SendSuccessMessage($"已删除槽位 {slot} 中的物品。");
            }
            else
            {
                player.SendErrorMessage("删除失败。");
            }
        }

        private void HandleList(TSPlayer player, CommandArgs args)
        {
            var items = GetPlayerStorage(player.Account.ID);
            if (items.Count == 0)
            {
                player.SendInfoMessage("你的存储空间是空的。");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("你的存储物品列表 (槽位: 物品名 x数量 [前缀]):");
            foreach (var item in items.OrderBy(i => i.Slot))
            {
                sb.AppendLine($"槽位 {item.Slot}: {GetItemName(item.ItemId, item.Prefix)} x{item.Stack}");
            }
            player.SendInfoMessage(sb.ToString());
        }

        private void HandleAdminList(TSPlayer player, CommandArgs args)
        {
            if (!player.HasPermission("storage.admin"))
            {
                player.SendErrorMessage("你没有权限使用管理员命令。");
                return;
            }

            if (args.Parameters.Count < 2)
            {
                player.SendErrorMessage("用法: /st adminlist <玩家名> 或 /st al <玩家名>");
                return;
            }

            string targetName = args.Parameters[1];
            var targetAccount = TShock.UserAccounts.GetUserAccountByName(targetName);
            if (targetAccount == null)
            {
                player.SendErrorMessage($"未找到玩家 '{targetName}' 的账号。");
                return;
            }

            var items = GetPlayerStorage(targetAccount.ID);
            if (items.Count == 0)
            {
                player.SendInfoMessage($"玩家 '{targetName}' 的存储空间是空的。");
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"玩家 '{targetName}' 的存储物品列表 (槽位: 物品名 x数量 [前缀]):");
            foreach (var item in items.OrderBy(i => i.Slot))
            {
                sb.AppendLine($"槽位 {item.Slot}: {GetItemName(item.ItemId, item.Prefix)} x{item.Stack}");
            }
            player.SendInfoMessage(sb.ToString());
        }

        #endregion

        #region 辅助方法

        private string GetItemName(int itemId, int prefix)
        {
            string itemName = TShock.Utils.GetItemById(itemId)?.Name ?? "未知物品";
            if (prefix > 0)
            {
                string prefixName = TShock.Utils.GetPrefixById(prefix);
                if (!string.IsNullOrEmpty(prefixName))
                    return prefixName + " " + itemName;
            }
            return itemName;
        }

        #endregion

        #region 数据类

        private class StorageItem
        {
            public int Slot { get; set; }
            public int ItemId { get; set; }
            public int Stack { get; set; }
            public int Prefix { get; set; }
        }

        #endregion
    }
}