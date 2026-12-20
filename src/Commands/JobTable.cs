using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 作业控制：&amp; 启动的 pipeline 进 JobTable，jobs 查看、fg 等待并取回退出码、
    /// bg 无操作（Hacknet 无真正挂起）、wait 等全部/指定作业。
    /// 作业线程与命令线程文化设置一致（Game1.culture）。
    /// </summary>
    internal static class JobTable
    {
        internal sealed class Job
        {
            internal int Id;
            internal string Command;
            internal Shell.PipelineStmt Pipeline;
            internal OS Os;
            internal Thread Worker;
            internal int ExitCode;
            internal bool Done;
            internal bool Notified;
        }

        private static readonly List<Job> Jobs = new List<Job>();
        private static int NextId = 1;
        private static readonly object Sync = new object();

        internal static int StartBackground(Shell.PipelineStmt ps, OS os)
        {
            var job = new Job
            {
                Id = NextId++,
                Command = Describe(ps),
                Pipeline = ps,
                Os = os,
                ExitCode = 0
            };
            var th = new Thread(delegate()
            {
                try
                {
                    CultureInfo culture = null;
                    try { culture = Game1.culture; } catch { }
                    if (culture != null)
                    {
                        Thread.CurrentThread.CurrentCulture = culture;
                        Thread.CurrentThread.CurrentUICulture = culture;
                    }
                }
                catch { }
                int code = 0;
                try { code = JobExec(ps, os); }
                catch { code = 1; }
                lock (Sync) { job.ExitCode = code; job.Done = true; }
            });
            job.Worker = th;
            th.IsBackground = true;
            th.Name = "coreutils-job" + job.Id;
            lock (Sync) { Jobs.Add(job); }
            th.Start();
            try { os.write("[" + job.Id + "] " + job.Command + " &"); } catch { }
            return 0;
        }

        // 供 Shell 调用的执行入口（避免 internal 访问问题）
        private static int JobExec(Shell.PipelineStmt ps, OS os)
        {
            return Shell.RunPipePublic(ps, os);
        }

        private static string Describe(Shell.PipelineStmt ps)
        {
            var parts = new List<string>();
            foreach (var st in ps.Stages)
            {
                if (st.Args.Count == 0) continue;
                parts.Add(string.Join(" ", st.Args.ToArray()));
            }
            string s = string.Join(" | ", parts.ToArray());
            return s.Length > 48 ? s.Substring(0, 45) + "..." : s;
        }

        internal static List<Job> Snapshot()
        {
            lock (Sync)
            {
                var done = new List<Job>();
                for (int i = Jobs.Count - 1; i >= 0; i--)
                {
                    if (Jobs[i].Done && Jobs[i].Notified) Jobs.RemoveAt(i);
                }
                return new List<Job>(Jobs);
            }
        }

        internal static int CmdJobs(OS os)
        {
            var snap = Snapshot();
            for (int i = snap.Count - 1; i >= 0; i--)
            {
                var j = snap[i];
                string state = j.Done ? "Done" : "Running";
                os.write("[" + j.Id + "]  " + state.PadRight(8) + " " + j.Command);
                if (j.Done) j.Notified = true;
            }
            return 0;
        }

        /// <summary>fg [%n]：等待作业完成，返回其退出码。</summary>
        internal static int CmdFg(OS os, string spec)
        {
            var j = Find(os, spec);
            if (j == null)
            {
                os.write("fg: " + (spec ?? "current") + ": no such job");
                return 1;
            }
            if (!j.Done)
            {
                try { os.write("[" + j.Id + "] waiting: " + j.Command); } catch { }
                while (!j.Done && j.Worker != null && j.Worker.IsAlive) Thread.Sleep(40);
            }
            j.Notified = true;
            lock (Sync) Jobs.Remove(j);
            return j.ExitCode;
        }

        internal static int CmdBg(OS os, string spec)
        {
            var j = Find(os, spec);
            if (j == null)
            {
                os.write("bg: " + (spec ?? "current") + ": no such job");
                return 1;
            }
            // Hacknet 没有真正的停止/恢复：作业本来就在后台跑
            os.write("[" + j.Id + "] " + j.Command + " &");
            return 0;
        }

        internal static int CmdWait(OS os, string spec)
        {
            if (string.IsNullOrEmpty(spec) || spec == "%")
            {
                // 等全部
                while (true)
                {
                    Job alive = null;
                    lock (Sync)
                    {
                        foreach (var j in Jobs)
                            if (!j.Done && j.Os == os) { alive = j; break; }
                    }
                    if (alive == null) break;
                    if (alive.Worker != null && alive.Worker.IsAlive) Thread.Sleep(40);
                    else lock (Sync) { alive.Done = true; }
                }
                return 0;
            }
            var j2 = Find(os, spec);
            if (j2 == null) { os.write("wait: " + spec + ": no such job"); return 127; }
            while (!j2.Done && j2.Worker != null && j2.Worker.IsAlive) Thread.Sleep(40);
            j2.Notified = true;
            lock (Sync) Jobs.Remove(j2);
            return j2.ExitCode;
        }

        /// <summary>kill %n：杀掉运行中的作业线程（尽力而为；Hacknet 进程无法从外部打断）。</summary>
        internal static bool KillJob(OS os, string spec)
        {
            var j = Find(os, spec);
            if (j == null) return false;
            lock (Sync) Jobs.Remove(j);
            j.Done = true;
            try { if (j.Worker != null) j.Worker.Abort(); } catch { }
            return true;
        }

        internal static int BackgroundCount(OS os)
        {
            lock (Sync)
            {
                int n = 0;
                foreach (var j in Jobs) if (j.Os == os && !j.Done) n++;
                return n;
            }
        }

        private static Job Find(OS os, string spec)
        {
            lock (Sync)
            {
                if (string.IsNullOrEmpty(spec))
                {
                    for (int i = Jobs.Count - 1; i >= 0; i--)
                        if (Jobs[i].Os == os && !Jobs[i].Done) return Jobs[i];
                    return null;
                }
                string s = spec.StartsWith("%") ? spec.Substring(1) : spec;
                int id;
                if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                {
                    foreach (var j in Jobs)
                        if (j.Id == id && j.Os == os) return j;
                }
                else
                {
                    foreach (var j in Jobs)
                        if (j.Os == os && j.Command.StartsWith(s, StringComparison.OrdinalIgnoreCase)) return j;
                }
            }
            return null;
        }
    }
}
