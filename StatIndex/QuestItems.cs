using System;
using System.Collections.Generic;
using System.Linq;
using EFT.Quests;

namespace StatIndex
{
    // What the player's quests ask for, read from their quest list:
    // - Collector (Kappa) hand-over items, else statindex-data.json until that quest is in the list
    // - every item a quest wants found or handed over, for keys no lock uses
    internal static class QuestItems
    {
        private static ConditionalTemplatesCollection<QuestTemplate> _source;
        private static int _count = -1;
        private static HashSet<string> _collector;
        private static HashSet<string> _wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static int Version { get; private set; }

        public static bool Collector(string id) => (_collector ?? Shipped.Collector).Contains(id);

        public static bool Wants(string id) => _wanted.Contains(id) || Shipped.QuestKeys.Contains(id);

        public static void Check()
        {
            ConditionalTemplatesCollection<QuestTemplate> quests = ConditionalTemplatesStorage.Instance?.GlobalQuestTemplates;
            int count = quests == null ? 0 : quests.Count;
            if (count == 0 || _source != null && Interop.Same(_source, quests) && _count == count) return;
            Read(quests);
            _source = quests;
            _count = count;
        }

        // Collector = quest rewarding the biggest secure container; ties go to the most hand-over items.
        private static void Read(ConditionalTemplatesCollection<QuestTemplate> quests)
        {
            var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> collector = null;
            int most = 0;
            foreach (var quest in quests._templates)
            {
                if (quest == null) continue;
                var handOver = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (quest.Conditions != null && quest.Conditions.TryGetValue(EQuestStatus.AvailableForFinish, out var conditions))
                {
                    foreach (var condition in Interop.Items<Condition>(conditions))
                    {
                        bool give = condition?.TryCast<ConditionHandoverItem>() != null;
                        if (!give && condition?.TryCast<ConditionFindItem>() == null) continue;
                        foreach (string id in condition.Cast<ConditionItem>().target ?? Array.Empty<string>())
                        {
                            if (string.IsNullOrEmpty(id)) continue;
                            all.Add(id);
                            if (give) handOver.Add(id);
                        }
                    }
                }

                int cells = SecureCells(quest);
                if (cells == 0 || cells < most || cells == most && collector != null && handOver.Count <= collector.Count) continue;
                most = cells;
                collector = handOver;
            }
            if (collector != null && collector.Count == 0) collector = null;

            bool same = _wanted.SetEquals(all) && (collector == null ? _collector == null : _collector != null && _collector.SetEquals(collector));
            if (same) return;
            _wanted = all;
            _collector = collector;
            Version++;
            Plugin.Log.LogInfo($"Your quest list: {quests.Count} quests, Collector "
                               + (collector != null ? $"asks for {collector.Count} items" : "not in it yet, using the shipped list"));
        }

        private static int SecureCells(QuestTemplate quest)
        {
            if (quest.Rewards == null || !quest.Rewards.TryGetValue(EQuestStatus.Success, out var rewards)) return 0;
            return Interop.Items<QuestReward>(rewards)
                .Where(reward => reward?.items != null)
                .SelectMany(reward => reward.items)
                .Select(item => item == null ? null : Interop.IdText(item._tpl))
                .Where(id => id != null)
                .Select(id => Catalog.ById.TryGetValue(id, out var stats) && stats.IsSecure ? stats.Cells : 0)
                .DefaultIfEmpty(0).Max();
        }
    }
}
