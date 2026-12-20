using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 进程资源与调度：nice / renice / taskset / ionice（写 ProcMeta，ps/top 显示 NI）；
    /// fuser / lsof / pmap / pwdx / killall5（基于 os.exes 与 Nano 占用表）。
    /// </summary>
    internal static class ProcCtlCommands
    {
        internal static void Register()
        {
            Commands.Add("nice", Nice);
            Commands.Add("renice", Renice);
            Commands.Add("taskset", Taskset);
            Commands.Add("ionice", Ionice);
            Commands.Add("fuser", Fuser);
            Commands.Add("lsof", Lsof);
            Commands.Add("pmap", Pmap);
            Commands.Add("pwdx", Pwdx);
            Commands.Add("killall5", Killall5);
        }

        private static int Nice(Ctx c, string[] a)
        {
            int adjust = 10;
            var rest = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-n" && i + 1 < a.Length) { int.TryParse(a[++i], out adjust); continue; }
                if (x.StartsWith("--adjustment=")) { int.TryParse(x.Substring(13), out adjust); continue; }
                if (x.StartsWith("-") && x.Length > 1 && char.IsDigit(x[1]))
                { int.TryParse(x.Substring(1), out adjust); continue; }
                if (x.Length > 1 && x[0] == '-' && x[1] != '-') continue;
                if (x == "--") continue;
                rest.Add(x);
            }
            if (rest.Count == 0)
            {
                // 无命令：打印当前 nice
                c.Out.WriteLine("0");
                return 0;
            }
            // 前缀方式执行命令无法改变已创建进程的 nice（进程已存在），
            // 改为：执行前注入 ThreadStatic 的"下一个 addExe 的 nice"
            ProcCtl.NextNice = adjust;
            try
            {
                return Shell.ExecArgv(c.Os, rest.ToArray(), c.Out, c.Err);
            }
            finally
            {
                ProcCtl.NextNice = null;
            }
        }

        private static int Renice(Ctx c, string[] a)
        {
            int prio; bool hasPrio = false;
            var targets = new List<string>();
            bool pidMode = true;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-n") { pidMode = false; continue; }
                if (x == "-p") { pidMode = true; continue; }
                if (x == "-u") { pidMode = false; continue; }
                if (x.Length > 1 && x[0] == '-' && x[1] != '-') continue;
                if (!hasPrio && int.TryParse(x, out prio)) { hasPrio = true; ProcCtlPending = prio; continue; }
                targets.Add(x);
            }
            if (!hasPrio || targets.Count == 0)
            {
                c.Err.WriteLine("Usage: renice PRIORITY [-p PID...] [-u USER...]");
                return 1;
            }
            int rc = 0;
            var os = c.Os;
            foreach (var t in targets)
            {
                ExeModule exe = null;
                int pid;
                if (int.TryParse(t, out pid))
                {
                    foreach (var e in os.exes) if (e.PID == pid) { exe = e; break; }
                }
                else
                {
                    foreach (var e in os.exes)
                        if (e.IdentifierName != null && e.IdentifierName.Contains(t)) { exe = e; break; }
                }
                if (exe == null)
                {
                    c.Err.WriteLine("renice: failed to set priority for " + t + ": No such process");
                    rc = 1;
                    continue;
                }
                var m = ProcMetaStore.GetOrCreate(os, exe);
                m.Nice = Math.Max(-20, Math.Min(19, ProcCtlPending));
                c.Out.WriteLine(string.Format("{0}: old priority 0, new priority {1}", exe.PID, m.Nice));
            }
            return rc;
        }

        [ThreadStatic] private static int ProcCtlPending;

        private static int Taskset(Ctx c, string[] a)
        {
            var rest = new List<string>();
            string mask = null;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-p" || x == "-c" || x == "-a") continue;
                if (x.Length > 1 && x[0] == '-' && x[1] != '-') continue;
                if (mask == null) { mask = x; continue; }
                rest.Add(x);
            }
            if (mask == null)
            {
                c.Err.WriteLine("Usage: taskset [-p] MASK | CPU-LIST COMMAND");
                return 1;
            }
            if (rest.Count == 0)
            {
                // 查询当前进程亲和性
                c.Out.WriteLine("pid 0's current affinity mask: f");
                return 0;
            }
            ProcCtl.NextAffinity = mask;
            try
            {
                return Shell.ExecArgv(c.Os, rest.ToArray(), c.Out, c.Err);
            }
            finally { ProcCtl.NextAffinity = null; }
        }

        private static int Ionice(Ctx c, string[] a)
        {
            var rest = new List<string>();
            int cls = 2, prio = 4;
            bool has = false;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if ((x == "-c" || x == "-n") && i + 1 < a.Length)
                {
                    int v;
                    if (int.TryParse(a[++i], out v))
                    {
                        if (x == "-c") cls = v; else { prio = v; has = true; }
                    }
                    continue;
                }
                if (x.Length > 1 && x[0] == '-' && x[1] != '-') continue;
                rest.Add(x);
            }
            if (rest.Count == 0)
            {
                c.Out.WriteLine("best-effort: priority 4");
                return 0;
            }
            ProcCtl.NextIoClass = cls;
            ProcCtl.NextIoPrio = prio;
            try
            {
                return Shell.ExecArgv(c.Os, rest.ToArray(), c.Out, c.Err);
            }
            finally { ProcCtl.NextIoClass = null; ProcCtl.NextIoPrio = null; }
        }

        // ── fuser / lsof / pmap / pwdx / killall5 ────────────────

        /// <summary>Nano 正在编辑的文件 → PID（进程打开文件表模拟）。</summary>
        private static IEnumerable<KeyValuePair<string, int>> OpenFiles(OS os)
        {
            if (os.exes == null) yield break;
            foreach (var e in os.exes)
            {
                var nano = e as NanoExe;
                if (nano == null || string.IsNullOrEmpty(nano.FilePath)) continue;
                yield return new KeyValuePair<string, int>(nano.FilePath, e.PID);
            }
        }

        private static int Fuser(Ctx c, string[] a)
        {
            bool kill = false;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-k") { kill = true; continue; }
                if (x.Length > 1 && x[0] == '-' && x[1] != '-') continue;
                files.Add(x);
            }
            if (files.Count == 0) { c.Err.WriteLine("Usage: fuser [-k] FILE..."); return 1; }
            var os = c.Os;
            int rc = 0;
            foreach (var f in files)
            {
                var pids = new List<int>();
                foreach (var kv in OpenFiles(os))
                {
                    if (string.Equals(kv.Key, f, StringComparison.OrdinalIgnoreCase) ||
                        kv.Key.EndsWith("/" + f, StringComparison.OrdinalIgnoreCase))
                        pids.Add(kv.Value);
                }
                if (pids.Count == 0) { rc = 1; continue; }
                c.Err.WriteLine(f + ": " + string.Join(" ", pids.ConvertAll(x => x.ToString()).ToArray()));
                if (kill)
                {
                    foreach (var pid in pids)
                    {
                        foreach (var e in os.exes)
                            if (e.PID == pid) { try { e.Killed(); } catch { } UnshareManager.QueueRemove(os, e); }
                    }
                }
            }
            return rc;
        }

        private static int Lsof(Ctx c, string[] a)
        {
            var os = c.Os;
            var comp = c.Target;
            bool net = false;
            string filter = null;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-i") { net = true; continue; }
                if (x.Length > 1 && x[0] == '-' && x[1] != '-') continue;
                filter = x;
            }
            if (net)
            {
                c.Out.WriteLine("COMMAND    PID USER   FD   TYPE  DEVICE SIZE/OFF NODE NAME");
                int ports = comp.portsOpen != null ? comp.portsOpen.Count : 0;
                for (int i = 0; i < ports; i++)
                {
                    int port = comp.portsOpen[i];
                    string service = PortExploits.services.ContainsKey(port) ? PortExploits.services[port] : "unknown";
                    c.Out.WriteLine(string.Format("hn_tcp   {0,5} root  {1,3}u  IPv4  0x{2:x6}      0t0  TCP *:{3} (LISTEN)", 100 + i, i + 3u, 0x1f400 + i, port));
                    c.Out.WriteLine("         service: " + service);
                }
                return 0;
            }
            c.Out.WriteLine("COMMAND   PID USER   FD   TYPE   DEVICE SIZE/OFF  NODE NAME");
            int n = 0;
            foreach (var kv in OpenFiles(os))
            {
                string name = kv.Key;
                if (filter != null && !name.Contains(filter)) continue;
                c.Out.WriteLine(string.Format("nano    {0,5} admin  cwd    REG        8       {1,6}  12 {2}", kv.Value, name.Length * 8, name));
                n++;
            }
            // 常驻：终端设备 + 文件系统根
            c.Out.WriteLine(string.Format("sh      {0,5} admin  txt    REG        8      {1,6}  1 /bin/sh", 1, 128));
            c.Out.WriteLine(string.Format("hn_fs   {0,5} root   cwd    REG        8           0  2 /", 2));
            return 0;
        }

        private static int Pmap(Ctx c, string[] a)
        {
            int pid = -1;
            foreach (var x in a) if (int.TryParse(x, out pid)) break;
            var os = c.Os;
            ExeModule exe = null;
            foreach (var e in os.exes) if (e.PID == pid) { exe = e; break; }
            if (exe == null)
            {
                c.Err.WriteLine("pmap: " + pid + ": No such process");
                return 1;
            }
            var sb = new StringBuilder();
            int ram = Math.Max(1, exe.ramCost);
            int codeK = ram * 512;
            int dataK = ram * 256;
            int heapK = ram * 128;
            sb.AppendLine(string.Format("{0}:   {1}", exe.PID, exe.IdentifierName ?? "?"));
            sb.AppendLine(string.Format("{0,10}K {1,-6} {2}", 0x00400000 / 1024, "r-x--", "hn:/bin/" + (exe.IdentifierName ?? "exe") + "  (" + codeK + "K code)"));
            sb.AppendLine(string.Format("{0,10}K {1,-6} {2}", 0x00600000 / 1024, "rw---", "[ anon ]  (" + dataK + "K data)"));
            sb.AppendLine(string.Format("{0,10}K {1,-6} {2}", 0x01000000 / 1024, "rw---", "[ heap ]  (" + heapK + "K heap)"));
            sb.AppendLine(string.Format("total {0,10}K", codeK + dataK + heapK));
            c.Out.Write(sb.ToString());
            return 0;
        }

        private static int Pwdx(Ctx c, string[] a)
        {
            int pid = -1;
            foreach (var x in a) if (int.TryParse(x, out pid)) break;
            var os = c.Os;
            ExeModule exe = null;
            foreach (var e in os.exes) if (e.PID == pid) { exe = e; break; }
            if (exe == null)
            {
                c.Err.WriteLine("pwdx: " + pid + ": No such process");
                return 1;
            }
            c.Out.WriteLine(pid + ": " + Fs.DisplayPath(os));
            return 0;
        }

        private static int Killall5(Ctx c, string[] a)
        {
            var os = c.Os;
            bool mine = false;
            var skip = new List<int>();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-o" && i + 1 < a.Length)
                {
                    int skipPid;
                    if (int.TryParse(a[++i], out skipPid)) skip.Add(skipPid);
                }
                else if (a[i] == "-s") { }
                else if (a[i] == "-") { mine = true; }
            }
            var osPid = Process.GetCurrentProcessIdHack(os);
            int killed = 0;
            var targets = new List<ExeModule>(os.exes);
            foreach (var e in targets)
            {
                if (e == null) continue;
                if (!mine && e.PID == osPid) continue;
                if (e is UnshareExe || e is NsenterExe) continue; // 命名空间层不属 killall5
                if (skip.Contains(e.PID)) continue;
                try { e.Killed(); } catch { }
                UnshareManager.QueueRemove(os, e);
                killed++;
            }
            Dmesg.Log(os, "killall5: " + killed + " processes terminated");
            return 0;
        }
    }

    /// <summary>nice/taskset/ionice 前缀执行时的注入槽（AddExePrefix 里消费）。</summary>
    internal static class ProcCtl
    {
        [ThreadStatic] internal static int? NextNice;
        [ThreadStatic] internal static string NextAffinity;
        [ThreadStatic] internal static int? NextIoClass;
        [ThreadStatic] internal static int? NextIoPrio;

        /// <summary>在 AddExePrefix 中调用：把线程本地调度属性盖到新进程上。</summary>
        internal static void Apply(ExeModule exe, OS os)
        {
            var m = ProcMetaStore.GetOrCreate(os, exe);
            if (NextNice.HasValue) m.Nice = Math.Max(-20, Math.Min(19, NextNice.Value));
            if (NextAffinity != null) m.CpuAffinity = NextAffinity;
            if (NextIoClass.HasValue) m.IoClass = Math.Max(0, Math.Min(3, NextIoClass.Value));
            if (NextIoPrio.HasValue) m.IoPriority = Math.Max(0, Math.Min(7, NextIoPrio.Value));
        }
    }

    internal static class Process
    {
        /// <summary>OS 进程树的"OS 自己"PID（Hacknet 中固定取最小 exe PID 的占位）。</summary>
        internal static int GetCurrentProcessIdHack(OS os)
        {
            int min = int.MaxValue;
            foreach (var e in os.exes) if (e != null && e.PID < min) min = e.PID;
            return min == int.MaxValue ? 1 : min;
        }
    }
}
