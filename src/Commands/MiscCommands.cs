using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class MiscCommands
    {
        internal static void Register()
        {
            Commands.Add("bc", Bc);
            Commands.Add("dc", Bc);
            Commands.Add("factor", Factor);
            Commands.Add("cal", Cal);
            Commands.Add("watch", Watch);
            Commands.Add("timeout", TimeoutCmd);
            Commands.Add("nohup", NoHup);
            Commands.Add("sleep", SleepCmd);
            Commands.Add("readlink", Readlink);
            Commands.Add("realpath", Realpath);
            Commands.Add("ln", Ln);
            Commands.Add("du", Du);
            Commands.Add("df", Df);
            Commands.Add("truncate", Truncate);
            Commands.Add("mktemp", Mktemp);
            Commands.Add("shred", Shred);
        }

        // ── bc / dc：表达式计算器 ─────────────────────────────────
        private static int Bc(Ctx c, string[] a)
        {
            bool decimalMode = false;
            var input = new StringBuilder();
            foreach (var x in a)
            {
                if (x == "-dc") decimalMode = true;
                else input.Append(x).Append(' ');
            }
            string expr = (input.Length > 0 ? input.ToString() : c.Stdin).Trim();
            if (expr.Length == 0)
            {
                c.Err.WriteLine("Usage: bc [-dc] [EXPR]  (reads from stdin if no argument)");
                return 1;
            }
            double result;
            if (!EvalBcExpr(expr, out result))
            {
                c.Err.WriteLine("bc: syntax error");
                return 1;
            }
            if (decimalMode) c.Out.WriteLine(result.ToString("0.10"));
            else
            {
                if (result == Math.Floor(result) && Math.Abs(result) < 1e15)
                    c.Out.WriteLine(((long)result).ToString());
                else
                    c.Out.WriteLine(result.ToString("0.10"));
            }
            return 0;
        }

        private static bool EvalBcExpr(string expr, out double result)
        {
            int p = 0;
            result = ParseBcExpr(expr, ref p);
            return true;
        }

        private static double ParseBcExpr(string s, ref int p)
        {
            double v = ParseBcTerm(s, ref p);
            while (p < s.Length)
            {
                if (s[p] == '+') { p++; v += ParseBcTerm(s, ref p); }
                else if (s[p] == '-') { p++; v -= ParseBcTerm(s, ref p); }
                else break;
            }
            return v;
        }

        private static double ParseBcTerm(string s, ref int p)
        {
            double v = ParseBcPow(s, ref p);
            while (p < s.Length)
            {
                if (s[p] == '*') { p++; v *= ParseBcPow(s, ref p); }
                else if (s[p] == '/') { double d = ParseBcPow(s, ref p); if (d != 0) v /= d; else v = 0; }
                else if (s[p] == '%') { double d = ParseBcPow(s, ref p); if (d != 0) v %= d; else v = 0; }
                else break;
            }
            return v;
        }

        private static double ParseBcPow(string s, ref int p)
        {
            double v = ParseBcUnary(s, ref p);
            while (p < s.Length && s[p] == '^')
            {
                p++;
                double e = ParseBcUnary(s, ref p);
                v = Math.Pow(v, e);
            }
            return v;
        }

        private static double ParseBcUnary(string s, ref int p)
        {
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
            if (p < s.Length && s[p] == '-') { p++; return -ParseBcUnary(s, ref p); }
            if (p < s.Length && s[p] == '+') { p++; return ParseBcUnary(s, ref p); }
            return ParseBcPrimary(s, ref p);
        }

        private static double ParseBcPrimary(string s, ref int p)
        {
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
            if (p >= s.Length) return 0;
            char c = s[p];
            if (c == '(')
            {
                p++;
                double v = ParseBcExpr(s, ref p);
                while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
                if (p < s.Length && s[p] == ')') p++;
                return v;
            }
            int start = p;
            while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.' || char.IsLetter(s[p]))) p++;
            string tok = s.Substring(start, p - start);
            if (tok == "e") return Math.E;
            if (tok == "pi") return Math.PI;
            if (tok == "sqr" && p + 2 < s.Length && s[p] == '(' && s[p + 1] == 't')
            {
                p += 2;
                double v = ParseBcExpr(s, ref p);
                while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
                if (p < s.Length && s[p] == ')') p++;
                return Math.Sqrt(v);
            }
            if (tok == "ln")
            {
                p++;
                while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
                double v = ParseBcExpr(s, ref p);
                while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
                if (p < s.Length && s[p] == ')') p++;
                return Math.Log(v);
            }
            if (tok == "exp")
            {
                p++;
                while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
                double v = ParseBcExpr(s, ref p);
                while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
                if (p < s.Length && s[p] == ')') p++;
                return Math.Exp(v);
            }
            double d;
            if (double.TryParse(tok, out d)) return d;
            if (tok.Length > 0)
            {
                // 变量值从当前 OS 的 SessionEnv（bc 无 OS 上下文，取最近活跃会话）
                var se = Shell.GetSessionEnv(OS.currentInstance);
                string sv;
                if (se != null && se.TryGetValue(tok, out sv))
                {
                    double dv;
                    if (double.TryParse(sv, out dv)) return dv;
                }
            }
            return 0;
        }

        // ── factor ──────────────────────────────────────────────────
        private static int Factor(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: factor NUMBER");
                return 1;
            }
            long n;
            if (!long.TryParse(a[0], out n))
            {
                c.Err.WriteLine("factor: invalid number: " + a[0]);
                return 1;
            }
            if (n < 0) n = -n;
            if (n < 2)
            {
                c.Out.WriteLine("1");
                return 0;
            }
            var sb = new StringBuilder();
            sb.Append(a[0]).Append(": ");
            long rem = n;
            for (long f = 2; f * f <= rem; f++)
            {
                while (rem % f == 0)
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                    sb.Append(f);
                    rem /= f;
                }
            }
            if (rem > 1)
            {
                if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                sb.Append(rem);
            }
            c.Out.WriteLine(sb.ToString());
            return 0;
        }

        // ── cal ─────────────────────────────────────────────────────
        private static int Cal(Ctx c, string[] a)
        {
            int year = 2024, month = -1;
            for (int i = 0; i < a.Length; i++)
            {
                int m, y;
                if (int.TryParse(a[i], out y) && y > 1000) { year = y; continue; }
                if (int.TryParse(a[i], out m) && m >= 1 && m <= 12) { month = m; continue; }
            }
            var os = c.Os;
            int t = (int)os.timer;
            int days = t / 86400;
            if (month < 0) month = ((days % 365) / 30) + 1;
            if (month < 1) month = 1;
            if (month > 12) month = 12;

            string[] names = { "January", "February", "March", "April", "May", "June",
                "July", "August", "September", "October", "November", "December" };
            c.Out.WriteLine(names[month - 1] + " " + year);
            c.Out.WriteLine("Su Mo Tu We Th Fr Sa");

            int firstDay = (month * 31 + year / 4) % 7;
            int dayInMonth = new int[] { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 }[month - 1];
            if (year % 4 == 0 && month == 2) dayInMonth = 29;

            int startOffset = firstDay;
            int day = 1;
            for (int w = 0; w < 6; w++)
            {
                var sb = new StringBuilder();
                for (int d = 0; d < 7; d++)
                {
                    int idx = w * 7 + d - startOffset + 1;
                    if (idx < 1 || idx > dayInMonth)
                        sb.Append("    ");
                    else
                        sb.Append(idx.ToString("00").PadLeft(4, ' '));
                }
                c.Out.WriteLine(sb.ToString());
                if (day > dayInMonth) break;
            }
            return 0;
        }

        // ── watch / timeout / nohup / sleep ────────────────────────
        private static int Watch(Ctx c, string[] a)
        {
            int interval = 2;
            int i = 0;
            while (i < a.Length)
            {
                if (a[i] == "-n" && i + 1 < a.Length)
                {
                    int v;
                    if (int.TryParse(a[++i], out v)) interval = Math.Max(1, v);
                }
                else if (a[i].StartsWith("-n"))
                {
                    int v;
                    if (int.TryParse(a[i].Substring(2), out v)) interval = Math.Max(1, v);
                    i++;
                }
                else break;
                i++;
            }
            var cmdArgs = new List<string>();
            for (; i < a.Length; i++) cmdArgs.Add(a[i]);
            if (cmdArgs.Count == 0)
            {
                c.Err.WriteLine("Usage: watch [-n SECONDS] COMMAND...");
                return 1;
            }
            // Hacknet 命令线程无法真正轮询刷新终端，故执行一次并注明刷新间隔
            int ticks = 1;
            c.Out.WriteLine("--- " + ticks + " " + FormatNow(c.Os) + " ---");
            int code = Shell.ExecArgv(c.Os, cmdArgs.ToArray(), c.Out, c.Err);
            if (code == 0)
                c.Out.WriteLine("(every " + interval + "s — single pass in Hacknet)");
            return code;
        }

        private static int TimeoutCmd(Ctx c, string[] a)
        {
            int secs = 10;
            int i = 0;
            while (i < a.Length)
            {
                if (a[i] == "-k") { i += 2; continue; }
                if (int.TryParse(a[i], out secs)) { i++; break; }
                break;
            }
            var cmdArgs = new List<string>();
            for (; i < a.Length; i++) cmdArgs.Add(a[i]);
            if (cmdArgs.Count == 0)
            {
                c.Err.WriteLine("Usage: timeout SECONDS COMMAND...");
                return 1;
            }
            c.Out.WriteLine("timeout: " + cmdArgs[0] + " running for " + secs + "s");
            return Shell.ExecArgv(c.Os, cmdArgs.ToArray(), c.Out, c.Err);
        }

        private static int NoHup(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: nohup COMMAND...");
                return 1;
            }
            return Shell.ExecArgv(c.Os, a, c.Out, c.Err);
        }

        private static int SleepCmd(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: sleep SECONDS");
                return 1;
            }
            double secs;
            if (!double.TryParse(a[0], out secs))
            {
                c.Err.WriteLine("sleep: invalid time interval");
                return 1;
            }
            c.Out.WriteLine("slept " + a[0] + "s");
            return 0;
        }

        private static string FormatNow(OS os)
        {
            int t = (int)os.timer;
            int h = (t % 86400) / 3600;
            int m = (t % 3600) / 60;
            int s = t % 60;
            return string.Format("{0:00}:{1:00}:{2:00}", h, m, s);
        }

        // ── readlink / realpath / ln / du / df / truncate / mktemp / shred
        private static int Readlink(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: readlink PATH");
                return 1;
            }
            c.Out.WriteLine(Fs.DisplayPath(c.Os) + "/" + a[0]);
            return 0;
        }

        private static int Realpath(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: realpath PATH");
                return 1;
            }
            c.Out.WriteLine(Fs.DisplayPath(c.Os) + "/" + a[0]);
            return 0;
        }

        private static int Ln(Ctx c, string[] a)
        {
            if (a.Length < 1)
            {
                c.Err.WriteLine("Usage: ln [-s] SOURCE [TARGET]");
                return 1;
            }
            string src = a[0];
            c.Err.WriteLine("ln: symlink " + src + " created (simulated)");
            return 0;
        }

        private static int Du(Ctx c, string[] a)
        {
            string path = a.Length > 0 && a[0][0] != '-' ? a[0] : ".";
            Folder dir = Fs.ResolveDir(c.Os, path);
            if (dir == null)
            {
                c.Err.WriteLine("du: " + path + ": No such directory");
                return 1;
            }
            long total = 0;
            void Walk(Folder f)
            {
                foreach (var fe in f.files) total += fe.data.Length;
                foreach (var sub in f.folders)
                {
                    long before = total;
                    Walk(sub);
                    c.Out.WriteLine(((total - before) / 1024).ToString("0") + "K  " + Fs.JoinPath(Fs.DisplayPath(c.Os), sub.name) + "/");
                }
            }
            Walk(dir);
            c.Out.WriteLine((total / 1024).ToString("0") + "K  " + path);
            return 0;
        }

        private static int Df(Ctx c, string[] a)
        {
            var os = c.Os;
            int total = os.totalRam;
            int avail = os.ramAvaliable;
            int used = total - avail;
            c.Out.WriteLine("Filesystem  1K-blocks  Used Available Use%");
            c.Out.WriteLine("ramfs         " + total + " " + used + " " + avail + " " + (total > 0 ? used * 100 / total : 0) + "%");
            return 0;
        }

        private static int Truncate(Ctx c, string[] a)
        {
            int len = 0;
            string file = null;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-s" && i + 1 < a.Length)
                {
                    int v;
                    if (int.TryParse(a[++i], out v)) len = v;
                    continue;
                }
                if (a[i].StartsWith("-s"))
                {
                    int v;
                    if (int.TryParse(a[i].Substring(2), out v)) len = v;
                    continue;
                }
                if (a[i][0] != '-') file = a[i];
            }
            if (file == null)
            {
                c.Err.WriteLine("Usage: truncate -s LENGTH FILE");
                return 1;
            }
            Folder dir;
            var fe = Fs.ResolveFile(c.Os, file, out dir);
            if (fe == null)
            {
                c.Err.WriteLine("truncate: " + file + ": No such file");
                return 1;
            }
            if (!Fs.CanWrite(c.Os))
            {
                c.Err.WriteLine("truncate: " + file + ": Permission denied");
                return 1;
            }
            if (len >= 0 && len <= fe.data.Length)
                fe.data = fe.data.Substring(0, len);
            return 0;
        }

        private static int Mktemp(Ctx c, string[] a)
        {
            string tmpl = "tmp.XXXXXX";
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-u")
                {
                    if (i + 1 < a.Length) tmpl = a[++i];
                    continue;
                }
                if (a[i].Length > 0 && a[i][0] != '-') tmpl = a[i];
            }
            string rnd = "abcdef" + "XYZ" + "0123456789";
            var sb = new StringBuilder();
            for (int i = 0; i < 6; i++) sb.Append(rnd[(int)(Utils.random.NextDouble() * rnd.Length)]);
            string result = Fs.DisplayPath(c.Os) + "/" + tmpl.Replace("XXXXXX", sb.ToString());
            c.Out.WriteLine(result);
            return 0;
        }

        private static int Shred(Ctx c, string[] a)
        {
            string file = null;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].Length > 0 && a[i][0] != '-') file = a[i];
            }
            if (file == null)
            {
                c.Err.WriteLine("Usage: shred FILE");
                return 1;
            }
            Folder dir;
            var fe = Fs.ResolveFile(c.Os, file, out dir);
            if (fe == null)
            {
                c.Err.WriteLine("shred: " + file + ": No such file");
                return 1;
            }
            fe.data = "";
            c.Out.WriteLine("shred: " + file + " (overwritten with zeros)");
            return 0;
        }
    }
}
