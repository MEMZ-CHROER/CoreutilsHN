using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class SysInfoCommands
    {
        internal static void Register()
        {
            Commands.Add("uname", Uname);
            Commands.Add("hostname", Hostname);
            Commands.Add("uptime", Uptime);
            Commands.Add("date", Date);
            Commands.Add("free", Free);
            Commands.Add("nproc", Nproc);
            Commands.Add("sync", Sync);
            Commands.Add("time", TimeCmd);
        }

        private static int Uname(Ctx c, string[] a)
        {
            bool all = false, sys = false, nodename = false, release = false, machine = false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-a" || a[i] == "--all") all = true;
                else if (a[i] == "-s" || a[i] == "--sysname") sys = true;
                else if (a[i] == "-n" || a[i] == "--nodename") nodename = true;
                else if (a[i] == "-r" || a[i] == "--release") release = true;
                else if (a[i] == "-m" || a[i] == "--machine") machine = true;
            }
            var os = c.Os;
            string host = (os.connectedComp ?? os.thisComputer).name ?? "hacknet";
            string hostIp = (os.connectedComp ?? os.thisComputer).ip ?? "0.0.0.0";
            if (all)
            {
                c.Out.WriteLine("Hacknet " + host + " 1.0  " + hostIp);
                return 0;
            }
            var sb = new StringBuilder();
            if (sys) sb.Append("Hacknet ");
            if (nodename) { if (sb.Length > 0) sb.Append(' '); sb.Append(host); }
            if (release) { if (sb.Length > 0) sb.Append(' '); sb.Append("1.0"); }
            if (machine) { if (sb.Length > 0) sb.Append(' '); sb.Append("i386"); }
            if (sb.Length == 0) sb.Append(host);
            c.Out.WriteLine(sb.ToString());
            return 0;
        }

        private static int Hostname(Ctx c, string[] a)
        {
            var os = c.Os;
            c.Out.WriteLine((os.connectedComp ?? os.thisComputer).name ?? "hacknet");
            return 0;
        }

        private static int Uptime(Ctx c, string[] a)
        {
            var os = c.Os;
            float t = os.timer;
            int days = (int)(t / 86400f);
            int hours = ((int)(t % 86400f)) / 3600;
            int mins = (((int)(t % 3600)) / 60);
            var sb = new StringBuilder();
            sb.Append("up ");
            if (days > 0) sb.Append(days).Append(" days, ");
            if (days > 0 || hours > 0) sb.Append(hours).Append(" ");
            sb.Append(mins).Append(" min");
            c.Out.WriteLine(sb.ToString());
            return 0;
        }

        private static int Date(Ctx c, string[] a)
        {
            var os = c.Os;
            int t = (int)os.timer;
            int days = t / 86400;
            int secs = t % 86400;
            int h = secs / 3600;
            int m = (secs % 3600) / 60;
            int s = secs % 60;
            string[] wd = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
            string[] mo = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
            string fmt = "ddd MMM dd HH:mm:ss yyyy";
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "+") { if (i + 1 < a.Length) fmt = a[++i]; continue; }
                if (a[i].StartsWith("+")) { fmt = a[i].Substring(1); continue; }
            }
            string result;
            if (fmt.Contains("%Y"))
            {
                int year = 2000 + days / 365;
                int month = ((days % 365) / 30) + 1;
                if (month > 12) month = 12;
                int day = (days % 30) + 1;
                int wdIdx = days % 7;
                result =
                    wd[wdIdx] + " " +
                    mo[month - 1] + " " +
                    day.ToString("D2") + " " +
                    h.ToString("D2") + ":" + m.ToString("D2") + ":" + s.ToString("D2") + " " +
                    year;
            }
            else
            {
                int year = 2000 + days / 365;
                int month = ((days % 365) / 30) + 1;
                if (month > 12) month = 12;
                int day = (days % 30) + 1;
                int wdIdx = days % 7;
                result = wd[wdIdx] + " " + mo[month - 1] + " " + day + " " +
                         h.ToString("D2") + ":" + m.ToString("D2") + ":" + s.ToString("D2") + " " + year;
            }
            c.Out.WriteLine(result);
            return 0;
        }

        private static int Free(Ctx c, string[] a)
        {
            var os = c.Os;
            int total = os.totalRam;
            int avail = os.ramAvaliable;
            int used = total - avail;
            bool m = false, k = false, h = false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-m" || a[i] == "--mebibytes") m = true;
                else if (a[i] == "-k" || a[i] == "--kibibytes") k = true;
                else if (a[i] == "-h" || a[i] == "--human-readable") h = true;
            }
            int div = m ? 1 : 1;
            string lbl = m ? "MiB" : "KiB";
            if (k) { div = 1; lbl = "KiB"; }
            if (h) { div = 1; lbl = "K"; }
            int show = 1;
            string suffix = "KiB";
            if (m) { show = total / 1024; suffix = "MiB"; }
            c.Out.WriteLine("              " + suffix + "     used      free");
            c.Out.WriteLine("Mem:     " + (total / show * 1024).ToString() + " " + ((total / show * 1024) - avail).ToString() + " " + avail);
            return 0;
        }

        private static int Nproc(Ctx c, string[] a)
        {
            c.Out.WriteLine("4");
            return 0;
        }

        private static int Sync(Ctx c, string[] a)
        {
            return 0;
        }

        private static int TimeCmd(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: time COMMAND...");
                return 1;
            }
            float start = c.Os.timer;
            int code = Shell.ExecArgv(c.Os, a, c.Out, c.Err);
            float elapsed = c.Os.timer - start;
            int user = (int)(elapsed * 0.7f);
            int sys = (int)(elapsed * 0.3f);
            c.Err.WriteLine("real " + elapsed.ToString("F2") + "s");
            c.Err.WriteLine("user " + user.ToString("F2") + "s");
            c.Err.WriteLine("sys  " + sys.ToString("F2") + "s");
            return code;
        }
    }
}
