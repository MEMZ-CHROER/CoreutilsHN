using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 系统信息套件：dmesg / vmstat / iostat / lscpu / lspci / lsmod。
    /// 数据全部按目标计算机状态模拟（RAM/端口/链接/unshare 层），同一机器输出稳定。
    /// </summary>
    internal static class SysDiagCommands
    {
        internal static void Register()
        {
            Commands.Add("dmesg", DmesgCmd);
            Commands.Add("vmstat", Vmstat);
            Commands.Add("iostat", Iostat);
            Commands.Add("lscpu", Lscpu);
            Commands.Add("lspci", Lspci);
            Commands.Add("lsmod", Lsmod);
        }

        private static int DmesgCmd(Ctx c, string[] a)
        {
            bool clear = false, human = false, follow = false;
            int level = -1;
            var os = c.Os;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-c" || x == "--clear") clear = true;
                else if (x == "-h" || x == "--human") human = true;
                else if (x == "-w" || x == "--follow") follow = true;
                else if (x == "-l" || x == "--level")
                {
                    if (i + 1 < a.Length) { int.TryParse(a[++i], out level); }
                }
                else if (x.StartsWith("--level=")) { int.TryParse(x.Substring(8), out level); }
                else if (x == "--help")
                {
                    c.Out.WriteLine("Usage: dmesg [-c] [-h] [-l LEVEL]");
                    return 0;
                }
            }
            Dmesg.EnsureBoot(os);
            var comp = c.Target;
            var list = Dmesg.Get(comp);
            var sb = new StringBuilder();
            if (list != null)
            {
                foreach (var e in list)
                {
                    if (level >= 0 && e.Facility != "kernel") continue;
                    double t = e.Time;
                    int sec = (int)t;
                    int us = (int)((t - sec) * 1000000);
                    sb.Append('[');
                    sb.Append(sec.ToString().PadLeft(8));
                    sb.Append('.');
                    sb.Append(us.ToString("D6"));
                    sb.Append("] ").Append(e.Text).Append('\n');
                }
            }
            c.Out.Write(sb.ToString());
            if (clear)
            {
                // 清空 = 只留新引导标记
                Dmesg.Log(comp, os.timer, "kernel", "-- log cleared --");
            }
            if (follow) c.Out.WriteLine("(follow: Hacknet has no live kernel stream — single snapshot shown)");
            return 0;
        }

        private static int Vmstat(Ctx c, string[] a)
        {
            var os = c.Os;
            int total = Math.Max(os.totalRam, 1);
            int free = Math.Max(os.ramAvaliable, 0);
            int used = total - free;
            var comp = c.Target;
            var rnd = new Random(StableSeed(comp));
            int buff = 2 + rnd.Next(total / 16 + 1);
            int cache = 3 + rnd.Next(total / 8 + 1);
            int si = rnd.Next(3), so = rnd.Next(2);
            int bi = 40 + rnd.Next(400), bo = 20 + rnd.Next(200);
            int cs = 200 + rnd.Next(3000);
            int us = Math.Min(99, used * 100 / total);
            int sy = Math.Min(100 - us, 2 + rnd.Next(8));
            int idl = Math.Max(0, 100 - us - sy);
            int wa = rnd.Next(2);
            c.Out.WriteLine("procs -----------memory---------- ---swap-- -----io---- -system-- ------cpu-----");
            c.Out.WriteLine(" r  b   swpd   free   buff  cache   si   so    bi    bo   in   cs us sy id wa st");
            c.Out.WriteLine(string.Format(
                "{0,2} {1,2} {2,6} {3,6} {4,6} {5,6} {6,4} {7,4} {8,5} {9,5} {10,4} {11,4} {12,2} {13,2} {14,2} {15,2} {16,2}",
                1 + rnd.Next(3), rnd.Next(2), 0, free, buff, cache, si, so, bi, bo,
                40 + rnd.Next(200), cs, us, sy, idl, wa, 0));
            return 0;
        }

        private static int Iostat(Ctx c, string[] a)
        {
            var os = c.Os;
            var comp = c.Target;
            var rnd = new Random(StableSeed(comp) + 7);
            int total = Math.Max(os.totalRam, 1);
            c.Out.WriteLine("Linux 1.0.0-hn (hacknet) \t" + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + " UTC\t_hn_\t(" + (2 + rnd.Next(7)) + " CPU)");
            c.Out.WriteLine();
            c.Out.WriteLine("avg-cpu:  %user   %nice %system %iowait  %steal   %idle");
            c.Out.WriteLine(string.Format("           {0,5}.{1,2} {2,5}.{3,2} {4,5}.{5,2} {6,5}.{7,2} {8,5}.{9,2} {10,5}.{11,2}",
                rnd.Next(60), rnd.Next(10) * 10, rnd.Next(5), rnd.Next(10) * 10,
                rnd.Next(30), rnd.Next(10) * 10, rnd.Next(5), rnd.Next(10) * 10, 0, 0,
                rnd.Next(40) + 20, rnd.Next(10) * 10));
            c.Out.WriteLine();
            c.Out.WriteLine("Device            tps    kB_read/s    kB_wrtn/s    kB_read    kB_wrtn");
            string disk = "hgfs0";
            c.Out.WriteLine(string.Format("{0,-12} {1,8} {2,12:F2} {3,12:F2} {4,10} {5,10}",
                disk, rnd.Next(30) + 5, rnd.Next(500), rnd.Next(300), rnd.Next(999999), rnd.Next(555555)));
            return 0;
        }

        private static int Lscpu(Ctx c, string[] a)
        {
            var comp = c.Target;
            var rnd = new Random(StableSeed(comp));
            int cores = 2 + rnd.Next(7);
            int mhz = 1200 + rnd.Next(24) * 100;
            string model = new[] { "Intel Core i5-4xxx", "Intel Xeon E3-12xx", "AMD Athlon II x2", "Intel Core i7-4770K", "Virtual CPU" }[rnd.Next(5)];
            var sb = new StringBuilder();
            sb.AppendLine("Architecture:          i386");
            sb.AppendLine("Byte Order:            Little Endian");
            sb.AppendLine("CPU(s):                " + cores);
            sb.AppendLine("On-line CPU(s) list:   0-" + (cores - 1));
            sb.AppendLine("Thread(s) per core:    " + (1 + rnd.Next(2)));
            sb.AppendLine("Core(s) per socket:    " + Math.Max(1, cores / 2));
            sb.AppendLine("Socket(s):             1");
            sb.AppendLine("Vendor ID:             " + (model.StartsWith("AMD") ? "AuthenticAMD" : "GenuineIntel"));
            sb.AppendLine("CPU family:            " + (6 + rnd.Next(4)));
            sb.AppendLine("Model:                 " + rnd.Next(90));
            sb.AppendLine("Model name:            " + model);
            sb.AppendLine("CPU MHz:               " + mhz);
            sb.AppendLine("CPU max MHz:           " + (mhz + 400));
            sb.AppendLine("Virtualization:        hacknet-vm");
            sb.Append("Flags:                 fpu vme de pse tsc msr pae mce cx8 apic sep mtrr mca cmov pat");
            c.Out.WriteLine(sb.ToString());
            return 0;
        }

        private static int Lspci(Ctx c, string[] a)
        {
            var comp = c.Target;
            var rnd = new Random(StableSeed(comp) + 3);
            var devs = new List<string>
            {
                "00:00.0 Host bridge: Hacknet Virtual Host Bridge",
                "00:01.0 VGA compatible controller: HN Graphics Adapter (rev 02)",
                "00:02.0 Ethernet controller: HN Virtual Ethernet (rev 01)",
                "00:03.0 Network controller: PortExploit Wireless Interface",
                "00:14.0 USB controller: HN USB xHCI Host Controller",
                "00:1f.2 SATA controller: HN Virtual SATA Controller (rev 03)"
            };
            if (comp.portsOpen != null && comp.portsOpen.Count > 0)
                devs.Add("00:1f.3 Communication controller: HN Modem (services open: " + comp.portsOpen.Count + ")");
            bool kvm = false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] == "-k" || a[i] == "--kernel-drivers") kvm = true;
            foreach (var d in devs)
            {
                c.Out.WriteLine(d + (kvm ? "  (driver: hn-virt)" : ""));
            }
            return 0;
        }

        private static int Lsmod(Ctx c, string[] a)
        {
            var os = c.Os;
            var comp = c.Target;
            var mods = new List<string[]>
            {
                new[] { "hacknet_fs", "28672", "1" },
                new[] { "portexploits", "20480", "3" },
                new[] { "netmap_core", "36864", "1" },
                new[] { "hn_tcp", "24576", "0" }
            };
            // unshare 命名空间层作为模块显示
            int layers = 0;
            if (os.exes != null)
                foreach (var e in os.exes) if (e is UnshareExe && ((UnshareExe)e).Active) layers++;
            if (layers > 0)
                mods.Add(new[] { "hn_unshare", "16384", layers.ToString() });
            if (comp.proxyActive) mods.Add(new[] { "hn_proxy", "8192", "1" });
            if (comp.firewall != null && !comp.firewall.solved) mods.Add(new[] { "hn_firewall", "12288", "1" });
            c.Out.WriteLine("Module                  Size  Used by");
            foreach (var m in mods)
                c.Out.WriteLine(string.Format("{0,-22} {1,6}  {2}", m[0], m[1], m[2]));
            return 0;
        }

        private static int StableSeed(Computer comp)
        {
            string id = (comp != null ? (comp.idName ?? comp.ip ?? "hn") : "hn");
            int seed = 17;
            for (int i = 0; i < id.Length; i++) seed = seed * 31 + id[i];
            return seed;
        }
    }
}
