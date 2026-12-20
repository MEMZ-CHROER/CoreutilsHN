using System;
using System.Collections.Generic;
using Hacknet;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Coreutils
{
    // ── Display overlay snapshot ───────────────────────────────────
    internal sealed class DisplaySnapshot
    {
        internal string Command;
        internal string[] CommandArgs;
        internal Folder LastDisplayedFileFolder;
        internal string LastDisplayedFileSourceIP;
        internal Vector2 Scroll;
        internal Vector2 CatScroll;
        internal int ErrorCount;
        internal bool HasSentErrorEmail;
        internal string InvioableSecurityCacheString;
        internal float InvioabilityCharChangeTimer;
        internal string LoginDetailsCache;
        internal bool LockLoginDisplayCache;
        internal string DisplayCache;

        internal static DisplaySnapshot Capture(OS os)
        {
            var d = os.display;
            var s = new DisplaySnapshot();
            if (d == null) return s;
            s.Command = d.command;
            s.CommandArgs = d.commandArgs != null ? (string[])d.commandArgs.Clone() : null;
            s.LastDisplayedFileFolder = d.LastDisplayedFileFolder;
            s.LastDisplayedFileSourceIP = d.LastDisplayedFileSourceIP;
            s.Scroll = d.scroll;
            s.CatScroll = d.catScroll;
            s.ErrorCount = d.errorCount;
            s.HasSentErrorEmail = d.hasSentErrorEmail;
            s.InvioableSecurityCacheString = d.invioableSecurityCacheString;
            s.InvioabilityCharChangeTimer = d.invioabilityCharChangeTimer;
            s.LoginDetailsCache = d.loginDetailsCache;
            s.LockLoginDisplayCache = d.lockLoginDisplayCache;
            s.DisplayCache = os.displayCache;
            return s;
        }

        internal void Restore(OS os)
        {
            var d = os.display;
            if (d == null) return;
            d.command = Command ?? "";
            d.commandArgs = CommandArgs != null ? (string[])CommandArgs.Clone() : null;
            d.LastDisplayedFileFolder = LastDisplayedFileFolder;
            d.LastDisplayedFileSourceIP = LastDisplayedFileSourceIP;
            d.scroll = Scroll;
            d.catScroll = CatScroll;
            d.errorCount = ErrorCount;
            d.hasSentErrorEmail = HasSentErrorEmail;
            d.invioableSecurityCacheString = InvioableSecurityCacheString;
            d.invioabilityCharChangeTimer = InvioabilityCharChangeTimer;
            d.loginDetailsCache = LoginDetailsCache;
            d.lockLoginDisplayCache = LockLoginDisplayCache;
            os.displayCache = DisplayCache;
        }
    }

    // ── NetMap overlay snapshot ────────────────────────────────────
    internal sealed class NetmapSnapshot
    {
        internal List<int> VisibleNodes;
        internal HashSet<int> VisibleSet;
        internal Computer LastAddedNode;

        internal static NetmapSnapshot Capture(OS os)
        {
            var nm = os.netMap;
            var s = new NetmapSnapshot();
            s.VisibleNodes = nm != null && nm.visibleNodes != null
                ? new List<int>(nm.visibleNodes) : new List<int>();
            s.VisibleSet = new HashSet<int>(s.VisibleNodes);
            s.LastAddedNode = nm != null ? nm.lastAddedNode : null;
            return s;
        }

        internal void Restore(OS os)
        {
            var nm = os.netMap;
            if (nm == null) return;
            if (nm.visibleNodes == null) nm.visibleNodes = new List<int>();
            nm.visibleNodes.Clear();
            nm.visibleNodes.AddRange(VisibleNodes);
            nm.lastAddedNode = LastAddedNode;
        }
    }

    // ── RAM overlay snapshot ───────────────────────────────────────
    internal sealed class ExeState
    {
        internal ExeModule Exe;
        internal int RamCost;
        internal float Fade;
        internal bool IsExiting;
        internal bool NeedsRemoval;
        internal float MoveUpBy;
    }

    internal sealed class RamSnapshot
    {
        internal List<ExeState> Exes = new List<ExeState>();
        internal HashSet<ExeModule> ExeSet = new HashSet<ExeModule>();

        internal static RamSnapshot Capture(OS os)
        {
            var s = new RamSnapshot();
            for (int i = 0; i < os.exes.Count; i++)
            {
                var e = os.exes[i];
                if (e == null) continue;
                s.Exes.Add(new ExeState
                {
                    Exe = e,
                    RamCost = e.ramCost,
                    Fade = e.fade,
                    IsExiting = e.isExiting,
                    NeedsRemoval = e.needsRemoval,
                    MoveUpBy = e.moveUpBy
                });
                s.ExeSet.Add(e);
            }
            return s;
        }

        internal void RestoreFields(ExeState st)
        {
            var e = st.Exe;
            e.ramCost = st.RamCost;
            e.fade = st.Fade;
            e.isExiting = st.IsExiting;
            e.needsRemoval = st.NeedsRemoval;
            e.moveUpBy = st.MoveUpBy;
        }
    }

    /// <summary>
    /// unshare 容器进程：存在于 os.exes 中（可被 ps / kill / pkill / killall 管理）。
    /// 每个启用的命名空间在对应模块上形成一层真实的 OverlayFS 式层：
    /// 创建时对下层状态做快照，之后的变化都属于上层，进程退出时回滚到快照。
    /// 支持嵌套（-- 子命令），子层退出只移除自身，父层退出会级联移除子层。
    /// </summary>
    internal sealed class UnshareExe : ExeModule
    {
        internal OS HostOs;
        internal bool NsDisplay;
        internal bool NsRam;
        internal bool NsNetmap;
        internal bool Active = true;
        internal int Depth = 1;
        internal UnshareExe Parent;
        internal bool Ephemeral;
        internal bool CommandFinished;
        internal bool HasNestedUnshare;
        // 临时层宽限期：子命令可能经 delayer.Post 下一帧才真正 addExe（如 nano），
        // 销毁判定前先等几帧，避免把还没出生的子进程丢在层外
        internal int GraceTicks = 0;
        internal readonly List<ExeModule> ChildExes = new List<ExeModule>();

        internal DisplaySnapshot DispSnap;
        internal RamSnapshot RamSnap;
        internal NetmapSnapshot NetSnap;
        internal int RamCapacity;

        internal UnshareExe(Rectangle location, OS os, bool display, bool ram, bool netmap, UnshareExe parent)
            : base(location, os)
        {
            HostOs = os;
            NsDisplay = display;
            NsRam = ram;
            NsNetmap = netmap;
            Parent = parent;
            Depth = parent != null ? parent.Depth + 1 : 1;
            RamCapacity = os.totalRam;
            IdentifierName = "unshare";
            targetIP = os.thisComputer.ip;
            ramCost = 34;

            // 快照必须在进程加入 os.exes 之前抓取（下层不含自身）
            if (display) DispSnap = DisplaySnapshot.Capture(os);
            if (ram) RamSnap = RamSnapshot.Capture(os);
            if (netmap) NetSnap = NetmapSnapshot.Capture(os);
        }

        public override void LoadContent()
        {
            base.LoadContent();
        }

        public override void Killed()
        {
            UnshareManager.OnDie(this);
            base.Killed();
        }

        public override void Draw(float t)
        {
            base.Draw(t);
            this.drawOutline();
            this.drawTarget("ns:");
            string flags = (NsDisplay ? "display " : "") + (NsRam ? "ram " : "") + (NsNetmap ? "netmap " : "");
            flags = flags.Trim();
            if (flags.Length == 0) flags = "(none)";
            string s = "L" + Depth + " " + flags;
            if (spriteBatch != null && GuiData.tinyfont != null)
                spriteBatch.DrawString(GuiData.tinyfont, s,
                    new Vector2(bounds.X + 4, bounds.Y + 16), os.semiTransText);
        }
    }

    internal static class UnshareManager
    {
        private static readonly object Sync = new object();
        // 上层（ram 层）创建的进程 -> 该层
        private static readonly Dictionary<ExeModule, UnshareExe> RamOwner =
            new Dictionary<ExeModule, UnshareExe>();

        // nsenter 运行子命令期间强制将新进程分配到指定目标的 ram 层
        [ThreadStatic] internal static UnshareExe ForcedRamLayer;

        internal static UnshareExe FindActiveRamLayer(OS os)
        {
            UnshareExe best = null;
            if (os == null || os.exes == null) return null;
            for (int i = 0; i < os.exes.Count; i++)
            {
                var u = os.exes[i] as UnshareExe;
                if (u == null || !u.Active || u.isExiting || !u.NsRam) continue;
                if (best == null || u.Depth >= best.Depth) best = u;
            }
            return best;
        }

        internal static int RamUsed(OS os, UnshareExe layer)
        {
            int used = 0;
            lock (Sync)
            {
                if (os == null || os.exes == null) return 0;
                for (int i = 0; i < os.exes.Count; i++)
                {
                    var e = os.exes[i];
                    UnshareExe owner;
                    if (RamOwner.TryGetValue(e, out owner) && owner == layer)
                        used += e.ramCost;
                }
            }
            return used;
        }

        internal static bool IsOwnedByLayer(ExeModule exe, UnshareExe layer)
        {
            lock (Sync)
            {
                UnshareExe owner;
                return RamOwner.TryGetValue(exe, out owner) && owner == layer;
            }
        }

        internal static UnshareExe GetRamOwner(ExeModule exe)
        {
            if (exe == null) return null;
            lock (Sync)
            {
                UnshareExe owner;
                if (RamOwner.TryGetValue(exe, out owner) && owner != null && owner.Active && !owner.isExiting)
                    return owner;
            }
            return null;
        }

        // ForkBomb 的内存喷射在 unshare RAM 层内被隔离：
        // 只按层的剩余容量增长；层占满时在此层内 OOM 杀进程，绝不触发主机 crash/蓝屏。
        internal static bool ForkBombUpdatePrefix(ForkBombExe __instance, object[] __args)
        {
            try
            {
                var f = __instance;
                if (f == null) return true;
                var layer = GetRamOwner(f);
                if (layer == null) return true; // 不在 unshare ram 层内：走游戏原逻辑
                var os = f.os;
                float t = (__args != null && __args.Length > 0) ? (float)__args[0] : 0f;

                // 复刻 ExeModule.Update / ForkBombExe.Update 的非内存逻辑
                f.bounds.Height = f.ramCost;
                if (f.moveUpBy >= 0f)
                {
                    int move = (int)(ExeModule.MOVE_UP_RATE * t);
                    f.bounds.Y -= move;
                    f.moveUpBy -= move;
                    f.bounds.Y = Math.Max(f.bounds.Y, f.os.ram.bounds.Y + RamModule.contentStartOffset);
                }
                if (f.frameSwitch)
                {
                    f.binaryScroll++;
                    if (ForkBombExe.binary.Length > 0 &&
                        f.binaryScroll >= ForkBombExe.binary.Length - (f.charsWide + 1))
                    {
                        f.binaryScroll = 0;
                    }
                }
                f.frameSwitch = !f.frameSwitch;

                if (f.targetRamUse != f.ramCost)
                {
                    int num = (int)(t * ForkBombExe.RAM_CHANGE_PS);
                    int used = RamUsed(os, layer);
                    int cap = layer.RamCapacity > 0 ? layer.RamCapacity : os.totalRam;
                    if (used + num > cap)
                    {
                        OomKillForkBomb(f, os);
                    }
                    else
                    {
                        f.ramCost += num;
                        if (f.ramCost > f.targetRamUse) f.ramCost = f.targetRamUse;
                    }
                }
                return false;
            }
            catch
            {
                return true;
            }
        }

        internal static bool ForkBombCompletedPrefix(ForkBombExe __instance)
        {
            try
            {
                var f = __instance;
                if (f == null) return true;
                var layer = GetRamOwner(f);
                if (layer == null) return true;
                OomKillForkBomb(f, f.os);
                return false; // 阻止 ForkBombExe.Completed → thisComputer.crash → 蓝屏
            }
            catch
            {
                return true;
            }
        }

        private static void OomKillForkBomb(ForkBombExe f, OS os)
        {
            if (f == null) return;
            if (f.needsRemoval) return;
            try
            {
                f.needsRemoval = true;
                f.isExiting = true;
                f.fade = 0f;
                f.ramCost = 0;
                f.bounds.Height = 0;
            }
            catch { }
            try { if (os != null && os.ram != null) os.ram.FlashMemoryWarning(); } catch { }
            try { if (os != null) os.write(LocaleTerms.Loc("Insufficient Memory")); } catch { }
        }

        internal static void AssignOwner(ExeModule exe, UnshareExe layer)
        {
            lock (Sync) { RamOwner[exe] = layer; }
        }

        internal static void RemoveOwnerFor(ExeModule exe)
        {
            lock (Sync)
            {
                RamOwner.Remove(exe);
                if (RamOwner.Count > 0 && exe is UnshareExe)
                {
                    var remove = new List<ExeModule>();
                    foreach (var kv in RamOwner) if (kv.Value == (UnshareExe)exe) remove.Add(kv.Key);
                    foreach (var k in remove) RamOwner.Remove(k);
                }
            }
        }

        internal static void ClearOwnedBy(UnshareExe layer)
        {
            lock (Sync)
            {
                var remove = new List<ExeModule>();
                foreach (var kv in RamOwner) if (kv.Value == layer) remove.Add(kv.Key);
                foreach (var k in remove) RamOwner.Remove(k);
            }
        }

        internal static void PruneAndRestoreRam(OS os)
        {
            lock (Sync)
            {
                if (os == null || os.exes == null) return;
                if (RamOwner.Count == 0) return;
                var present = new HashSet<ExeModule>(os.exes);
                var stale = new List<ExeModule>();
                foreach (var kv in RamOwner)
                    if (!present.Contains(kv.Key)) stale.Add(kv.Key);
                foreach (var k in stale) RamOwner.Remove(k);

                foreach (var kv in RamOwner)
                {
                    var owner = kv.Value;
                    if (owner != null && owner.Active && !owner.isExiting && kv.Key != null)
                        os.ramAvaliable += kv.Key.ramCost;
                }
            }
        }

        // ── Harmony hooks ──────────────────────────────────────────
        internal static bool AddExePrefix(OS __instance, ExeModule exe)
        {
            try
            {
                if (__instance == null || exe == null) return true;
                var os = __instance;
                // 新的 unshare/nsenter 容器进程不走 RAM 层路由：
                // unshare 是独立层（sibling 不属于任何已有层），nsenter 有自己的生命周期
                if (exe is UnshareExe) return true;
                if (exe is NsenterExe) return true;
                // 非层路由路径（无 ram 层 / 原生 addExe）也要盖章元数据 + 日志
                ProcMetaStore.Stamp(os, exe);
                ProcCtl.Apply(exe, os);
                var comp = os.connectedComp ?? os.thisComputer;
                if (exe.needsProxyAccess && comp != null && comp.proxyActive)
                {
                    os.write(LocaleTerms.Loc("Proxy Active -- Cannot Execute"));
                    return false;
                }

                var layer = ForcedRamLayer;
                if (layer == null || !layer.Active || layer.isExiting || !layer.NsRam)
                    layer = null;
                if (layer == null)
                {
                    var sess = ShellSessions.Current(os);
                    if (sess != null && sess.NamespaceLayer != null &&
                        sess.NamespaceLayer.Active && !sess.NamespaceLayer.isExiting && sess.NamespaceLayer.NsRam)
                        layer = sess.NamespaceLayer;
                }
                if (layer == null) layer = FindActiveRamLayer(os);
                if (layer == null) return true; // 无 ram 层：走游戏原始逻辑（已盖章）

                int used = RamUsed(os, layer);
                int cap = layer.RamCapacity > 0 ? layer.RamCapacity : os.totalRam;
                if (used + exe.ramCost > cap)
                {
                    os.ram.FlashMemoryWarning();
                    os.write(LocaleTerms.Loc("Insufficient Memory"));
                    return false;
                }

                exe.LoadContent();
                os.exes.Add(exe);
                AssignOwner(exe, layer);
                ProcMetaStore.Stamp(os, exe);
                ProcCtl.Apply(exe, os);
                Dmesg.Log(os, "coreutils: process " + exe.PID + " (" + (exe.IdentifierName ?? "?") + ") started in ram namespace L" + layer.Depth);
                return false;
            }
            catch
            {
                return true;
            }
        }

        // 命令线程请求的"待移除 exe"队列：UpdatePostfix 在游戏线程（OS.Update 完成后）统一执行，
        // 避免与游戏线程的 os.exes 索引循环竞态（OS.Update 无异常保护，并发 Remove 会崩游戏）
        private static readonly List<KeyValuePair<OS, ExeModule>> PendingRemovals =
            new List<KeyValuePair<OS, ExeModule>>();
        private static readonly object PendingSync = new object();

        internal static void QueueRemove(OS os, ExeModule exe)
        {
            if (os == null || exe == null) return;
            lock (PendingSync) { PendingRemovals.Add(new KeyValuePair<OS, ExeModule>(os, exe)); }
        }

        private static void DrainPendingRemovals()
        {
            List<KeyValuePair<OS, ExeModule>> batch = null;
            lock (PendingSync)
            {
                if (PendingRemovals.Count > 0)
                {
                    batch = new List<KeyValuePair<OS, ExeModule>>(PendingRemovals);
                    PendingRemovals.Clear();
                }
            }
            if (batch == null) return;
            foreach (var kv in batch)
            {
                try
                {
                    var os = kv.Key;
                    var e = kv.Value;
                    if (os == null || os.exes == null) continue;
                    while (os.exes.Contains(e)) os.exes.Remove(e);
                }
                catch { }
            }
        }

        internal static void UpdatePostfix(OS __instance)
        {
            try { DrainPendingRemovals(); }
            catch { }
            try { ProcMetaStore.Prune(__instance); }
            catch { }
            try { Crond.Tick(__instance); }
            catch { }
            try { PruneAndRestoreRam(__instance); }
            catch { }
            try { CheckEphemeral(__instance); }
            catch { }
            try { CheckNsenters(__instance); }
            catch { }
        }

        internal static bool HasPending(NsenterExe ns)
        {
            if (ns == null) return false;
            var os = ns.HostOs;
            if (os != null && os.exes != null)
            {
                for (int i = 0; i < ns.ChildExes.Count; i++)
                {
                    var e = ns.ChildExes[i];
                    if (e == null || e == ns) continue;
                    if (os.exes.Contains(e) && !e.isExiting && !e.needsRemoval)
                        return true;
                }
            }
            if (ShellSessions.HasActiveFor(ns)) return true;
            return false;
        }

        internal static void CheckNsenters(OS os)
        {
            if (os == null || os.exes == null) return;
            List<NsenterExe> done = null;
            for (int i = 0; i < os.exes.Count; i++)
            {
                var ns = os.exes[i] as NsenterExe;
                if (ns == null || !ns.Active) continue;
                bool targetAlive = ns.TargetLayer != null && ns.TargetLayer.Active &&
                    os.exes.Contains(ns.TargetLayer);
                if (!targetAlive)
                {
                    if (done == null) done = new List<NsenterExe>();
                    done.Add(ns);
                    continue;
                }
                if (ns.CommandFinished && !HasPending(ns))
                {
                    if (done == null) done = new List<NsenterExe>();
                    done.Add(ns);
                }
            }
            if (done != null)
            {
                for (int i = 0; i < done.Count; i++)
                {
                    var ns = done[i];
                    try { if (ns.Active) ns.Killed(); } catch { }
                    QueueRemove(os, ns);
                    RemoveOwnerFor(ns);
                }
            }
        }

        internal static void OnNsenterDie(NsenterExe ns)
        {
            if (ns == null || !ns.Active) return;
            ns.Active = false;
            try { ShellSessions.CloseForNsenter(ns); } catch { }
            var os = ns.HostOs;
            if (os != null && os.exes != null)
            {
                var children = new List<ExeModule>(ns.ChildExes);
                for (int i = 0; i < children.Count; i++)
                {
                    var e = children[i];
                    if (e == null || e == ns) continue;
                    if (!os.exes.Contains(e) || e.isExiting || e.needsRemoval) continue;
                    if (e is UnshareExe) continue; // 不误杀命名空间层自身
                    if (e is NsenterExe)
                    {
                        var cns = (NsenterExe)e;
                        try { if (cns.Active) cns.Killed(); } catch { }
                        QueueRemove(os, cns);
                        RemoveOwnerFor(cns);
                        continue;
                    }
                    try { e.Killed(); } catch { }
                    QueueRemove(os, e);
                    RemoveOwnerFor(e);
                }
            }
            RemoveOwnerFor(ns);
        }

        internal static void DestroyNsenterNow(NsenterExe ns)
        {
            if (ns == null || !ns.Active) return;
            try { ns.Killed(); } catch { }
            try
            {
                var os = ns.HostOs;
                if (os != null && os.exes != null)
                {
                    while (os.exes.Contains(ns)) os.exes.Remove(ns);
                }
                RemoveOwnerFor(ns);
            }
            catch { }
        }

        internal static void KillNsentersFor(UnshareExe target)
        {
            if (target == null || target.HostOs == null || target.HostOs.exes == null) return;
            var os = target.HostOs;
            var list = new List<NsenterExe>();
            for (int i = 0; i < os.exes.Count; i++)
            {
                var ns = os.exes[i] as NsenterExe;
                if (ns != null && ns.TargetLayer == target) list.Add(ns);
            }
            for (int i = 0; i < list.Count; i++)
            {
                var ns = list[i];
                try { if (ns.Active) ns.Killed(); } catch { }
                QueueRemove(os, ns);
                RemoveOwnerFor(ns);
            }
        }

        internal static bool HasPending(UnshareExe u)
        {
            if (u == null) return false;
            var os = u.HostOs;
            if (os != null && os.exes != null)
            {
                for (int i = 0; i < u.ChildExes.Count; i++)
                {
                    var e = u.ChildExes[i];
                    if (e == null || e == u) continue;
                    if (os.exes.Contains(e) && !e.isExiting && !e.needsRemoval)
                        return true;
                }
            }
            if (ShellSessions.HasActiveFor(u)) return true;
            return false;
        }

        internal static void DestroyNow(UnshareExe u)
        {
            if (u == null || !u.Active) return;
            try { u.Killed(); } catch { }
            try
            {
                var os = u.HostOs;
                if (os != null && os.exes != null)
                    QueueRemove(os, u);
                RemoveOwnerFor(u);
            }
            catch { }
        }

        internal static void CheckEphemeral(OS os)
        {
            if (os == null || os.exes == null) return;
            List<UnshareExe> done = null;
            for (int i = 0; i < os.exes.Count; i++)
            {
                var u = os.exes[i] as UnshareExe;
                if (u == null || !u.Active) continue;
                if (!u.Ephemeral || !u.CommandFinished || u.HasNestedUnshare) continue;
                if (HasPending(u)) continue;
                // 宽限 3 帧：等 delayer.Post 的延迟子进程出生
                if (u.GraceTicks < 3) { u.GraceTicks++; continue; }
                if (done == null) done = new List<UnshareExe>();
                done.Add(u);
            }
            if (done != null)
                for (int i = 0; i < done.Count; i++) DestroyNow(done[i]);
        }

        // ── Lifecycle / rollback ───────────────────────────────────
        internal static void OnDie(UnshareExe root)
        {
            if (root == null || !root.Active) return;
            root.Active = false;

            // 先级联退出所有子层（从最深层开始）
            var descendants = new List<UnshareExe>();
            CollectDescendants(root, descendants);
            descendants.Sort(delegate(UnshareExe a, UnshareExe b) { return b.Depth.CompareTo(a.Depth); });
            foreach (var d in descendants)
            {
                try { KillNsentersFor(d); } catch { }
                try { ShellSessions.CloseForLayer(d); } catch { }
                if (!d.Active) { if (d.HostOs != null) QueueRemove(d.HostOs, d); continue; }
                d.Active = false;
                RollbackLayers(d);
                ClearNs(d);
                if (d.HostOs != null) QueueRemove(d.HostOs, d);
                RemoveOwnerFor(d);
            }

            try { KillNsentersFor(root); } catch { }
            try { ShellSessions.CloseForLayer(root); } catch { }
            RollbackLayers(root);
            ClearNs(root);
        }

        private static void ClearNs(UnshareExe u)
        {
            u.NsDisplay = false;
            u.NsRam = false;
            u.NsNetmap = false;
            u.HasNestedUnshare = false;
        }

        private static void RemoveFromOs(UnshareExe u)
        {
            try
            {
                var os = u.HostOs;
                if (os != null && os.exes != null)
                {
                    while (os.exes.Contains(u)) os.exes.Remove(u);
                }
            }
            catch { }
        }

        private static void CollectDescendants(UnshareExe root, List<UnshareExe> list)
        {
            try
            {
                var os = root.HostOs;
                if (os == null || os.exes == null) return;
                for (int i = 0; i < os.exes.Count; i++)
                {
                    var u = os.exes[i] as UnshareExe;
                    if (u == null || u == root) continue;
                    var p = u.Parent;
                    while (p != null)
                    {
                        if (p == root) { list.Add(u); break; }
                        p = p.Parent;
                    }
                }
            }
            catch { }
        }

        private static void RollbackLayers(UnshareExe u)
        {
            try { if (u.NsDisplay && u.DispSnap != null) u.DispSnap.Restore(u.HostOs); } catch { }
            try { if (u.NsNetmap && u.NetSnap != null) u.NetSnap.Restore(u.HostOs); } catch { }
            try { if (u.NsRam && u.RamSnap != null) RollbackRam(u); } catch { }
            ClearOwnedBy(u);
        }

        private static void RollbackRam(UnshareExe layer)
        {
            var os = layer.HostOs;
            var snap = layer.RamSnap;
            if (os == null || os.exes == null || snap == null) return;

            // 移除非快照中的进程（即该层内新建的进程）；自身由调用者（Kill）移除
            var toRemove = new List<ExeModule>();
            for (int i = 0; i < os.exes.Count; i++)
            {
                var e = os.exes[i];
                if (e == null || e == layer) continue;
                if (!snap.ExeSet.Contains(e)) toRemove.Add(e);
            }
            foreach (var e in toRemove)
            {
                if (!os.exes.Contains(e)) continue;
                if (e is UnshareExe)
                {
                    var u = (UnshareExe)e;
                    if (u.Active)
                    {
                        try { OnDie(u); } catch { }
                    }
                }
                else
                {
                    try { e.Killed(); } catch { }
                }
                QueueRemove(os, e);
                RemoveOwnerFor(e);
            }

            // 清理本层残留的 ownership
            ClearOwnedBy(layer);

            // 恢复快照中缺失的进程与字段
            for (int i = 0; i < snap.Exes.Count; i++)
            {
                var st = snap.Exes[i];
                if (st.Exe == null) continue;
                if (!os.exes.Contains(st.Exe))
                {
                    int idx = Math.Min(i, os.exes.Count);
                    os.exes.Insert(idx, st.Exe);
                }
                snap.RestoreFields(st);
            }
        }

        internal static void DrawLayers(OS os)
        {
            if (os == null || os.exes == null) return;
            int dIdx = 0, rIdx = 0, nIdx = 0;
            for (int i = 0; i < os.exes.Count; i++)
            {
                var u = os.exes[i] as UnshareExe;
                if (u == null || !u.Active || u.isExiting) continue;
                if (u.NsDisplay)
                    DrawLayer(os, os.display, u, dIdx++, 0, new Color(255, 40, 200), "display");
                if (u.NsRam)
                    DrawLayer(os, os.ram, u, rIdx++, 1, new Color(0, 200, 255), "ram");
                if (u.NsNetmap)
                    DrawLayer(os, os.netMap, u, nIdx++, 2, new Color(255, 160, 0), "netmap");
            }
        }

        private static void DrawLayer(OS os, Module mod, UnshareExe owner, int layerIndex, int kind, Color color, string label)
        {
            if (mod == null || !mod.visible) return;
            var sb = mod.spriteBatch ?? GuiData.spriteBatch;
            if (sb == null || Utils.white == null) return;

            Rectangle full = new Rectangle(
                mod.bounds.X,
                mod.bounds.Y - Module.PANEL_HEIGHT,
                mod.bounds.Width,
                mod.bounds.Height + Module.PANEL_HEIGHT);
            int inset = 2 + (owner.Depth - 1) * 4 + layerIndex * 2;
            var r = new Rectangle(full.X + inset, full.Y + inset,
                full.Width - inset * 2, full.Height - inset * 2);
            if (r.Width <= 4 || r.Height <= 4) return;

            // 半透明带色容器层
            sb.Draw(Utils.white, r, color * 0.14f);
            Outline(sb, r, 2, color * 0.85f);
            var inner = new Rectangle(r.X + 4, r.Y + 4, r.Width - 8, r.Height - 8);
            if (inner.Width > 4 && inner.Height > 4)
                Outline(sb, inner, 1, color * 0.45f);

            string extra = "";
            if (kind == 1)
            {
                int used = RamUsed(os, owner);
                int cap = owner.RamCapacity > 0 ? owner.RamCapacity : os.totalRam;
                extra = " " + used + "/" + cap + "mb";
                // 在 RAM 信息条下缘画一条本层占用条
                try
                {
                    if (os.ram != null)
                    {
                        var infoBar = new Rectangle(os.ram.bounds.X + 1, os.ram.bounds.Y + 1,
                            os.ram.bounds.Width - 2, RamModule.contentStartOffset);
                        float frac = cap > 0 ? Math.Min(1f, (float)used / cap) : 0f;
                        int w = (int)(infoBar.Width * frac);
                        if (w > 0)
                            sb.Draw(Utils.white, new Rectangle(infoBar.X, infoBar.Y + infoBar.Height - 4, w, 3),
                                color * 0.9f);
                    }
                }
                catch { }
            }
            else if (kind == 2)
            {
                // 叠加层上标出本层新发现的节点
                try
                {
                    int added = DrawNetmapMarkers(os, owner, sb, color);
                    if (added > 0) extra = " +" + added;
                }
                catch { }
            }

            var font = GuiData.tinyfont ?? GuiData.detailfont;
            if (font != null)
            {
                string txt = "unshare:" + label + " L" + owner.Depth + extra + " [PID " + owner.PID + "]";
                Vector2 sz = font.MeasureString(txt);
                int lineH = (int)sz.Y + 1;
                if (lineH < 12) lineH = 12;
                var pos = new Vector2(full.X + full.Width - sz.X - 5, full.Y + 2 + (owner.Depth - 1) * lineH);
                sb.Draw(Utils.white, new Rectangle((int)pos.X - 3, (int)pos.Y - 1,
                    (int)sz.X + 6, (int)sz.Y + 2), new Color(0, 0, 0, 150));
                sb.DrawString(font, txt, pos, color);
            }
        }

        private static int DrawNetmapMarkers(OS os, UnshareExe owner, SpriteBatch sb, Color color)
        {
            var nm = os.netMap;
            if (nm == null || nm.nodes == null || nm.visibleNodes == null || owner.NetSnap == null) return 0;
            int count = 0;
            for (int k = 0; k < nm.visibleNodes.Count; k++)
            {
                int idx = nm.visibleNodes[k];
                if (idx < 0 || idx >= nm.nodes.Count) continue;
                if (owner.NetSnap.VisibleSet.Contains(idx)) continue;
                var node = nm.nodes[idx];
                if (node == null || node.disabled) continue;
                count++;
                Vector2 np = nm.GetNodeDrawPos(node, idx);
                int nx = nm.bounds.X + (int)np.X;
                int ny = nm.bounds.Y + (int)np.Y;
                var nr = new Rectangle(nx - 1, ny - 1, NetworkMap.NODE_SIZE + 2, NetworkMap.NODE_SIZE + 2);
                sb.Draw(Utils.white, nr, color * 0.18f);
                Outline(sb, nr, 2, color * 0.95f);
            }
            return count;
        }

        private static void Outline(SpriteBatch sb, Rectangle r, int thickness, Color c)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            sb.Draw(Utils.white, new Rectangle(r.X, r.Y, r.Width, thickness), c);
            sb.Draw(Utils.white, new Rectangle(r.X, r.Bottom - thickness, r.Width, thickness), c);
            sb.Draw(Utils.white, new Rectangle(r.X, r.Y, thickness, r.Height), c);
            sb.Draw(Utils.white, new Rectangle(r.Right - thickness, r.Y, thickness, r.Height), c);
        }
    }

    internal static class UnshareLayersHook
    {
        // OS.drawModules postfix：在所有原有模块/EXE 之上叠加 unshare 容器层
        internal static void Postfix(OS __instance)
        {
            try { UnshareManager.DrawLayers(__instance); }
            catch { }
        }
    }

    internal static class UnshareCommand
    {
        [ThreadStatic] private static UnshareExe _currentParent;

        internal static UnshareExe CurrentParent
        {
            get { return _currentParent; }
        }

        internal static void Register()
        {
            Commands.Add("unshare", Run);
        }

        private static void Usage(Ctx c)
        {
            c.Err.WriteLine("Usage: unshare [--display|-d] [--ram|-r] [--netmap|-n] [--all|-a] [-- command...]");
            c.Err.WriteLine("  --display   overlay a display namespace layer");
            c.Err.WriteLine("  --ram       overlay a RAM namespace layer");
            c.Err.WriteLine("  --netmap    overlay a netmap namespace layer");
            c.Err.WriteLine("  --all       enable all three namespaces");
            c.Err.WriteLine("  -- command  run command inside the new layer (supports nesting)");
            c.Err.WriteLine("Kill the unshare process (kill <pid> / pkill unshare) to remove its layer.");
        }

        private static int Run(Ctx c, string[] args)
        {
            bool d = false, r = false, n = false;
            var child = new List<string>();
            bool parsing = true;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (parsing)
                {
                    if (a == "--") { parsing = false; continue; }
                    if (a == "--help" || a == "-h") { Usage(c); return 0; }
                    if (a == "--display") { d = true; continue; }
                    if (a == "--ram") { r = true; continue; }
                    if (a == "--netmap" || a == "--net-map") { n = true; continue; }
                    if (a == "--all") { d = r = n = true; continue; }
                    if (a.Length > 1 && a[0] == '-' && a[1] != '-')
                    {
                        bool bad = false;
                        for (int j = 1; j < a.Length; j++)
                        {
                            switch (a[j])
                            {
                                case 'd': d = true; break;
                                case 'r': r = true; break;
                                case 'n': n = true; break;
                                case 'a': d = r = n = true; break;
                                default: bad = true; break;
                            }
                        }
                        if (bad)
                        {
                            c.Err.WriteLine("unshare: invalid option -- '" + a + "'");
                            Usage(c);
                            return 1;
                        }
                        continue;
                    }
                    if (a.StartsWith("--"))
                    {
                        c.Err.WriteLine("unshare: unrecognized option: " + a);
                        Usage(c);
                        return 1;
                    }
                    parsing = false;
                }
                child.Add(a);
            }

            if (!d && !r && !n)
            {
                Usage(c);
                return 1;
            }

            OS os = c.Os;
            if (os == null)
            {
                c.Err.WriteLine("unshare: no OS instance");
                return 1;
            }

            int y = os.ram.bounds.Y + RamModule.contentStartOffset;
            for (int i = 0; i < os.exes.Count; i++)
                y += os.exes[i].bounds.Height;
            var location = new Rectangle(os.ram.bounds.X, y, RamModule.MODULE_WIDTH, (int)OS.EXE_MODULE_HEIGHT);

            UnshareExe parent = _currentParent;
            if (parent == null)
            {
                var curSession = ShellSessions.Current(os);
                if (curSession != null) parent = curSession.OwnerLayer;
            }
            if (parent == null)
            {
                var nse = NsenterCommand.Current;
                if (nse != null) parent = nse.TargetLayer;
            }
            var exe = new UnshareExe(location, os, d, r, n, parent);
            if (child.Count > 0) exe.Ephemeral = true;

            // 直接 addExe（与游戏自身在命令线程中 launchExecutable 的模式一致）
            os.addExe(exe);
            if (!os.exes.Contains(exe))
            {
                c.Err.WriteLine("unshare: failed to create namespace");
                return 1;
            }

            string names = (d ? "display " : "") + (r ? "ram " : "") + (n ? "netmap " : "");
            names = names.Trim();
            c.Out.WriteLine("unshare: created namespace [" + names + "] (PID " + exe.PID + ", layer " + exe.Depth + ")");

            int code = 0;
            if (child.Count > 0)
            {
                HashSet<ExeModule> before = new HashSet<ExeModule>(os.exes);
                var prev = _currentParent;
                _currentParent = exe;
                try
                {
                    var argv = child.ToArray();
                    Shell.SetDisplay(os, argv);
                    code = Shell.ExecArgv(os, argv, c.Out, c.Err);
                }
                finally
                {
                    _currentParent = prev;
                }

                // 收集本次子命令启动的普通进程（嵌套 unshare 不算做“等待完成”的普通进程）
                for (int i = 0; i < os.exes.Count; i++)
                {
                    var e = os.exes[i];
                    if (e == null || before.Contains(e) || e == exe) continue;
                    if (e is UnshareExe)
                    {
                        var nu = (UnshareExe)e;
                        if (nu.Parent == exe) exe.HasNestedUnshare = true;
                    }
                    else
                    {
                        exe.ChildExes.Add(e);
                    }
                }

                exe.CommandFinished = true;
                // 不在此处立即销毁：delayer.Post 型子进程（如 nano）下一帧才 addExe，
                // 统一交给 CheckEphemeral 宽限 3 帧后判定，防止把未出生的子进程丢在层外
            }
            return code;
        }
    }
}
