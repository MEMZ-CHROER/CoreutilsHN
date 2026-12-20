using System;
using System.Collections.Generic;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 内核环形日志缓冲（per Computer）：dmesg 读取；
    /// 启动时写入模拟引导序列，unshare/nsenter/ForkBomb/权限拒绝等事件实时追加。
    /// </summary>
    internal static class Dmesg
    {
        internal sealed class Entry
        {
            internal double Time;    // os.timer
            internal string Facility;
            internal string Text;
        }

        private const int Capacity = 256;
        private static readonly Dictionary<Computer, List<Entry>> Buffers =
            new Dictionary<Computer, List<Entry>>();
        private static readonly Dictionary<Computer, bool> Booted =
            new Dictionary<Computer, bool>();
        private static readonly object Sync = new object();

        internal static List<Entry> Get(Computer comp)
        {
            if (comp == null) return null;
            lock (Sync)
            {
                List<Entry> l;
                return Buffers.TryGetValue(comp, out l) ? l : null;
            }
        }

        internal static void Log(OS os, string text)
        {
            if (os == null) return;
            Log((os.connectedComp ?? os.thisComputer), os.timer, "coreutils", text);
        }

        internal static void Log(Computer comp, double time, string facility, string text)
        {
            if (comp == null || string.IsNullOrEmpty(text)) return;
            lock (Sync)
            {
                List<Entry> l;
                if (!Buffers.TryGetValue(comp, out l))
                {
                    l = new List<Entry>();
                    Buffers[comp] = l;
                }
                l.Add(new Entry { Time = time, Facility = facility, Text = text });
                if (l.Count > Capacity) l.RemoveRange(0, l.Count - Capacity);
            }
        }

        /// <summary>首次访问时写入模拟引导序列（用计算机指纹做种子，同一台机器每次一致）。</summary>
        internal static void EnsureBoot(OS os)
        {
            if (os == null) return;
            var comp = os.connectedComp ?? os.thisComputer;
            if (comp == null) return;
            lock (Sync)
            {
                bool b;
                if (Booted.TryGetValue(comp, out b) && b) return;
                Booted[comp] = true;
            }
            int seed = 0;
            string id = (comp.idName ?? comp.ip ?? "hn");
            for (int i = 0; i < id.Length; i++) seed = seed * 31 + id[i];
            var rnd = new Random(seed);
            double t = 0.0;
            var lines = new List<string>
            {
                "Hacknet Kernel 1.0.0-hn (build@" + comp.ip + ") booting",
                "BIOS-provided physical RAM map: " + Math.Max(os.totalRam, 256) + "MB usable",
                "Initializing cgroup subsys cpuset",
                "CPU: " + (2 + rnd.Next(7)) + " cores, " + (1200 + rnd.Next(24) * 100) + "MHz",
                "Memory: " + Math.Max(os.totalRam, 256) + "M available",
                "Console: colour dummy device 80x25",
                "hacknet-fs: mounted root (hgfs filesystem)",
                "devtmpfs: initialized",
                "random: init done",
                "netmap: registered " + os.netMap.nodes.Count + " visible hosts",
                (comp.users.Count > 1 ? "Multi-user enabled, " + comp.users.Count + " accounts" : "Single-user session"),
                (comp.adminIP == comp.ip ? "Admin console attached locally" : "Remote administration via " + comp.adminIP),
                "Freeing unused kernel memory: 256K"
            };
            foreach (var s in lines)
            {
                t += 0.02 + rnd.NextDouble() * 0.35;
                Log(comp, t, "kernel", s);
            }
        }

        /// <summary>权限拒绝等内核事件快捷入口。</summary>
        internal static void LogDeny(OS os, string op, string target)
        {
            Log(os, "hacknet-fs: permission denied: " + op + " " + target);
        }
    }
}
