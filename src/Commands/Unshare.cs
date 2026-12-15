using System;
using System.Collections.Generic;
using Hacknet;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Coreutils
{
    /// <summary>
    /// unshare 容器进程：存在于 os.exes 中（可被 ps / kill / pkill / killall 管理）。
    /// 每个启用的命名空间在对应的 UI 模块上叠加绘制一层容器层；
    /// 进程被杀掉/移除后，层随之消失。
    /// </summary>
    internal sealed class UnshareExe : ExeModule
    {
        internal bool NsDisplay;
        internal bool NsRam;
        internal bool NsNetmap;
        internal bool Active = true;

        internal UnshareExe(Rectangle location, OS os, bool display, bool ram, bool netmap)
            : base(location, os)
        {
            NsDisplay = display;
            NsRam = ram;
            NsNetmap = netmap;
            IdentifierName = "unshare";
            targetIP = os.thisComputer.ip;
            ramCost = 34;
        }

        public override void LoadContent()
        {
            base.LoadContent();
        }

        public override void Killed()
        {
            Active = false;
            NsDisplay = false;
            NsRam = false;
            NsNetmap = false;
            base.Killed();
        }

        public override void Draw(float t)
        {
            base.Draw(t);
            this.drawOutline();
            this.drawTarget("ns:");
            var parts = new List<string>();
            if (NsDisplay) parts.Add("display");
            if (NsRam) parts.Add("ram");
            if (NsNetmap) parts.Add("netmap");
            string s = parts.Count > 0 ? string.Join(" ", parts.ToArray()) : "(none)";
            if (spriteBatch != null && GuiData.tinyfont != null)
                spriteBatch.DrawString(GuiData.tinyfont, s,
                    new Vector2(bounds.X + 4, bounds.Y + 16), os.semiTransText);
        }
    }

    internal static class UnshareCommand
    {
        internal static void Register()
        {
            Commands.Add("unshare", Run);
        }

        private static void Usage(Ctx c)
        {
            c.Err.WriteLine("Usage: unshare [--display|-d] [--ram|-r] [--netmap|-n] [--all|-a]");
            c.Err.WriteLine("  --display   overlay a display namespace layer");
            c.Err.WriteLine("  --ram       overlay a RAM namespace layer");
            c.Err.WriteLine("  --netmap    overlay a netmap namespace layer");
            c.Err.WriteLine("  --all       enable all three namespaces");
            c.Err.WriteLine("Kill the unshare process (kill <pid> / pkill unshare) to remove its layer.");
        }

        private static int Run(Ctx c, string[] args)
        {
            bool d = false, r = false, n = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--help" || a == "-h")
                {
                    Usage(c);
                    return 0;
                }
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
                c.Err.WriteLine("unshare: unrecognized argument: " + a);
                Usage(c);
                return 1;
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
            var exe = new UnshareExe(location, os, d, r, n);

            if (os.ramAvaliable < exe.ramCost)
            {
                c.Err.WriteLine("unshare: insufficient memory");
                return 1;
            }

            // 在游戏主线程执行 addExe，避免跨线程修改 os.exes
            os.delayer.Post(ActionDelayer.NextTick(), delegate { os.addExe(exe); });

            string names = (d ? "display " : "") + (r ? "ram " : "") + (n ? "netmap " : "");
            names = names.Trim();
            c.Out.WriteLine("unshare: created namespace [" + names + "] (PID " + exe.PID + ")");
            return 0;
        }
    }

    internal static class UnshareLayers
    {
        // OS.drawModules postfix：在所有原有模块/EXE 之上叠加 unshare 容器层
        internal static void Postfix(OS __instance)
        {
            try
            {
                if (__instance == null || __instance.exes == null) return;
                var exes = __instance.exes;
                int dIdx = 0, rIdx = 0, nIdx = 0;
                for (int i = 0; i < exes.Count; i++)
                {
                    var u = exes[i] as UnshareExe;
                    if (u == null || !u.Active || u.isExiting) continue;
                    if (u.NsDisplay)
                        DrawLayer(__instance.display, u, dIdx++, new Color(255, 40, 200), "display");
                    if (u.NsRam)
                        DrawLayer(__instance.ram, u, rIdx++, new Color(0, 200, 255), "ram");
                    if (u.NsNetmap)
                        DrawLayer(__instance.netMap, u, nIdx++, new Color(255, 160, 0), "netmap");
                }
            }
            catch { }
        }

        private static void DrawLayer(Module mod, UnshareExe owner, int layerIndex, Color color, string label)
        {
            if (mod == null || !mod.visible) return;
            var sb = mod.spriteBatch ?? GuiData.spriteBatch;
            if (sb == null || Utils.white == null) return;

            Rectangle full = new Rectangle(
                mod.bounds.X,
                mod.bounds.Y - Module.PANEL_HEIGHT,
                mod.bounds.Width,
                mod.bounds.Height + Module.PANEL_HEIGHT);
            int inset = 2 + layerIndex * 4;
            var r = new Rectangle(full.X + inset, full.Y + inset,
                full.Width - inset * 2, full.Height - inset * 2);
            if (r.Width <= 4 || r.Height <= 4) return;

            // 半透明容器层底色
            sb.Draw(Utils.white, r, color * 0.14f);
            // 外层边框
            Outline(sb, r, 2, color * 0.85f);
            // 内层嵌套边框（容器层）
            var inner = new Rectangle(r.X + 4, r.Y + 4, r.Width - 8, r.Height - 8);
            if (inner.Width > 4 && inner.Height > 4)
                Outline(sb, inner, 1, color * 0.45f);

            // 标签（模块标题栏右侧）
            var font = GuiData.tinyfont ?? GuiData.detailfont;
            if (font != null)
            {
                string txt = "unshare:" + label + " [PID " + owner.PID + "]";
                Vector2 sz = font.MeasureString(txt);
                var pos = new Vector2(full.X + full.Width - sz.X - 5, full.Y + 2);
                sb.Draw(Utils.white, new Rectangle((int)pos.X - 3, (int)pos.Y - 1,
                    (int)sz.X + 6, (int)sz.Y + 2), new Color(0, 0, 0, 150));
                sb.DrawString(font, txt, pos, color);
            }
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
}
