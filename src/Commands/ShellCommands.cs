using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hacknet;

namespace Coreutils
{
    // 终端状态快照（进入 sh/zsh 新终端时保存，退出时恢复）
    internal sealed class TerminalSnapshot
    {
        internal List<string> History = new List<string>();
        internal List<string> RunCommands = new List<string>();
        internal int CommandHistoryOffset;
        internal string CurrentLine;
        internal string LastRunCommand;
        internal string Prompt;
        internal bool PreventingExecution;
        internal bool ExecutionPreventionIsInteruptable;

        internal static TerminalSnapshot Capture(OS os)
        {
            var s = new TerminalSnapshot();
            var t = os != null ? os.terminal : null;
            if (t == null) return s;
            if (t.history != null) s.History.AddRange(t.history);
            if (t.runCommands != null) s.RunCommands.AddRange(t.runCommands);
            s.CommandHistoryOffset = t.commandHistoryOffset;
            s.CurrentLine = t.currentLine;
            s.LastRunCommand = t.lastRunCommand;
            s.Prompt = t.prompt;
            s.PreventingExecution = t.preventingExecution;
            s.ExecutionPreventionIsInteruptable = t.executionPreventionIsInteruptable;
            return s;
        }

        internal void Restore(OS os)
        {
            var t = os != null ? os.terminal : null;
            if (t == null) return;
            if (t.history == null) t.history = new List<string>();
            t.history.Clear();
            t.history.AddRange(History);
            if (t.runCommands == null) t.runCommands = new List<string>();
            t.runCommands.Clear();
            t.runCommands.AddRange(RunCommands);
            t.commandHistoryOffset = CommandHistoryOffset;
            t.currentLine = CurrentLine ?? "";
            t.lastRunCommand = LastRunCommand ?? "";
            t.prompt = Prompt ?? "> ";
            t.preventingExecution = PreventingExecution;
            t.executionPreventionIsInteruptable = ExecutionPreventionIsInteruptable;
        }
    }

    internal sealed class ShellSession
    {
        internal OS Os;
        internal UnshareExe OwnerLayer;
        internal UnshareExe NamespaceLayer;
        internal NsenterExe OwnerNsenter;
        internal TerminalSnapshot TermSnap;
        internal string ShellName;
        internal bool Active = true;
    }

    internal static class ShellSessions
    {
        private static readonly object Sync = new object();
        private static readonly List<ShellSession> All = new List<ShellSession>();

        internal static ShellSession Current(OS os)
        {
            if (os == null) return null;
            lock (Sync)
            {
                for (int i = All.Count - 1; i >= 0; i--)
                    if (All[i].Active && All[i].Os == os) return All[i];
            }
            return null;
        }

        internal static ShellSession Push(OS os, UnshareExe owner, UnshareExe namespaceLayer, NsenterExe ownerNs, string shellName)
        {
            var t = os != null ? os.terminal : null;
            var snap = t != null ? TerminalSnapshot.Capture(os) : null;
            if (t != null)
            {
                t.reset();
                if (t.runCommands == null) t.runCommands = new List<string>();
                t.runCommands.Clear();
                t.commandHistoryOffset = 0;
                t.lastRunCommand = "";
                t.prompt = "> ";
                t.preventingExecution = false;
                t.executionPreventionIsInteruptable = false;
            }
            var s = new ShellSession
            {
                Os = os,
                OwnerLayer = owner,
                NamespaceLayer = namespaceLayer,
                OwnerNsenter = ownerNs,
                TermSnap = snap,
                ShellName = shellName,
                Active = true
            };
            lock (Sync) { All.Add(s); }
            return s;
        }

        internal static void Close(ShellSession s)
        {
            if (s == null || !s.Active) return;
            s.Active = false;
            lock (Sync) { All.Remove(s); }
            try
            {
                if (s.TermSnap != null) s.TermSnap.Restore(s.Os);
            }
            catch { }
        }

