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

        /// <summary>
        /// 每样医疗的候选关键字（按顺序试）。MULE 的展示名是「M.U.L.E.」，搜 mule 搜不到，
        /// 所以补了内部名 3-(b-tg)。
        /// </summary>
        private static readonly string[][] AliasKeys =
        {
            new[] { "ifak" },
            new[] { "grizzly" },
            new[] { "propital" },
            new[] { "adrenaline" },
            new[] { "splint" },
            new[] { "m.u.l.e", "mule", "b-tg" },
        };

        /// <summary>名字搜不到时的兜底 tpl（取自 SPT_Data/database/templates/items.json 的 _id）。</summary>
        private static readonly string[] FallbackTpl =
        {
            "590c678286f77426c9660122", // item_meds_medkit_ifak
            "590c657e86f77412b013051d", // AMK_Grizzly
            "5c0e530286f7747fa1419862", // Propital
            "5c10c8fd86f7743d7d706df3", // Adrenaline
            "5af0454c86f7746bf20992e8", // item_meds_alusplint
            "5ed515c8d380ab312177c0fa", // 3-(b-TG) = MULE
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

                _factoryInstance = factory;
                ResolveTemplates(factory, log);

                var wanted = new List<KeyValuePair<string, int>>();
                for (int i = 0; i < 6; i++)
                {
                    int count = Mathf.Clamp(settings.MedCounts[i], 0, 3);
                    if (count <= 0) continue;

                    string templateId = _resolved[i];
                    if (string.IsNullOrEmpty(templateId))
                    {
                        log?.Invoke("[Min] med-missing " + Labels[i]);
                        continue;
                    }

                    wanted.Add(new KeyValuePair<string, int>(templateId, count));
                }

                if (wanted.Count == 0)
                {
                    message = "没有可发放的医疗（勾选为 0 或模板缺失）";
                    return false;
                }

                log?.Invoke("[Min] med-grant-attempt kinds=" + wanted.Count +
                            " counts=" + string.Join("/", wanted.ConvertAll(p => p.Value).ToArray()));

                // 不再走协程 + 等 bundle：那条路一旦 LoadBundlesAndCreatePools 不回调就永远停在
                // 「已受理」。现在同步造 + 同步入包，资源加载改成 fire-and-forget，物品先进背包
                // （图标可能晚一两秒出现，不影响使用）。
                int granted = GrantNow(factory, player, wanted, log);
                LastGranted = granted;

                if (granted <= 0)
                {
                    message = "背包空间不足，没能放入";
                    return false;
                }

                PreloadResources(new List<string>(wanted.ConvertAll(p => p.Key)), log);

                message = "已发放 " + granted + " 件到背包";
                LastMessage = message;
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

                    string found = FindByName(factory, AliasKeys[i]);
                    string source = "name";
                    if (string.IsNullOrEmpty(found))
                    {
                        found = FallbackTpl[i];
                        source = "fallback";
                    }

                    // 兜底 id 也必须真在模板表里，否则造物品会抛
                    // 「Cannot find template with id …」把整次发放带崩。
                    if (!TemplateExists(factory, found))
                    {
                        log?.Invoke("[Min] med-resolve " + Labels[i] + "=MISSING tpl=" + found);
                        _resolved[i] = null;
                        continue;
                    }

                    _resolved[i] = found;
                    log?.Invoke("[Min] med-resolve " + Labels[i] + "=" + found + "(" + source + ")");
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("[Min] med-resolve-failed " + ex.Message);
            }
        }

        private static bool TemplateExists(ItemFactory factory, string templateId)
        {
            try
            {
                if (factory?.ItemTemplates == null || string.IsNullOrEmpty(templateId)) return false;
                return factory.ItemTemplates.ContainsKey(new MongoID(templateId));
            }
            catch
            {
                return false;
            }
        }

        private static string FindByName(ItemFactory factory, string[] keys)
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

                    string name = template.Name ?? string.Empty;
                    string shortName = template.ShortName ?? string.Empty;
                    string haystack = (name + "|" + shortName).ToLowerInvariant();

                    bool hit = false;
                    for (int k = 0; k < keys.Length && !hit; k++)
                    {
                        if (haystack.Contains(keys[k])) hit = true;
                    }
                    if (!hit) continue;

                    // 名字里含关键字可能命中多个（splint / splint_alu…），取名字最短的那个。
                    if (name.Length < bestLength)
                    {
                        bestLength = name.Length;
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

        /// <summary>同步造物品并直接入包（不再等 bundle，避免卡在「已受理」）。</summary>
        private static int GrantNow(
            ItemFactory factory,
            Player player,
            List<KeyValuePair<string, int>> wanted,
            Action<string> log)
        {
            int granted = 0;

            foreach (var pair in wanted)
            {
                List<Item> batch;
                try
                {
                    batch = BuildBatch(factory, pair.Key, pair.Value);
                }
                catch (Exception ex)
                {
                    // 模板 id 失效只跳过这一样，其余照发
                    log?.Invoke("[Min] med-create-failed " + pair.Key + " " + ex.Message);
                    continue;
                }

                if (batch == null || batch.Count == 0)
                {
                    log?.Invoke("[Min] med-create-failed " + pair.Key);
                    continue;
                }

                foreach (Item item in batch)
                {
                    if (AddToInventory(player, item, log)) granted++;
                }
            }

            log?.Invoke("[Min] med-grant granted=" + granted);
            return granted;
        }

        /// <summary>资源预载改成 fire-and-forget：不阻塞发放，图标晚一点出现即可。</summary>
        private static ItemFactory _factoryInstance;

        private static void PreloadResources(
            List<string> requestedTemplateIds,
            Action<string> log)
        {
            try
            {
                ObjectsFactory poolManager = MinGameState.PoolManager;
                if (poolManager == null) return;

                var keys = new List<ResourceKey>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string templateId in requestedTemplateIds)
                {
                    if (string.IsNullOrEmpty(templateId)) continue;
                    if (!seen.Add(templateId)) continue;

                    Item probe = _factoryInstance?.CreateItem(MongoID.Generate(), templateId, null);
                    if (probe == null) continue;
                    CollectResourceKeys(probe, keys);
                }

                if (keys.Count == 0) return;

                log?.Invoke("[Min] med-load-start keys=" + keys.Count);

                poolManager.LoadBundlesAndCreatePools(
                    ObjectsFactory.PoolsCategory.Raid,
                    ObjectsFactory.AssemblyType.Local,
                    keys.ToArray(),
                    Diz.Jobs.JobYieldPriority.Low,
                    null,
                    ObjectsFactory.DefaultCancellationToken);
            }
            catch (Exception ex)
            {
                log?.Invoke("[Min] med-load-failed " + ex.Message);
            }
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







