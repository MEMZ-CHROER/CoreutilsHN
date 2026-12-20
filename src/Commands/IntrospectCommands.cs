using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// Shell 内省与终端命令：type / hash / help / trap / ulimit / stty / reset。
    /// </summary>
    internal static class IntrospectCommands
    {
        internal static void Register()
        {
            Commands.Add("type", Type);
            Commands.Add("hash", Hash);
            Commands.Add("help", Help);
            Commands.Add("trap", Trap);
            Commands.Add("ulimit", Ulimit);
            Commands.Add("stty", Stty);
            Commands.Add("reset", Reset);
        }

        private static int Type(Ctx c, string[] a)
        {
            if (a.Length == 0) { c.Err.WriteLine("type: missing operand"); return 1; }
            int rc = 0;
            foreach (var name in a)
            {
                string kind = Classify(name);
                switch (kind)
                {
                    case "builtin":
                        c.Out.WriteLine(name + " is a shell builtin");
                        break;
                    case "coreutils":
                        c.Out.WriteLine(name + " is /bin/" + name);
                        break;
                    case "game":
                        c.Out.WriteLine(name + " is /bin/" + name + " (Hacknet program)");
                        break;
                    case "alias":
                        string val;
                        var map = Shell.GetAliases(c.Os);
                        if (map != null && map.TryGetValue(name, out val))
                            c.Out.WriteLine(name + " is aliased to `" + val + "'");
                        break;
                    default:
                        c.Err.WriteLine("type: " + name + ": not found");
                        rc = 1;
                        break;
                }
            }
            return rc;
        }

        internal static string Classify(string name)
        {
            if (BuiltinNames.Contains(name)) return "builtin";
            if (Commands.Map.ContainsKey(name)) return "coreutils";
            try
            {
                var pr = Hacknet.ProgramList.programs;
                if (pr != null && pr.Contains(name)) return "game";
            }
            catch { }
            var aliases = Shell.GetAliases(null);
            if (aliases != null && aliases.ContainsKey(name)) return "alias";
            return "none";
        }

        internal static readonly HashSet<string> BuiltinNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cd", "echo", "export", "unset", "set", "shift", "source", ".", "eval",
            "alias", "exit", "[", "[[", "test", "true", "false", "pwd", "jobs", "fg", "bg",
            "wait", "type", "hash", "help", "trap", "ulimit", "umask", "kill", "read", "times", "umask"
        };

        // hash：模拟路径缓存表
        private static readonly Dictionary<string, string> HashTable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly object HashSync = new object();

        private static int Hash(Ctx c, string[] a)
        {
            lock (HashSync)
            {
                if (a.Length == 0)
                {
                    if (HashTable.Count == 0) return 0;
                    c.Out.WriteLine("hits    command");
                    foreach (var kv in HashTable.OrderBy(x => x.Key, StringComparer.Ordinal))
                        c.Out.WriteLine(string.Format("{0,4}    {1}", 1, kv.Value));
                    return 0;
                }
                if (a[0] == "-r") { HashTable.Clear(); return 0; }
                foreach (var name in a)
                {
                    if (Commands.Map.ContainsKey(name) || BuiltinNames.Contains(name))
                        HashTable[name] = "/bin/" + name;
                    else { c.Err.WriteLine("hash: " + name + ": not found"); return 1; }
                }
                return 0;
            }
        }

        private static int Help(Ctx c, string[] a)
        {
            if (a.Length > 0)
            {
                foreach (var name in a)
                {
                    if (BuiltinNames.Contains(name))
                        c.Out.WriteLine(name + ": shell builtin — see `man " + name + "`");
                    else if (Commands.Map.ContainsKey(name))
                        c.Out.WriteLine(name + ": coreutils command — see `man " + name + "`");
                    else { c.Err.WriteLine("help: no help topics match '" + name + "'"); return 1; }
                }
                return 0;
            }
            var sb = new StringBuilder();
            sb.Append("Shell builtins:\n  ");
            var b = BuiltinNames.OrderBy(x => x, StringComparer.Ordinal).ToList();
            sb.Append(string.Join(" ", b.ToArray()));
            sb.Append("\n\nCoreutils commands (");
            sb.Append(Commands.Map.Count - BuiltinNames.Count(b => Commands.Map.ContainsKey(b)));
            sb.Append("):\n  ");
            var cmds = Commands.Map.Keys.OrderBy(x => x, StringComparer.Ordinal).ToList();
            sb.Append(string.Join(" ", cmds.ToArray()));
            sb.Append("\n\nUse `man <command>` for details. `help <builtin>` for builtins.");
            c.Out.Write(sb.ToString());
            return 0;
        }

        private static readonly Dictionary<OS, List<string>> Traps = new Dictionary<OS, List<string>>();
        private static readonly object TrapSync = new object();

        private static int Trap(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                List<string> l;
                lock (TrapSync) { Traps.TryGetValue(c.Os, out l); }
                if (l != null)
                    foreach (var t in l) c.Out.WriteLine("trap -- '" + t + "' EXIT");
                return 0;
            }
            // trap 'cmd' SIGNALS —— 记录 EXIT trap（会话退出时执行由 ShellSessions.Close 承担的语义仅记录）
            string handler = a[0];
            var sigs = a.Skip(1).ToList();
            if (sigs.Count == 0) sigs.Add("EXIT");
            lock (TrapSync)
            {
                List<string> l;
                if (!Traps.TryGetValue(c.Os, out l)) { l = new List<string>(); Traps[c.Os] = l; }
                foreach (var s in sigs)
                {
                    l.RemoveAll(x => x == s);
                    if (handler != "-" && handler.Length > 0) l.Add(handler);
                }
            }
            return 0;
        }

        private static int Ulimit(Ctx c, string[] a)
        {
            var os = c.Os;
            if (a.Length == 0 || a[0] == "-a")
            {
                c.Out.WriteLine("core file size          (blocks, -c) 0");
                c.Out.WriteLine("data seg size           (kbytes, -d) unlimited");
                c.Out.WriteLine("file size               (blocks, -f) unlimited");
                c.Out.WriteLine("max locked memory       (kbytes, -l) unlimited");
                c.Out.WriteLine("max memory size         (kbytes, -m) " + os.totalRam);
                c.Out.WriteLine("open files                      (-n) 1024");
                c.Out.WriteLine("pipe size            (512 bytes, -p) 8");
                c.Out.WriteLine("stack size              (kbytes, -s) 8192");
                c.Out.WriteLine("cpu time               (seconds, -t) unlimited");
                c.Out.WriteLine("max user processes              (-u) " + Math.Max(16, os.totalRam / 4));
                c.Out.WriteLine("virtual memory          (kbytes, -v) " + os.totalRam * 1024);
                return 0;
            }
            // 设置类选项：Hacknet 中仅接受 -v/-m 显示性限制，其他忽略（返回成功）
            return 0;
        }

        private static int Stty(Ctx c, string[] a)
        {
            var os = c.Os;
            if (a.Length == 0 || a[0] == "-a" || a[0] == "--all")
            {
                c.Out.WriteLine("speed 9600 baud; rows " + (os.terminal != null ? 28 : 28) + "; columns 80; line = 0;");
                c.Out.WriteLine("intr = ^C; quit = ^\\; erase = ^?; kill = ^U; eof = ^D; eol = <undef>;");
                c.Out.WriteLine("start = ^Q; stop = ^S; susp = ^Z; rprnt = ^R; werase = ^W; lnext = ^V;");
                c.Out.WriteLine("-icanon min 1 time 0  -echo -echoe echok");
                return 0;
            }
            if (a[0] == "size")
            {
                c.Out.WriteLine("28 80");
                return 0;
            }
            if (a[0] == "-g")
            {
                c.Out.WriteLine("4b00:5:bf:8a3b:3:1c:7f:15:4:0:1:0:11:13:1a:19:12:f:17:16:0:0:73:0:40:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0:0");
                return 0;
            }
            // 其他设置静默接受
            return 0;
        }

        private static int Reset(Ctx c, string[] a)
        {
            var t = c.Os.terminal;
            if (t != null) t.reset();
            return 0;
        }
    }
}