        internal static bool HasActiveFor(UnshareExe layer)
        {
            if (layer == null) return false;
            lock (Sync)
            {
                for (int i = 0; i < All.Count; i++)
                    if (All[i].Active && All[i].OwnerLayer == layer) return true;
            }
            return false;
        }

        internal static bool HasActiveFor(NsenterExe nsenter)
        {
            if (nsenter == null) return false;
            lock (Sync)
            {
                for (int i = 0; i < All.Count; i++)
                    if (All[i].Active && All[i].OwnerNsenter == nsenter) return true;
            }
            return false;
        }

        internal static void CloseForLayer(UnshareExe layer)
        {
            if (layer == null) return;
            var list = new List<ShellSession>();
            lock (Sync)
            {
                for (int i = All.Count - 1; i >= 0; i--)
                    if (All[i].Active && All[i].OwnerLayer == layer) list.Add(All[i]);
            }
            foreach (var s in list) Close(s);
        }

        internal static void CloseForNsenter(NsenterExe nsenter)
        {
            if (nsenter == null) return;
            var list = new List<ShellSession>();
            lock (Sync)
            {
                for (int i = All.Count - 1; i >= 0; i--)
                    if (All[i].Active && All[i].OwnerNsenter == nsenter) list.Add(All[i]);
            }
            foreach (var s in list) Close(s);
        }
    }

    internal static class ShellCommands
    {
        [ThreadStatic] private static int _sourceDepth;

        internal static void Register()
        {
            Commands.Add("sh", Sh);
            Commands.Add("zsh", Zsh);
            Commands.Add("exit", Exit);
            Commands.Add("export", Export);
            Commands.Add("unset", Unset);
            Commands.Add("set", Set);
            Commands.Add("shift", Shift);
            Commands.Add("source", Source);
            Commands.Add(".", Source);
            Commands.Add("eval", Eval);
            Commands.Add("alias", Alias);
            Commands.Add("[", Bracket);
            Commands.Add("[[", Bracket);
            Commands.Add("local", Local);
            Commands.Add("return", ReturnCmd);
            Commands.Add("read", ReadCmd);
        }

        private static int Local(Ctx c, string[] args)
        {
            foreach (var a in args)
            {
                int eq = a.IndexOf('=');
                string name = eq > 0 ? a.Substring(0, eq) : a;
                string val = eq > 0 ? a.Substring(eq + 1) : "";
                Shell.SetLocal(c.Os, name, val);
            }
            return 0;
        }

        private static int ReturnCmd(Ctx c, string[] args)
        {
            int code = 0;
            if (args.Length > 0) int.TryParse(args[0], out code);
            throw new Shell.ReturnSignal(code);
        }

        private static int ReadCmd(Ctx c, string[] args)
        {
            // read VAR... —— 从 stdin 取一行按 IFS 空白分词赋给变量
            if (args.Length == 0)
            {
                c.Err.WriteLine("read: usage: read VAR...");
                return 1;
            }
            string line = "";
            var lines = Fs.SplitLines(c.Stdin);
            if (lines.Length > 0) line = lines[0];
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < args.Length; i++)
            {
                string v = i < parts.Length ? parts[i] : "";
                // 单变量：整行（保留空白）；多变量：逐词
                if (args.Length == 1) v = line.Trim();
                Shell.SetSessionEnv(c.Os, args[i], v);
            }
            return 0;
        }

        private static int Sh(Ctx c, string[] args)
        {
            return StartSession(c, "sh");
        }

        private static int Zsh(Ctx c, string[] args)
        {
            int rc = StartSession(c, "zsh");
            if (rc != 0) return rc;
            var os = c.Os;
            if (os == null) return 0;
            string user = (os.connectedComp ?? os.thisComputer).currentUser.name ?? "admin";
            // 依次尝试 /home/.zshrc 与 /home/<user>/.zshrc
            if (!LoadRcFile(c, "/home/.zshrc"))
                LoadRcFile(c, "/home/" + user + "/.zshrc");
            var sess = ShellSessions.Current(os);
            if (sess != null && os.terminal != null)
            {
                string host = (os.connectedComp ?? os.thisComputer).idName ??
                              (os.connectedComp ?? os.thisComputer).ip ?? "host";
                // zsh 风格提示符：支持 .zshrc 里 export PS1 自定义（含 %n %m %1~ 占位符）
                string ps1 = null;
                var env = Shell.GetSessionEnv(os);
                if (env != null) env.TryGetValue("PS1", out ps1);
                os.terminal.prompt = BuildZshPrompt(ps1, user, host);
            }
            return 0;
        }

