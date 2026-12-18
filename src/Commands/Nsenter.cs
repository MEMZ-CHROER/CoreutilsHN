using System;
using System.Collections.Generic;
using Hacknet;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Coreutils
{
    /// <summary>
    /// nsenter 临时进程：在 ps / os.exes 中可见、可被 kill/pkill。
    /// 它不创建新的叠加层，只进入目标 unshare 进程已有的命名空间层；
    /// 运行期间的命令/终端会话共享目标的层状态，退出或被 kill 不影响目标层。
    /// </summary>
    internal sealed class NsenterExe : ExeModule
    {
        internal OS HostOs;
        internal UnshareExe TargetLayer;
        internal bool UseDisplay;
        internal bool UseRam;
        internal bool UseNetmap;
        internal bool Active = true;
        internal bool CommandFinished;
        internal readonly List<ExeModule> ChildExes = new List<ExeModule>();

        internal NsenterExe(Rectangle location, OS os, UnshareExe target, bool display, bool ram, bool netmap)
            : base(location, os)
        {
            HostOs = os;
            TargetLayer = target;
            UseDisplay = display;
            UseRam = ram;
            UseNetmap = netmap;
            IdentifierName = "nsenter";
            targetIP = target != null ? target.targetIP : os.thisComputer.ip;
            ramCost = 24;
        }

        public override void LoadContent()
        {
            base.LoadContent();
        }

        public override void Killed()
        {
            UnshareManager.OnNsenterDie(this);
            base.Killed();
        }

        public override void Draw(float t)
        {
            base.Draw(t);
            this.drawOutline();
            this.drawTarget("ns:");
            if (spriteBatch != null && GuiData.tinyfont != null && bounds.Height > 18 && TargetLayer != null)
            {
                string flags = (UseDisplay ? "d" : "") + (UseRam ? "r" : "") + (UseNetmap ? "n" : "");
                string s = "-> " + TargetLayer.PID + " [" + flags + "]";
                spriteBatch.DrawString(GuiData.tinyfont, s,
                    new Vector2(bounds.X + 4, bounds.Y + 16), os.semiTransText);
            }
        }
    }

    internal static class NsenterCommand
    {
        [ThreadStatic] private static NsenterExe _current;

        internal static NsenterExe Current
        {
            get { return _current; }
        }

        internal static void Register()
        {
            Commands.Add("nsenter", Run);
        }

        private static void Usage(Ctx c)
        {
            c.Err.WriteLine("Usage: nsenter -t <PID> [--display|-d] [--ram|-r] [--netmap|-n] [--all|-a] [-- command...]");
            c.Err.WriteLine("  -t, --target PID   enter namespaces of an active unshare process");
            c.Err.WriteLine("  --display          enter display namespace");
            c.Err.WriteLine("  --ram              enter RAM namespace");
            c.Err.WriteLine("  --netmap           enter netmap namespace");
            c.Err.WriteLine("  --all              enter all namespaces owned by target (default)");
            c.Err.WriteLine("  -- command         run command inside target namespaces (default: sh)");
        }

        private static int Run(Ctx c, string[] args)
        {
            int targetPid = -1;
            bool d = false, r = false, n = false, all = false;
            var child = new List<string>();
            bool parsing = true;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (parsing)
                {
                    if (a == "--") { parsing = false; continue; }
                    if (a == "--help" || a == "-h") { Usage(c); return 0; }
                    if (a == "-t" || a == "--target")
                    {
                        if (i + 1 >= args.Length)
                        {
                            c.Err.WriteLine("nsenter: option requires an argument -- 't'");
                            Usage(c);
                            return 1;
                        }
                        if (!int.TryParse(args[++i], out targetPid))
                        {
                            c.Err.WriteLine("nsenter: invalid target PID: " + args[i]);
                            return 1;
                        }
                        continue;
                    }
                    if (a.StartsWith("--target="))
                    {
                        if (!int.TryParse(a.Substring("--target=".Length), out targetPid))
                        {
                            c.Err.WriteLine("nsenter: invalid target PID: " + a.Substring("--target=".Length));
                            return 1;
                        }
                        continue;
                    }
                    if (a == "--display") { d = true; continue; }
                    if (a == "--ram") { r = true; continue; }
                    if (a == "--netmap" || a == "--net-map") { n = true; continue; }
                    if (a == "--all" || a == "--all-namespaces") { all = true; continue; }
                    if (a.Length > 1 && a[0] == '-' && a[1] != '-')
                    {
                        bool bad = false;
                        for (int j = 1; j < a.Length; j++)
                        {
                            char ch = a[j];
                            if (ch == 'd') d = true;
                            else if (ch == 'r') r = true;
                            else if (ch == 'n') n = true;
                            else if (ch == 'a') all = true;
                            else if (ch == 't')
                            {
                                string rest = a.Substring(j + 1);
                                string val;
                                if (rest.Length > 0) val = rest;
                                else if (i + 1 < args.Length) val = args[++i];
                                else
                                {
                                    c.Err.WriteLine("nsenter: option requires an argument -- 't'");
                                    Usage(c);
                                    return 1;
                                }
                                if (!int.TryParse(val, out targetPid))
                                {
                                    c.Err.WriteLine("nsenter: invalid target PID: " + val);
                                    return 1;
                                }
                                break;
                            }
                            else if (ch == 'h') { Usage(c); return 0; }
                            else { bad = true; break; }
                        }
                        if (bad)
                        {
                            c.Err.WriteLine("nsenter: invalid option -- '" + a + "'");
                            Usage(c);
                            return 1;
                        }
                        continue;
                    }
                    if (a.StartsWith("--"))
                    {
                        c.Err.WriteLine("nsenter: unrecognized option: " + a);
                        Usage(c);
                        return 1;
                    }
                    parsing = false;
                }
                child.Add(a);
            }

            if (targetPid < 0)
            {
                c.Err.WriteLine("nsenter: missing target PID (-t PID)");
                Usage(c);
                return 1;
            }

            OS os = c.Os;
            if (os == null)
            {
                c.Err.WriteLine("nsenter: no OS instance");
                return 1;
            }

            UnshareExe target = null;
            for (int i = 0; i < os.exes.Count; i++)
            {
                var e = os.exes[i];
                if (e == null || e.PID != targetPid) continue;
                var u = e as UnshareExe;
                if (u != null && u.Active && !u.isExiting)
                {
                    target = u;
                    break;
                }
            }
            if (target == null)
            {
                c.Err.WriteLine("nsenter: cannot open namespaces of PID " + targetPid + ": not an active unshare process");
                return 1;
            }

            bool useD = d, useR = r, useN = n;
            if (all || (!d && !r && !n))
            {
                useD = target.NsDisplay;
                useR = target.NsRam;
                useN = target.NsNetmap;
                if (!useD && !useR && !useN)
                {
                    c.Err.WriteLine("nsenter: PID " + targetPid + " has no active namespaces");
                    return 1;
                }
            }
            else
            {
                if (d && !target.NsDisplay)
                {
                    c.Err.WriteLine("nsenter: PID " + targetPid + " does not have a display namespace");
                    return 1;
                }
                if (r && !target.NsRam)
                {
                    c.Err.WriteLine("nsenter: PID " + targetPid + " does not have a ram namespace");
                    return 1;
                }
                if (n && !target.NsNetmap)
                {
                    c.Err.WriteLine("nsenter: PID " + targetPid + " does not have a netmap namespace");
                    return 1;
                }
            }

            int y = os.ram.bounds.Y + RamModule.contentStartOffset;
            for (int i = 0; i < os.exes.Count; i++)
                y += os.exes[i].bounds.Height;
            var location = new Rectangle(os.ram.bounds.X, y, RamModule.MODULE_WIDTH, (int)OS.EXE_MODULE_HEIGHT);
            var ns = new NsenterExe(location, os, target, useD, useR, useN);

            var prevForcedAdd = UnshareManager.ForcedRamLayer;
            if (useR && target.NsRam) UnshareManager.ForcedRamLayer = target;
            try { os.addExe(ns); }
            finally { UnshareManager.ForcedRamLayer = prevForcedAdd; }
            if (!os.exes.Contains(ns))
            {
                c.Err.WriteLine("nsenter: failed to enter namespaces of PID " + targetPid);
                return 1;
            }

            string names = (useD ? "display " : "") + (useR ? "ram " : "") + (useN ? "netmap " : "");
            names = names.Trim();
            c.Out.WriteLine("nsenter: entering PID " + targetPid + " [" + names + "] (nsenter PID " + ns.PID + ")");

            if (child.Count == 0) child.Add("sh");
            HashSet<ExeModule> before = new HashSet<ExeModule>(os.exes);
            var prevCurrent = _current;
            var prevForced = UnshareManager.ForcedRamLayer;
            _current = ns;
            if (useR && target.NsRam) UnshareManager.ForcedRamLayer = target;
            int code = 0;
            try
            {
                var argv = child.ToArray();
                Shell.SetDisplay(os, argv);
                code = Shell.ExecArgv(os, argv, c.Out, c.Err);
            }
            finally
            {
                _current = prevCurrent;
                UnshareManager.ForcedRamLayer = prevForced;
            }

            for (int i = 0; i < os.exes.Count; i++)
            {
                var e = os.exes[i];
                if (e == null || e == ns || before.Contains(e)) continue;
                if (e is UnshareExe) continue;
                ns.ChildExes.Add(e);
            }

            ns.CommandFinished = true;
            if (!UnshareManager.HasPending(ns))
                UnshareManager.DestroyNsenterNow(ns);

            return code;
        }
    }
}
