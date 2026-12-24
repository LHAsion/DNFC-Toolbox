using System;
using System.Collections.Generic;
using System.Text;

namespace Dnfclf
{
    public sealed class JobSpec
    {
        public int Id { get; private set; }
        public string Name { get; private set; }
        public string EnumName { get; private set; }

        public JobSpec(int id, string name, string enumName)
        {
            Id = id;
            Name = name;
            EnumName = enumName;
        }
    }

    public static class JobCatalog
    {
        private static readonly JobSpec[] AllJobs = new JobSpec[]
        {
            new JobSpec(0, "鬼剑士", "Swordman"),
            new JobSpec(1, "格斗家", "Fighter"),
            new JobSpec(2, "男枪手", "Gunner"),
            new JobSpec(3, "魔法师", "Mage"),
            new JobSpec(4, "光职者", "Priest"),
            new JobSpec(5, "女枪手", "ATGunner")
        };

        private static readonly Dictionary<int, JobSpec> ById = BuildMap();

        private static Dictionary<int, JobSpec> BuildMap()
        {
            Dictionary<int, JobSpec> map = new Dictionary<int, JobSpec>(AllJobs.Length);
            for (int i = 0; i < AllJobs.Length; i++)
                map[AllJobs[i].Id] = AllJobs[i];
            return map;
        }

        public static IReadOnlyList<JobSpec> All
        {
            get { return AllJobs; }
        }

        public static bool IsValid(int id)
        {
            return ById.ContainsKey(id);
        }

        public static string GetName(int id)
        {
            JobSpec spec;
            return ById.TryGetValue(id, out spec) ? spec.Name : ("未知(" + id + ")");
        }

        public static List<int> NormalizeJobs(IEnumerable<int> jobs)
        {
            List<int> result = new List<int>();
            if (jobs == null)
                return result;
            HashSet<int> seen = new HashSet<int>();
            foreach (int id in jobs)
            {
                if (!ById.ContainsKey(id) || seen.Contains(id))
                    continue;
                seen.Add(id);
                result.Add(id);
            }
            result.Sort();
            // 全选等价于不限制（空列表表示“全部”）。
            if (result.Count >= AllJobs.Length)
                result.Clear();
            return result;
        }

        public static string FormatSelection(IList<int> jobs)
        {
            if (jobs == null || jobs.Count == 0 || jobs.Count >= AllJobs.Length)
                return "全部";
            if (jobs.Count == 1)
                return GetName(jobs[0]);
            if (jobs.Count == 2)
                return GetName(jobs[0]) + "、" + GetName(jobs[1]);
            return GetName(jobs[0]) + "、" + GetName(jobs[1]) + "等 " + jobs.Count + " 项";
        }
    }
}
