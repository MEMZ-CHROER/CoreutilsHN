using System;
using System.Collections.Generic;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 进程元数据：Hacknet 的 ExeModule 没有 nice/affinity/ionice，
    /// 这里用 (OS, ExeModule) 键的静态表模拟，addExe 时自动盖章默认值。
    /// 供 nice/renice/taskset/ionice 读写、ps -l / top 显示 NI 列。
    /// </summary>
    internal sealed class ProcMeta
    {
        internal int Nice;              // -20..19
        internal string CpuAffinity;    // 如 "0-3" / "0,2"；null = 全部
        internal int IoClass;           // 0=none 1=realtime 2=best-effort 3=idle
        internal int IoPriority;        // 0..7（class 内优先级）
        internal double StartTime;      // os.timer 快照

        internal static ProcMeta Default()
        {
            return new ProcMeta { Nice = 0, CpuAffinity = null, IoClass = 2, IoPriority = 4, StartTime = 0.0 };
        }

        internal string IoClassString()
        {
            switch (IoClass)
            {
                case 1: return "rt";
                case 2: return "be";
                case 3: return "idle";
                default: return "none";
            }
        }
    }

    internal static class ProcMetaStore
    {
        private static readonly Dictionary<OS, Dictionary<ExeModule, ProcMeta>> Store =
            new Dictionary<OS, Dictionary<ExeModule, ProcMeta>>();
        private static readonly object Sync = new object();

        /// <summary>取元数据；不存在则惰性创建默认值（游戏原生 addExe 路径没经过我们的 prefix 盖章也能工作）。</summary>
        internal static ProcMeta Get(OS os, ExeModule exe)
        {
            if (os == null || exe == null) return null;
            lock (Sync)
            {
                Dictionary<ExeModule, ProcMeta> d;
                if (!Store.TryGetValue(os, out d)) return null;
                ProcMeta m;
                if (!d.TryGetValue(exe, out m)) return null;
                return m;
            }
        }

        internal static ProcMeta GetOrCreate(OS os, ExeModule exe)
        {
            if (os == null || exe == null) return null;
            lock (Sync)
            {
                Dictionary<ExeModule, ProcMeta> d;
                if (!Store.TryGetValue(os, out d))
                {
                    d = new Dictionary<ExeModule, ProcMeta>();
                    Store[os] = d;
                }
                ProcMeta m;
                if (!d.TryGetValue(exe, out m))
                {
                    m = ProcMeta.Default();
                    m.StartTime = os.timer;
                    d[exe] = m;
                }
                return m;
            }
        }

        /// <summary>addExe 盖章：新进程拿到默认 nice/io（已在表中的不覆盖，保留 renice 过的值）。</summary>
        internal static void Stamp(OS os, ExeModule exe)
        {
            if (os == null || exe == null) return;
            GetOrCreate(os, exe);
        }

        internal static void Remove(OS os, ExeModule exe)
        {
            if (os == null || exe == null) return;
            lock (Sync)
            {
                Dictionary<ExeModule, ProcMeta> d;
                if (!Store.TryGetValue(os, out d)) return;
                d.Remove(exe);
                if (d.Count == 0) Store.Remove(os);
            }
        }

        internal static void RemoveOs(OS os)
        {
            if (os == null) return;
            lock (Sync) { Store.Remove(os); }
        }

        /// <summary>每帧清理：exe 已死就移除元数据（UpdatePostfix 调用，游戏线程安全）。</summary>
        internal static void Prune(OS os)
        {
            if (os == null || os.exes == null) return;
            lock (Sync)
            {
                Dictionary<ExeModule, ProcMeta> d;
                if (!Store.TryGetValue(os, out d)) return;
                var dead = new List<ExeModule>();
                foreach (var kv in d)
                {
                    var e = kv.Key;
                    if (e == null || e.needsRemoval) dead.Add(e);
                    else if (!os.exes.Contains(e)) dead.Add(e);
                }
                for (int i = 0; i < dead.Count; i++) d.Remove(dead[i]);
                if (d.Count == 0) Store.Remove(os);
            }
        }
    }
}
