using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>
    /// 玩家页「发放到背包」：把六样固定医疗按勾选数量造出来塞进背包。
    ///
    /// 链路照抄完整版 `ItemSpawner` 验证过的三步：
    /// 1. `ItemFactory.GetPresetItem(templateId)` 拿模板实例（复用同一实例时用 `CreateItem` 兜底）
    /// 2. `ObjectsFactory.LoadBundlesAndCreatePools(Raid, Local, resourceKeys, ...)` 先把 bundle 拉起来
    ///    （不拉的话背包里是「无模型」的物品，图标是白块）
    /// 3. `((ItemController)inventoryController).AddAndRaiseEvents(item, grid)` 落到装备/背包的空位
    /// </summary>
    public static class MedGrantService
    {
        /// <summary>面板上的六样，顺序与 <c>MinSettings.MedCounts</c> 一一对应。</summary>
        public static readonly string[] Labels =
        {
            "IFAK 急救包",
            "Grizzly 手术包",
            "Propital 注射器",
            "肾上腺素",
            "夹板（骨折）",
            "MULE 注射器（负重）",
        };

        /// <summary>按名字在模板表里找，避免写死 tpl（不同版本 tpl 会变，名字不会）。</summary>
        private static readonly string[] NameKeys =
        {
            "ifak",
            "grizzly",
            "propital",
            "adrenaline",
            "splint",
            "mule",
        };

        private static readonly string[] FallbackTpl =
        {
            "590c678286f77426c9660122", // IFAK
            "590c657e86f77412b013051d", // Grizzly
            "5e84824ed6c9c6007c0d1e1f", // Propital
            "5e2aedd986f7746d404f3aa4", // Adrenaline
            "5af0454c86f7746bf20992e8", // Aluminium splint
            "5ed515f6915ec335206e4152", // MULE
        };

        private static readonly string[] _resolved = new string[6];
        private static bool _resolving;

        public static string LastMessage { get; private set; } = "";
        public static int LastGranted { get; private set; }

        public static void ResetRaidState()
        {
            LastMessage = "";
            LastGranted = 0;
        }

        /// <summary>把六样里数量 >0 的全部发一次。返回受理结果文字。</summary>
        public static bool Grant(MinSettings settings, Action<string> log, out string message)
        {
            message = null;
            LastGranted = 0;

            try
            {
                if (settings == null)
                {
                    message = "设置未加载";
                    return false;
                }

                Player player = MinGameState.LocalPlayer;
                ItemFactory factory = Singleton<ItemFactory>.Instance;

                if (player == null)
                {
                    message = "还没进战局：医疗发放只在局内可用";
                    return false;
                }

                if (factory == null)
                {
                    message = "物品工厂未就绪";
                    return false;
                }

                ResolveTemplates(factory, log);

                var wanted = new List<KeyValuePair<string, int>>();
                for (int i = 0; i < 6; i++)
                {
                    int count = Mathf.Clamp(settings.MedCounts[i], 0, 3);
                    if (count <= 0) continue;

                    string templateId = _resolved[i];
                    if (string.IsNullOrEmpty(templateId))
                    {
                        log?.Invoke("[Min] med-missing " + NameKeys[i]);
                        continue;
                    }

                    wanted.Add(new KeyValuePair<string, int>(templateId, count));
                }

                if (wanted.Count == 0)
                {
                    message = "没有勾选任何医疗物品";
                    return false;
                }

                var plugin = SentinelMinPlugin.Instance;
                if (plugin == null)
                {
                    message = "插件实例未就绪";
                    return false;
                }

                string finishMessage = null;
                plugin.StartCoroutine(GrantRoutine(factory, player, wanted, log, s => finishMessage = s));
                LastMessage = finishMessage;
                message = "已受理，正在加载资源：" + wanted.Count + " 种医疗";
                return true;
            }
            catch (Exception ex)
            {
                message = "发放失败：" + ex.Message;
                log?.Invoke("[Min] med-exception " + ex);
                return false;
            }
        }

        private static void ResolveTemplates(ItemFactory factory, Action<string> log)
        {
            if (_resolving) return;
            _resolving = true;

            try
            {
                for (int i = 0; i < 6; i++)
                {
                    if (!string.IsNullOrEmpty(_resolved[i])) continue;
                    string key = NameKeys[i];
                    string found = FindByName(factory, key);
                    _resolved[i] = string.IsNullOrEmpty(found) ? FallbackTpl[i] : found;
                    log?.Invoke("[Min] med-resolve " + key + "=" + _resolved[i] +
                                (string.IsNullOrEmpty(found) ? "(fallback)" : "(name)"));
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("[Min] med-resolve-failed " + ex.Message);
            }
        }

        private static string FindByName(ItemFactory factory, string key)
        {
            try
            {
                var templates = factory.ItemTemplates;
                if (templates == null) return null;

                string best = null;
                int bestLength = int.MaxValue;

                foreach (var entry in templates)
                {
                    ItemTemplate template = entry.Value;
                    if (template == null) continue;

                    string name = template.Name;
                    if (string.IsNullOrEmpty(name)) continue;

                    string lower = name.ToLowerInvariant();
                    if (!lower.Contains(key)) continue;

                    // 名字里含关键字可能命中多个（splint / splint_alu…），取名字最短的那个。
                    if (lower.Length < bestLength)
                    {
                        bestLength = lower.Length;
                        best = template._id.ToString();
                    }
                }

                return best;
            }
            catch
            {
                return null;
            }
        }

        private static IEnumerator GrantRoutine(
            ItemFactory factory,
            Player player,
            List<KeyValuePair<string, int>> wanted,
            Action<string> log,
            Action<string> finish)
        {
            var items = new List<Item>();
            var resourceKeys = new List<ResourceKey>();

            foreach (var pair in wanted)
            {
                List<Item> batch = BuildBatch(factory, pair.Key, pair.Value);
                if (batch.Count == 0)
                {
                    log?.Invoke("[Min] med-create-failed " + pair.Key);
                    continue;
                }

                foreach (Item item in batch)
                {
                    items.Add(item);
                    CollectResourceKeys(item, resourceKeys);
                }
            }

            if (items.Count == 0)
            {
                finish?.Invoke("没有造出任何物品");
                yield break;
            }

            ObjectsFactory poolManager = null;
            try { poolManager = MinGameState.PoolManager; } catch { }

            if (poolManager != null && resourceKeys.Count > 0)
            {
                ResourceKey[] keys = BotBundleLoadPolicy.MergeUniqueResources(
                    new[] { resourceKeys },
                    resource => resource?.path);

                Task loadTask = null;
                try
                {
                    loadTask = poolManager.LoadBundlesAndCreatePools(
                        ObjectsFactory.PoolsCategory.Raid,
                        ObjectsFactory.AssemblyType.Local,
                        keys,
                        Diz.Jobs.JobYieldPriority.Immediate,
                        null,
                        ObjectsFactory.DefaultCancellationToken);
                }
                catch (Exception ex)
                {
                    log?.Invoke("[Min] med-load-failed " + ex.Message);
                }

                log?.Invoke("[Min] med-load-start keys=" + keys.Length);

                // 这里必须设上限：LoadBundlesAndCreatePools 在局内偶发永不完成（bundle 已在池里时
                // 不会回调），死等就是「点了没反应」。8 秒没回来就先放物品，缺图标也好过没东西。
                float deadline = Time.realtimeSinceStartup + 8f;
                while (loadTask != null && !loadTask.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }

                if (loadTask != null && !loadTask.IsCompleted)
                {
                    log?.Invoke("[Min] med-load-timeout keys=" + keys.Length);
                }
            }

            int granted = 0;
            foreach (Item item in items)
            {
                if (AddToInventory(player, item, log)) granted++;
            }

            LastGranted = granted;
            string result = granted > 0 ? "已发放 " + granted + " 件到背包" : "背包空间不足";
            LastMessage = result;
            log?.Invoke("[Min] med-grant granted=" + granted + "/" + items.Count);
            finish?.Invoke(result);
        }

        private static List<Item> BuildBatch(ItemFactory factory, string templateId, int count)
        {
            var batch = new List<Item>(4);
            int remaining = Mathf.Max(1, count);

            while (remaining > 0 && batch.Count < 8)
            {
                Item item = factory.GetPresetItem(templateId);
                if (item == null) break;

                for (int i = 0; i < batch.Count; i++)
                {
                    if (!ReferenceEquals(batch[i], item)) continue;
                    item = CreateFreshItem(factory, templateId);
                    break;
                }

                if (item == null) break;

                int stackMax = Mathf.Max(1, item.StackMaxSize);
                int take = Mathf.Min(remaining, stackMax);
                item.StackObjectsCount = take;
                batch.Add(item);
                remaining -= take;
            }

            return batch;
        }

        private static Item CreateFreshItem(ItemFactory factory, string templateId)
        {
            try
            {
                MethodInfo method = typeof(ItemFactory).GetMethod(
                    "CreateItem",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    new[] { typeof(string), typeof(string), typeof(UnparsedData) },
                    null);

                if (method == null) return null;

                return method.Invoke(
                    factory,
                    new object[] { MongoID.Generate().ToString(), templateId, null }) as Item;
            }
            catch
            {
                return null;
            }
        }

        private static void CollectResourceKeys(Item item, List<ResourceKey> into)
        {
            try
            {
                foreach (Item child in item.GetAllItems())
                {
                    if (child?.Template?.AllResources != null)
                    {
                        into.AddRange(child.Template.AllResources);
                    }
                }

                if (item.Template?.AllResources != null)
                {
                    into.AddRange(item.Template.AllResources);
                }
            }
            catch
            {
            }
        }

        private static bool AddToInventory(Player player, Item item, Action<string> log)
        {
            try
            {
                InventoryController controller = player.InventoryController;
                if (controller == null) return false;

                ItemAddress grid = FindGrid(controller, item);
                if (grid == null)
                {
                    log?.Invoke("[Min] med-no-space " + item.TemplateId);
                    return false;
                }

                ((ItemController)controller).AddAndRaiseEvents(item, grid);
                return true;
            }
            catch (Exception ex)
            {
                log?.Invoke("[Min] med-add-failed " + ex.Message);
                return false;
            }
        }

        private static ItemAddress FindGrid(InventoryController controller, Item item)
        {
            try
            {
                foreach (Item allItem in controller.Inventory.Equipment.GetAllItems())
                {
                    if (!(allItem is CompoundItem compound) || compound.Grids == null) continue;

                    foreach (var grid in compound.Grids)
                    {
                        if (grid == null) continue;
                        ItemAddress location = grid.FindLocationForItem(item);
                        if (location != null) return location;
                    }
                }
            }
            catch
            {
            }

            return null;
        }
    }
}



