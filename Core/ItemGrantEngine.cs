using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using UnityEngine;

namespace SentinelMin.Core
{
    /// <summary>一行发放项：展示名 + 名字关键字（按顺序试） + 兜底模板 id。</summary>
    public sealed class GrantRow
    {
        public string Label;
        public string[] Aliases;
        public string FallbackTpl;

        /// <summary>
        /// 面板上一个「×1」代表多少实物：药/手雷/贵重是 1，弹药一「组」是 120 发。
        /// 引擎按 units 拆分堆叠（120 发若堆叠上限 60 就会拆成两叠）。
        /// </summary>
        public int UnitsPerStep = 1;
    }

    /// <summary>
    /// 「发放到背包」的通用实现：医疗六样与贵重四样共用同一条链路。
    ///
    /// 1. `ItemFactory.GetPresetItem(templateId)` 拿模板实例（复用同一实例时用 `CreateItem` 兜底）
    /// 2. `AddAndRaiseEvents(item, grid)` 落到装备/背包的空格
    /// 3. `ObjectsFactory.LoadBundlesAndCreatePools` 只做 fire-and-forget 预载：物品先进背包，
    ///    图标晚一两秒出现（不阻塞、不等回调，避免卡在「已受理」）
    ///
    /// 名字解析优先用 `Name/ShortName` 关键字模糊找，找不到才用兜底 id；
    /// 兜底 id 也必须真在模板表里，否则造物品会抛「Cannot find template with id …」。
    /// </summary>
    public static class ItemGrantEngine
    {
        public const int MaxPerKind = 3;

        private static readonly Dictionary<string, string> Resolved =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static bool _resolving;
        private static ItemFactory _factory;

        public static void ResetCache()
        {
            Resolved.Clear();
            _resolving = false;
        }

        /// <summary>按 counts 把每一行数量 &gt;0 的物品发一次。</summary>
        public static bool Grant(
            string tag,
            GrantRow[] rows,
            int[] counts,
            Action<string> log,
            out string message,
            out int granted)
        {
            message = null;
            granted = 0;

            try
            {
                if (rows == null || rows.Length == 0)
                {
                    message = "没有可发放的物品";
                    return false;
                }

                Player player = MinGameState.LocalPlayer;
                ItemFactory factory = Singleton<ItemFactory>.Instance;

                if (player == null)
                {
                    message = "还没进战局：发放只在局内可用";
                    return false;
                }

                if (factory == null)
                {
                    message = "物品工厂未就绪";
                    return false;
                }

                _factory = factory;
                ResolveTemplates(tag, rows, factory, log);

                var wanted = new List<KeyValuePair<string, int>>();
                for (int i = 0; i < rows.Length; i++)
                {
                    int count = Mathf.Clamp(i < counts.Length ? counts[i] : 0, 0, MaxPerKind);
                    if (count <= 0) continue;

                    string templateId;
                    if (!Resolved.TryGetValue(rows[i].Label, out templateId) || string.IsNullOrEmpty(templateId))
                    {
                        log?.Invoke("[Min] " + tag + "-missing " + rows[i].Label);
                        continue;
                    }

                    // 一步 = UnitsPerStep 件实物（弹药一组 120 发），引擎再按堆叠上限拆叠。
                    int units = count * Mathf.Max(1, rows[i].UnitsPerStep);
                    wanted.Add(new KeyValuePair<string, int>(templateId, units));
                }

                if (wanted.Count == 0)
                {
                    int selected = 0;
                    for (int i = 0; i < counts.Length; i++) selected += Mathf.Clamp(counts[i], 0, MaxPerKind);
                    log?.Invoke("[Min] " + tag + "-skip reason=no-selection 勾选合计=" + selected);
                    message = "先在右边选 ×1 ~ ×3 再点发放";
                    return false;
                }

                log?.Invoke("[Min] " + tag + "-grant-attempt kinds=" + wanted.Count +
                            " counts=" + string.Join("/", wanted.ConvertAll(p => p.Value).ToArray()));

                granted = GrantNow(tag, factory, player, wanted, log);
                if (granted <= 0)
                {
                    message = "背包空间不足，没能放入";
                    return false;
                }

                PreloadResources(tag, new List<string>(wanted.ConvertAll(p => p.Key)), log);

                message = "已发放 " + granted + " 件到背包";
                return true;
            }
            catch (Exception ex)
            {
                message = "发放失败：" + ex.Message;
                log?.Invoke("[Min] " + tag + "-exception " + ex);
                return false;
            }
        }

        private static void ResolveTemplates(string tag, GrantRow[] rows, ItemFactory factory, Action<string> log)
        {
            if (_resolving) return;
            _resolving = true;

            try
            {
                foreach (GrantRow row in rows)
                {
                    if (row == null || string.IsNullOrEmpty(row.Label)) continue;
                    if (Resolved.ContainsKey(row.Label) && !string.IsNullOrEmpty(Resolved[row.Label])) continue;

                    string found = FindByName(factory, row.Aliases);
                    string source = "name";
                    if (string.IsNullOrEmpty(found))
                    {
                        found = row.FallbackTpl;
                        source = "fallback";
                    }

                    if (!TemplateExists(factory, found))
                    {
                        log?.Invoke("[Min] " + tag + "-resolve " + row.Label + "=MISSING tpl=" + found);
                        Resolved[row.Label] = null;
                        continue;
                    }

                    Resolved[row.Label] = found;
                    log?.Invoke("[Min] " + tag + "-resolve " + row.Label + "=" + found + "(" + source + ")");
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("[Min] " + tag + "-resolve-failed " + ex.Message);
            }
            finally
            {
                _resolving = false;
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

        /// <summary>按关键字在 Name|ShortName 里模糊找，命中多个时取名字最短的那个。</summary>
        private static string FindByName(ItemFactory factory, string[] keys)
        {
            try
            {
                var templates = factory.ItemTemplates;
                if (templates == null || keys == null || keys.Length == 0) return null;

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

        private static int GrantNow(
            string tag,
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
                    log?.Invoke("[Min] " + tag + "-create-failed " + pair.Key + " " + ex.Message);
                    continue;
                }

                if (batch == null || batch.Count == 0)
                {
                    log?.Invoke("[Min] " + tag + "-create-failed " + pair.Key);
                    continue;
                }

                foreach (Item item in batch)
                {
                    if (AddToInventory(tag, player, item, log)) granted++;
                }
            }

            log?.Invoke("[Min] " + tag + "-grant granted=" + granted);
            return granted;
        }

        private static void PreloadResources(string tag, List<string> requestedTemplateIds, Action<string> log)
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

                    Item probe = _factory?.CreateItem(MongoID.Generate(), templateId, null);
                    if (probe == null) continue;
                    CollectResourceKeys(probe, keys);
                }

                if (keys.Count == 0) return;

                log?.Invoke("[Min] " + tag + "-load-start keys=" + keys.Count);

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
                log?.Invoke("[Min] " + tag + "-load-failed " + ex.Message);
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

        private static bool AddToInventory(string tag, Player player, Item item, Action<string> log)
        {
            try
            {
                InventoryController controller = player.InventoryController;
                if (controller == null) return false;

                ItemAddress grid = FindGrid(controller, item);
                if (grid == null)
                {
                    log?.Invoke("[Min] " + tag + "-no-space " + item.TemplateId);
                    return false;
                }

                ((ItemController)controller).AddAndRaiseEvents(item, grid);
                return true;
            }
            catch (Exception ex)
            {
                log?.Invoke("[Min] " + tag + "-add-failed " + ex.Message);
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
