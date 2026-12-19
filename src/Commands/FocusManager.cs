using System;
using System.Collections.Generic;
using Hacknet;
using Microsoft.Xna.Framework;

namespace Coreutils
{
    /// <summary>
    /// 键盘焦点管理：null = 终端（游戏原生行为）；
    /// 持有某个 ExeModule（如 nano）时该进程独占键盘，终端输入被挂起。
    /// 进程被杀/退出后焦点自动回落到终端。
    /// </summary>
    internal static class FocusManager
    {
        private static readonly Dictionary<OS, ExeModule> Focus = new Dictionary<OS, ExeModule>();

        internal static void Set(OS os, ExeModule owner)
        {
            if (os == null) return;
            if (owner == null)
            {
                // Set(os, null) 只由"确要归还焦点"的路径调用；
                // 但若期间焦点已被转移到别的进程（如点击了另一个 nano），不得误清
                // —— 该重载语义保留为强制归还，由调用方保证时机。
                Focus.Remove(os);
            }
            else Focus[os] = owner;
        }

        internal static ExeModule Get(OS os)
        {
            if (os == null) return null;
            ExeModule m;
            if (!Focus.TryGetValue(os, out m)) return null;
            if (m == null || m.isExiting || m.needsRemoval)
            {
                Focus.Remove(os);
                return null;
            }
            return m;
        }

        internal static void Clear(OS os, ExeModule owner)
        {
            if (os == null || owner == null) return;
            ExeModule m;
            if (Focus.TryGetValue(os, out m) && ReferenceEquals(m, owner))
                Focus.Remove(os);
        }

        internal static void Clear(OS os)
        {
            if (os == null) return;
            Focus.Remove(os);
        }

        internal static bool BlocksTerminal(OS os)
        {
            return Get(os) != null;
        }
    }

    internal static class FocusHooks
    {
        // Terminal.doGui Prefix：
        //  - 焦点被交互进程（nano 等）持有时，跳过终端输入处理；
        //  - 但点击 Terminal 块（或 Display 以外的任何模块）→ 归还焦点并恢复终端输入。
        internal static bool TerminalGuiPrefix(Terminal __instance)
        {
            try
            {
                if (__instance == null || __instance.os == null) return true;
                var owner = FocusManager.Get(__instance.os);
                if (owner == null) return true;

                // 点击检测
                if (GuiData.mouseWasPressed())
                {
                    Point mp = GuiData.getMousePoint();
                    bool inTerminal = __instance.bounds.Contains(mp);

                    // 点击 Terminal 块 → 还焦点
                    if (inTerminal)
                    {
                        FocusManager.Clear(__instance.os);
                        return true;
                    }

                    // 点击 Display 之外（RAM / netmap / 其他）→ 还焦点
                    Rectangle? dispRect = NanoExe.LastDisplayRect;
                    if (dispRect == null || !dispRect.Value.Contains(mp))
                    {
                        FocusManager.Clear(__instance.os);
                        return true;
                    }
                }

                // 焦点持有者仍活跃则终端不处理输入
                return false;
            }
            catch { return true; }
        }
    }
}