        internal static string BuildZshPrompt(string ps1, string user, string host)
        {
            if (string.IsNullOrEmpty(ps1))
                return user + "@" + host + " " + user + "> ";
            // 展开 zsh 常用占位符
            string p = ps1
                .Replace("%n", user)
                .Replace("%m", host)
                .Replace("%M", host)
                .Replace("%1~", "%d")
                .Replace("%~", "%d");
            var os = OS.currentInstance;
            string cwd = "/";
            try { if (os != null) cwd = Fs.DisplayPath(os); } catch { }
            p = p.Replace("%d", cwd);
            return p + (p.EndsWith(" ") ? "> " : " ");
        }

        private static bool LoadRcFile(Ctx c, string path)
        {
            try
            {
                var os = c.Os;
                Folder dir;
                var fe = Fs.ResolveFile(os, path, out dir);
                if (fe == null) return false;
                foreach (var line in Fs.SplitLines(fe.data))
                {
                    string tl = line.Trim();
                    if (tl.Length == 0 || tl.StartsWith("#")) continue;
                    if (IsAssignment(tl)) tl = "export " + tl;
                    Shell.Run(tl, os);
                }
                return true;
            }
            catch { return false; }
        }

        private static bool IsAssignment(string s)
        {
            int i = 0;
            if (i >= s.Length || !(char.IsLetter(s[i]) || s[i] == '_')) return false;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
            return i < s.Length && s[i] == '=';
        }

        private static int StartSession(Ctx c, string shellName)
        {
            var os = c.Os;
            if (os == null || os.terminal == null)
            {
                c.Err.WriteLine(shellName + ": no terminal");
                return 1;
            }
            var cur = ShellSessions.Current(os);
            var nse = NsenterCommand.Current;
            UnshareExe ownerLayer;
            UnshareExe nsLayer;
            NsenterExe ownerNs;
            if (nse != null)
            {
                ownerLayer = nse.TargetLayer;
                nsLayer = nse.UseRam ? nse.TargetLayer : null;
                ownerNs = nse;
            }
            else if (cur != null)
            {
                ownerLayer = UnshareCommand.CurrentParent ?? cur.OwnerLayer ?? cur.NamespaceLayer;
                nsLayer = cur.NamespaceLayer;
                ownerNs = cur.OwnerNsenter;
            }
            else
            {
                ownerLayer = UnshareCommand.CurrentParent;
                nsLayer = ownerLayer;
                ownerNs = null;
            }
            ShellSessions.Push(os, ownerLayer, nsLayer, ownerNs, shellName);
            c.Out.WriteLine(string.Format("{0}: new terminal started (type 'exit' to leave)", shellName));
            return 0;
        }

        private static int Exit(Ctx c, string[] args)
        {
            var s = ShellSessions.Current(c.Os);
            if (s == null)
            {
                // 无 shell 会话：回落游戏原版 exit 命令（剧情脚本/演示模式依赖它）
                return Shell.Delegate(c.Os, new[] { "exit" }, c.Out, c.Err);
            }
            ShellSessions.Close(s);
            var os = c.Os;
            if (os != null && os.terminal != null)
                os.terminal.prompt = "> ";
            c.Out.WriteLine("exit");
            return 0;
        }

        // ── 变量与别名内建 ──────────────────────────────────────────
        private static int Export(Ctx c, string[] args)
        {
            if (args.Length == 0)
            {
                foreach (var kv in c.Env.OrderBy(x => x.Key, StringComparer.Ordinal))
                    c.Out.WriteLine("export " + kv.Key + "=\"" + kv.Value + "\"");
                return 0;
            }
            foreach (var a in args)
            {
                int eq = a.IndexOf('=');
                if (eq > 0)
                    Shell.SetSessionEnv(c.Os, a.Substring(0, eq), a.Substring(eq + 1));
            }
            return 0;
        }

