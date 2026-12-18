using System;
using System.Collections.Generic;
using Hacknet;

namespace Coreutils
{
    // 终端状态快照（进入 sh 新终端时保存，退出时恢复）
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

        internal static ShellSession Push(OS os, UnshareExe owner, UnshareExe namespaceLayer, NsenterExe ownerNsenter)
        {
            var t = os != null ? os.terminal : null;
            var snap = t != null ? TerminalSnapshot.Capture(os) : null;
            if (t != null)
            {
                // 重新起一个终端：清空历史/命令历史并恢复默认提示符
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
                OwnerNsenter = ownerNsenter,
                TermSnap = snap,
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
        internal static void Register()
        {
            Commands.Add("sh", Sh);
            Commands.Add("exit", Exit);
        }

        private static int Sh(Ctx c, string[] args)
        {
            var os = c.Os;
            if (os == null || os.terminal == null)
            {
                c.Err.WriteLine("sh: no terminal");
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
            ShellSessions.Push(os, ownerLayer, nsLayer, ownerNs);
            c.Out.WriteLine("sh: new terminal started (type 'exit' to leave)");
            return 0;
        }

        private static int Exit(Ctx c, string[] args)
        {
            var s = ShellSessions.Current(c.Os);
            if (s == null)
            {
                c.Err.WriteLine("exit: not in a shell session");
                return 1;
            }
            ShellSessions.Close(s);
            if (s.OwnerLayer == null) c.Out.WriteLine("exit");
            return 0;
        }
    }
}
