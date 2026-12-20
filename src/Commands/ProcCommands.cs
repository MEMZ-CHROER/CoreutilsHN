using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class ProcCommands
    {
        internal static void Register()
        {
            Commands.Add("top", Top);
            Commands.Add("ps", Ps);
            Commands.Add("pstree", Pstree);
        }

        private static int Ps(Ctx c, string[] a)
        {
            bool aux = false, e = false, f = false;
            int pid = -1;
            string nameFilter = null;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-a") aux = true;
                else if (x == "-x") { }
                else if (x == "-e") e = true;
                else if (x == "-f") f = true;
                else if (x == "-u") { i++; }
                else if (x == "-p" && i + 1 < a.Length)
                {
                    if (int.TryParse(a[++i], out pid)) { }
                    else pid = -1;
                    continue;
                }
                else if (x == "-C" && i + 1 < a.Length) { nameFilter = a[++i]; continue; }
                else if (x == "-h") { c.Err.WriteLine("Usage: ps [-a] [-x] [-e] [-f] [-p PID] [-c NAME]"); return 0; }
                else if (x.StartsWith("-") && x.Length > 1) continue;
                else if (int.TryParse(x, out int v)) { pid = v; }
                else if (x[0] != '-') nameFilter = x;
            }
            var os = c.Os;
            if (os.exes == null || os.exes.Count == 0) return 0;
            var sb = new StringBuilder();
            if (f) sb.Append("  USER       PID  NI %CPU %MEM  COMMAND\n");
            else   sb.Append("  PID  NI    NAME\n");
            for (int i = 0; i < os.exes.Count; i++)
            {
                var exe = os.exes[i];
                if (pid > 0 && exe.PID != pid) continue;
                if (nameFilter != null && exe.IdentifierName != null &&
                    !exe.IdentifierName.Contains(nameFilter)) continue;
                var meta = ProcMetaStore.Get(os, exe);
                int ni = meta != null ? meta.Nice : 0;
                if (f)
                {
                    sb.Append(string.Format("admin   {0,5} {1,3}  {2,4}  {3,4}  {4}\n",
                        exe.PID, ni, "0.0", "0.0", exe.IdentifierName ?? ""));
                }
                else
                {
                    sb.Append(string.Format("{0,-6} {1,3} {2}\n", exe.PID, ni, exe.IdentifierName ?? ""));
                }
            }
            c.Out.Write(sb.ToString());
            return 0;
        }

        private static int Top(Ctx c, string[] a)
        {
            bool batch = false, sortRam = true;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-b" || a[i] == "--batch") batch = true;
                else if (a[i] == "-o")
                {
                    if (i + 1 < a.Length)
                    {
                        string cols = a[++i];
                        sortRam = cols.Contains("mem") || cols.Contains("rss");
                    }
                }
            }
            var os = c.Os;
            int total = os.totalRam;
            int avail = os.ramAvaliable;
            int used = total - avail;
            int exes = os.exes != null ? os.exes.Count : 0;
            c.Out.WriteLine("Tasks: " + exes + " total (0 running)");
            c.Out.WriteLine("Ram:   " + total + "M total, " + used + "M used, " + avail + "M free");
            c.Out.WriteLine("Cpu(s): " + Math.Round((used * 100f) / (total + 1), 1) + "%");
            c.Out.WriteLine();
            c.Out.WriteLine("  PID   USER  RAM  NAME");
            var list = new List<ExeModule>();
            if (os.exes != null)
            {
                foreach (var e in os.exes) list.Add(e);
            }
            list.Sort(delegate(ExeModule a1, ExeModule b1)
            {
                return b1.ramCost.CompareTo(a1.ramCost);
            });
            foreach (var e in list)
            {
                string layer = "";
                var owner = UnshareManager.GetRamOwner(e);
                if (owner != null) layer = " [unshare L" + owner.Depth + "]";
                var meta = ProcMetaStore.Get(os, e);
                int ni = meta != null ? meta.Nice : 0;
                string niTag = ni != 0 ? " NI=" + ni : "";
                c.Out.WriteLine(string.Format("{0,4}  admin {1,4}  {2}{3}{4}",
                    e.PID, e.ramCost, e.IdentifierName ?? "", layer, niTag));
            }
            return 0;
        }

        private static int Pstree(Ctx c, string[] a)
        {
            var os = c.Os;
            var sb = new StringBuilder();
            void Draw(ExeModule exe, int depth)
            {
                if (exe == null) return;
                sb.Append(new string(' ', depth * 2));
                sb.Append(exe.IdentifierName ?? "?");
                sb.Append(" (");
                sb.Append(exe.PID);
                sb.Append(")");
                var owner = UnshareManager.GetRamOwner(exe);
                if (owner != null) sb.Append(" [ns L" + owner.Depth + "]");
                sb.Append('\n');
                // 子进程：在该层内被分配的进程
                if (owner != null && os.exes != null)
                {
                    for (int i = 0; i < os.exes.Count; i++)
                    {
                        var child = os.exes[i];
                        if (child == exe || child == null) continue;
                        if (UnshareManager.IsOwnedByLayer(child, owner))
                            Draw(child, depth + 1);
                    }
                }
            }
            c.Out.WriteLine("pstree");
            if (os.exes != null)
            {
                for (int i = 0; i < os.exes.Count; i++)
                {
                    var e = os.exes[i];
                    var owner = UnshareManager.GetRamOwner(e);
                    if (owner == null)
                        Draw(e, 0);
                }
            }
            c.Out.Write(sb.ToString());
            return 0;
        }
    }
}
