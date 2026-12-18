using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class SystemCommands
    {
        internal static void Register()
        {
            Commands.Add("echo", Echo);
            Commands.Add("printf", Printf);
            Commands.Add("seq", Seq);
            Commands.Add("yes", Yes);
            Commands.Add("true", delegate(Ctx c, string[] a) { return 0; });
            Commands.Add("false", delegate(Ctx c, string[] a) { return 1; });
            Commands.Add("test", Test);
            Commands.Add("env", Env);
            Commands.Add("printenv", Printenv);
            Commands.Add("id", Id);
            Commands.Add("whoami", Whoami);
            Commands.Add("kill", Kill);
            Commands.Add("killall", KillAll);
            Commands.Add("pkill", KillAll);
            Commands.Add("pgrep", Pgrep);
            Commands.Add("pidof", Pgrep);
            Commands.Add("clear", Clear);
            Commands.Add("xargs", Xargs);
        }

        private static int Echo(Ctx c, string[] a)
        {
            bool noNewline = false, escapes = false;
            int i = 0;
            for (; i < a.Length; i++)
            {
                if (a[i] == "-n") noNewline = true;
                else if (a[i] == "-e") escapes = true;
                else if (a[i] == "-E") escapes = false;
                else break;
            }
            var parts = new List<string>();
            for (; i < a.Length; i++) parts.Add(c.Expand(a[i]));
            string s = string.Join(" ", parts);
            if (escapes) s = Unescape(s);
            if (noNewline) c.Out.Write(s); else c.Out.WriteLine(s);
            return 0;
        }

        private static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
                char n = s[++i];
                switch (n)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case '\\': sb.Append('\\'); break;
                    case 'a': sb.Append('\a'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'v': sb.Append('\v'); break;
                    case '0': sb.Append('\0'); break;
                    default: sb.Append('\\').Append(n); break;
                }
            }
            return sb.ToString();
        }

        private static int Printf(Ctx c, string[] a)
        {
            if (a.Length == 0) { c.Err.WriteLine("printf: missing format"); return 1; }
            string fmt = Unescape(a[0]);
            var args = new List<string>();
            for (int i = 1; i < a.Length; i++) args.Add(a[i]);
            var sb = new StringBuilder();
            int ai = 0;
            for (int i = 0; i < fmt.Length; i++)
            {
                if (fmt[i] != '%') { sb.Append(fmt[i]); continue; }
                if (i + 1 >= fmt.Length) { sb.Append('%'); break; }
                char f = fmt[++i];
                if (f == '%') { sb.Append('%'); continue; }
                string arg = ai < args.Count ? args[ai++] : "";
                switch (f)
                {
                    case 's': sb.Append(arg); break;
                    case 'd': case 'i': { long v; long.TryParse(arg, out v); sb.Append(v); break; }
                    case 'x': { long v; long.TryParse(arg, out v); sb.Append(v.ToString("x")); break; }
                    case 'X': { long v; long.TryParse(arg, out v); sb.Append(v.ToString("X")); break; }
                    case 'o': { long v; long.TryParse(arg, out v); sb.Append(Convert.ToString(v, 8)); break; }
                    case 'c': sb.Append(arg.Length > 0 ? arg[0] : '\0'); break;
                    case 'f': { double d; double.TryParse(arg, out d); sb.Append(d); break; }
                    default: sb.Append('%').Append(f); break;
                }
            }
            c.Out.Write(sb.ToString());
            return 0;
        }

        private static int Seq(Ctx c, string[] a)
        {
            string sep = "\n";
            var nums = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                if ((a[i] == "-s" || a[i] == "-S") && i + 1 < a.Length) sep = Unescape(a[++i]);
                else if (a[i].Length > 0 && a[i][0] != '-') nums.Add(a[i]);
            }
            double first = 1, step = 1, last;
            if (nums.Count == 1) last = Num(nums[0]);
            else if (nums.Count == 2) { first = Num(nums[0]); last = Num(nums[1]); }
            else if (nums.Count >= 3) { first = Num(nums[0]); step = Num(nums[1]); last = Num(nums[2]); }
            else { c.Err.WriteLine("seq: missing operand"); return 1; }
            if (step == 0) { c.Err.WriteLine("seq: step cannot be zero"); return 1; }
            var sb = new StringBuilder();
            bool firstOut = true;
            if (step > 0) for (double v = first; v <= last + 1e-9; v += step) { if (!firstOut) sb.Append(sep); sb.Append(Fmt(v)); firstOut = false; }
            else for (double v = first; v >= last - 1e-9; v += step) { if (!firstOut) sb.Append(sep); sb.Append(Fmt(v)); firstOut = false; }
            c.Out.WriteLine(sb.ToString());
            return 0;
        }

        private static double Num(string s) { double v; double.TryParse(s, out v); return v; }
        private static string Fmt(double v) { return Math.Abs(v - Math.Round(v)) < 1e-9 ? ((long)Math.Round(v)).ToString() : v.ToString(); }

        private static int Yes(Ctx c, string[] a)
        {
            string s = a.Length > 0 ? c.Expand(a[0]) : "y";
            for (int i = 0; i < 5000; i++) c.Out.WriteLine(s);
            return 0;
        }

        internal static int Test(Ctx c, string[] a)
        {
            return EvalTest(c, a) ? 0 : 1;
        }

        private static bool EvalTest(Ctx c, string[] a)
        {
            if (a.Length == 0) return false;
            if (a[0] == "!") return !EvalTest(c, a.Skip(1).ToArray());
            if (a.Length == 1) return a[0].Length > 0;
            if (a.Length == 2)
            {
                string op = a[0], v = a[1];
                switch (op)
                {
                    case "-e": { Folder d; return Fs.ResolveFile(c.Os, v, out d) != null || Fs.ResolveDir(c.Os, v) != null; }
                    case "-f": { Folder d; return Fs.ResolveFile(c.Os, v, out d) != null; }
                    case "-d": return Fs.ResolveDir(c.Os, v) != null;
                    case "-s": { Folder d; var fe = Fs.ResolveFile(c.Os, v, out d); return fe != null && fe.data.Length > 0; }
                    case "-n": return v.Length > 0;
                    case "-z": return v.Length == 0;
                    default: return false;
                }
            }
            string x = a[0], o = a[1], y = a[2];
            double dx, dy;
            switch (o)
            {
                case "=": case "==": return x == y;
                case "!=": return x != y;
                case "-eq": double.TryParse(x, out dx); double.TryParse(y, out dy); return dx == dy;
                case "-ne": double.TryParse(x, out dx); double.TryParse(y, out dy); return dx != dy;
                case "-lt": double.TryParse(x, out dx); double.TryParse(y, out dy); return dx < dy;
                case "-le": double.TryParse(x, out dx); double.TryParse(y, out dy); return dx <= dy;
                case "-gt": double.TryParse(x, out dx); double.TryParse(y, out dy); return dx > dy;
                case "-ge": double.TryParse(x, out dx); double.TryParse(y, out dy); return dx >= dy;
                default: return false;
            }
        }

        private static int Env(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                foreach (var kv in c.Env.OrderBy(k => k.Key, StringComparer.Ordinal)) c.Out.WriteLine(kv.Key + "=" + kv.Value);
                return 0;
            }
            int start = 0;
            while (start < a.Length && a[start].IndexOf('=') > 0) start++;
            for (int i = 0; i < start; i++)
            {
                int eq = a[i].IndexOf('=');
                c.Env[a[i].Substring(0, eq)] = a[i].Substring(eq + 1);
            }
            if (start < a.Length)
                return Shell.ExecArgv(c.Os, a.Skip(start).ToArray(), c.Out, c.Err);
            foreach (var kv in c.Env.OrderBy(k => k.Key, StringComparer.Ordinal)) c.Out.WriteLine(kv.Key + "=" + kv.Value);
            return 0;
        }

        private static int Printenv(Ctx c, string[] a)
        {
            if (a.Length == 0) { foreach (var kv in c.Env) c.Out.WriteLine(kv.Key + "=" + kv.Value); return 0; }
            int code = 0;
            foreach (var n in a)
            {
                string v;
                if (c.Env.TryGetValue(n, out v)) c.Out.WriteLine(v); else code = 1;
            }
            return code;
        }

        private static string User(OS os)
        {
            var comp = os.connectedComp ?? os.thisComputer;
            return comp.currentUser.name != null ? comp.currentUser.name : "admin";
        }

        private static int Id(Ctx c, string[] a)
        {
            string u = User(c.Os);
            c.Out.WriteLine("uid=1000(" + u + ") gid=1000(" + u + ") groups=1000(" + u + ")");
            return 0;
        }

        private static int Whoami(Ctx c, string[] a)
        {
            c.Out.WriteLine(User(c.Os));
            return 0;
        }

        private static int Kill(Ctx c, string[] a)
        {
            var pids = new List<int>();
            foreach (var x in a)
            {
                if (x.Length > 0 && x[0] == '-') continue;
                int v; if (int.TryParse(x, out v)) pids.Add(v);
            }
            if (pids.Count == 0) { c.Err.WriteLine("kill: usage: kill [-signal] PID..."); return 1; }
            int code = 0;
            foreach (var pid in pids)
            {
                int idx = -1;
                for (int i = 0; i < c.Os.exes.Count; i++) if (c.Os.exes[i].PID == pid) { idx = i; break; }
                if (idx < 0) { c.Err.WriteLine("kill: (" + pid + ") - No such process"); code = 1; continue; }
                var exe = c.Os.exes[idx];
                try { exe.Killed(); } catch { }
                c.Os.exes.RemoveAt(idx);
            }
            return code;
        }

        private static int KillAll(Ctx c, string[] a)
        {
            var names = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (names.Count == 0) { c.Err.WriteLine("killall: no process name given"); return 1; }
            int code = 0;
            foreach (var n in names)
            {
                bool any = false;
                for (int i = c.Os.exes.Count - 1; i >= 0; i--)
                {
                    var exe = c.Os.exes[i];
                    string id = exe.IdentifierName ?? "";
                    if (string.Equals(id, n, StringComparison.OrdinalIgnoreCase) || id.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        try { exe.Killed(); } catch { }
                        c.Os.exes.RemoveAt(i);
                        any = true;
                    }
                }
                if (!any) { c.Err.WriteLine("killall: " + n + ": no process found"); code = 1; }
            }
            return code;
        }

        private static int Pgrep(Ctx c, string[] a)
        {
            var names = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (names.Count == 0) { c.Err.WriteLine("pgrep: no pattern"); return 1; }
            var pids = new List<int>();
            foreach (var exe in c.Os.exes)
            {
                string id = exe.IdentifierName ?? "";
                foreach (var n in names)
                    if (id.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) { pids.Add(exe.PID); break; }
            }
            foreach (var p in pids) c.Out.WriteLine(p.ToString());
            return pids.Count > 0 ? 0 : 1;
        }

        private static int Clear(Ctx c, string[] a)
        {
            if (c.Os.terminal != null) c.Os.terminal.reset();
            return 0;
        }

        private static int Xargs(Ctx c, string[] a)
        {
            var cmd = new List<string>();
            int perLine = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-n" && i + 1 < a.Length) { int.TryParse(a[++i], out perLine); continue; }
                if (a[i] == "-0") continue;
                cmd.Add(a[i]);
            }
            if (cmd.Count == 0) cmd.Add("echo");
            var tokens = c.Stdin.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (tokens.Count == 0) return 0;
            if (perLine <= 0) perLine = tokens.Count;
            int code = 0;
            for (int i = 0; i < tokens.Count; i += perLine)
            {
                var argv = new List<string>(cmd);
                for (int j = i; j < tokens.Count && j < i + perLine; j++) argv.Add(tokens[j]);
                int rc = Shell.ExecArgv(c.Os, argv.ToArray(), c.Out, c.Err);
                if (rc != 0) code = rc;
            }
            return code;
        }
    }
}
