using System;
using Hacknet;

namespace Coreutils
{
    /// <summary>jobs / fg / bg / wait 命令入口（逻辑在 JobTable）。</summary>
    internal static class JobCommands
    {
        internal static void Register()
        {
            Commands.Add("jobs", Jobs);
            Commands.Add("fg", Fg);
            Commands.Add("bg", Bg);
            Commands.Add("wait", Wait);
        }

        private static int Jobs(Ctx c, string[] a)
        {
            return JobTable.CmdJobs(c.Os);
        }

        private static int Fg(Ctx c, string[] a)
        {
            return JobTable.CmdFg(c.Os, a.Length > 0 ? a[0] : null);
        }

        private static int Bg(Ctx c, string[] a)
        {
            return JobTable.CmdBg(c.Os, a.Length > 0 ? a[0] : null);
        }

        private static int Wait(Ctx c, string[] a)
        {
            return JobTable.CmdWait(c.Os, a.Length > 0 ? a[0] : null);
        }
    }
}