        private static int Unset(Ctx c, string[] args)
        {
            foreach (var a in args)
            {
                int n;
                if (int.TryParse(a, out n) && n >= 1)
                {
                    var pos = Shell.GetPositional(c.Os);
                    if (pos != null && n <= pos.Count) pos[n - 1] = "";
                    continue;
                }
                Shell.UnsetSessionEnv(c.Os, a);
            }
            return 0;
        }

        private static int Set(Ctx c, string[] args)
        {
            if (args.Length == 0)
            {
                foreach (var kv in c.Env.OrderBy(x => x.Key, StringComparer.Ordinal))
                    c.Out.WriteLine(kv.Key + "=" + kv.Value);
                return 0;
            }
            var list = new List<string>(args);
            if (list.Count > 0 && list[0] == "--") list.RemoveAt(0);
            Shell.SetPositional(c.Os, list);
            return 0;
        }

        private static int Shift(Ctx c, string[] args)
        {
            int n = 1;
            if (args.Length > 0 && int.TryParse(args[0], out n)) { }
            var pos = Shell.GetPositional(c.Os);
            if (pos == null || pos.Count == 0)
            {
                c.Err.WriteLine("shift: can't shift that many");
                return 1;
            }
            n = Math.Min(n, pos.Count);
            pos.RemoveRange(0, n);
            return 0;
        }

        private static int Source(Ctx c, string[] args)
        {
            if (args.Length == 0)
            {
                c.Err.WriteLine("source: filename argument required");
                return 2;
            }
            Folder dir;
            var fe = Fs.ResolveFile(c.Os, args[0], out dir);
            if (fe == null)
            {
                c.Err.WriteLine("source: " + args[0] + ": No such file or directory");
                return 1;
            }
            if (_sourceDepth >= 32)
            {
                c.Err.WriteLine("source: nested source too deep");
                return 1;
            }
            var prevPos = Shell.GetPositional(c.Os);
            if (args.Length > 1) Shell.SetPositional(c.Os, args.Skip(1).ToList());
            int last = 0;
            _sourceDepth++;
            try
            {
                foreach (var line in Fs.SplitLines(fe.data))
                {
                    string tl = line.Trim();
                    if (tl.Length == 0 || tl.StartsWith("#")) continue;
                    last = Shell.Run(tl, c.Os);
                }
            }
            finally
            {
                _sourceDepth--;
                Shell.SetPositional(c.Os, prevPos);
            }
            return last;
        }

        private static int Eval(Ctx c, string[] args)
        {
            string line = string.Join(" ", args);
            return Shell.Run(line, c.Os);
        }

        private static int Alias(Ctx c, string[] args)
        {
            var map = Shell.GetAliases(c.Os);
            if (args.Length == 0)
            {
                if (map == null) return 0;
                foreach (var kv in map.OrderBy(x => x.Key, StringComparer.Ordinal))
                    c.Out.WriteLine("alias " + kv.Key + "='" + kv.Value + "'");
                return 0;
            }
            foreach (var a in args)
            {
                int eq = a.IndexOf('=');
                if (eq > 0)
                    Shell.SetAlias(c.Os, a.Substring(0, eq), a.Substring(eq + 1));
                else
                {
                    string val;
                    if (map != null && map.TryGetValue(a, out val))
                        c.Out.WriteLine("alias " + a + "='" + val + "'");
                    else
                    {
                        c.Err.WriteLine("alias: " + a + ": not found");
                        return 1;
                    }
                }
            }
            return 0;
        }

        private static int Bracket(Ctx c, string[] args)
        {
            var list = new List<string>(args);
            if (list.Count > 0)
            {
                string last = list[list.Count - 1];
                if (last == "]" || last == "]]") list.RemoveAt(list.Count - 1);
            }
            return SystemCommands.Test(c, list.ToArray());
        }
    }
}
