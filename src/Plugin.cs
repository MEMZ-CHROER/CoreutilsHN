using System;
using BepInEx;
using BepInEx.Hacknet;
using HarmonyLib;
using Hacknet;

namespace Coreutils
{
    [BepInPlugin("dev.csel.coreutils", "CoreutilsHN-CSEL", "1.2.0")]
    public class CoreutilsPlugin : HacknetPlugin
    {
        public override bool Load()
        {
            var h = HarmonyInstance;
            Commands.RegisterAll();
            TryPatch(h, AccessTools.Method(typeof(OS), "execute"),
                new HarmonyMethod(typeof(ExecuteHook), nameof(ExecuteHook.Prefix)), null, "OS.execute");
            TryPatch(h, AccessTools.Method(typeof(Terminal), "writeLine"),
                new HarmonyMethod(typeof(CaptureHooks), nameof(CaptureHooks.WriteLinePrefix)), null, "Terminal.writeLine");
            TryPatch(h, AccessTools.Method(typeof(Terminal), "write"),
                new HarmonyMethod(typeof(CaptureHooks), nameof(CaptureHooks.WritePrefix)), null, "Terminal.write");
            TryPatch(h, AccessTools.Method(typeof(MainMenu), "DrawBackgroundAndTitle"),
                null, new HarmonyMethod(typeof(MenuOverlay), nameof(MenuOverlay.Postfix)), "MainMenu.DrawBackgroundAndTitle");
            TryPatch(h, AccessTools.Method(typeof(OS), "addExe"),
                new HarmonyMethod(typeof(UnshareManager), nameof(UnshareManager.AddExePrefix)), null, "OS.addExe");
            TryPatch(h, AccessTools.Method(typeof(OS), "Update", new Type[] { typeof(Microsoft.Xna.Framework.GameTime), typeof(bool), typeof(bool) }),
                null, new HarmonyMethod(typeof(UnshareManager), nameof(UnshareManager.UpdatePostfix)), "OS.Update");
            TryPatch(h, AccessTools.Method(typeof(OS), "drawModules"),
                null, new HarmonyMethod(typeof(UnshareLayersHook), nameof(UnshareLayersHook.Postfix)), "OS.drawModules");
            TryPatch(h, AccessTools.Method(typeof(ForkBombExe), "Update"),
                new HarmonyMethod(typeof(UnshareManager), nameof(UnshareManager.ForkBombUpdatePrefix)), null, "ForkBombExe.Update");
            TryPatch(h, AccessTools.Method(typeof(ForkBombExe), "Completed"),
                new HarmonyMethod(typeof(UnshareManager), nameof(UnshareManager.ForkBombCompletedPrefix)), null, "ForkBombExe.Completed");
            TryPatch(h, AccessTools.Method(typeof(Terminal), "doGui"),
                new HarmonyMethod(typeof(FocusHooks), nameof(FocusHooks.TerminalGuiPrefix)), null, "Terminal.doGui (focus)");
            var pl = AccessTools.TypeByName("Hacknet.ProgramList");
            if (pl != null)
                TryPatch(h, AccessTools.Method(pl, "init"), null,
                    new HarmonyMethod(typeof(ExecuteHook), nameof(ExecuteHook.ProgramListPostfix)), "ProgramList.init");
            Console.WriteLine("[Coreutils] v1.2.0 loaded");
            return true;
        }

        private static void TryPatch(Harmony h, System.Reflection.MethodInfo target,
            HarmonyMethod prefix, HarmonyMethod postfix, string label)
        {
            if (target == null) { Console.WriteLine("[Coreutils] target not found: " + label); return; }
            try { h.Patch(target, prefix: prefix, postfix: postfix); }
            catch (Exception e) { Console.WriteLine("[Coreutils] patch " + label + " failed: " + e.Message); }
        }
    }

    internal static class MenuOverlay
    {
        internal static void Postfix()
        {
            try
            {
                var c = new Microsoft.Xna.Framework.Color?(Microsoft.Xna.Framework.Color.Magenta);
                Label(816f, 244f, "+ Coreutils v1.2.0", c);
            }
            catch { }
        }

        private static void Label(float x, float y, string text, Microsoft.Xna.Framework.Color? color)
        {
            Hacknet.Gui.TextItem.doFontLabel(
                new Microsoft.Xna.Framework.Vector2(x, y), text,
                Hacknet.GuiData.smallfont, color, 300f, 26f, false);
        }
        // CSEL 依赖链（暂时注释，后续需要时恢复）
        // private static void Bullet(float x, float y, string text, Microsoft.Xna.Framework.Color? color)
        // {
        //     var font = Hacknet.GuiData.smallfont;
        //     Label(x, y, "*", color);
        //     float gap = font.MeasureString("*").X + font.MeasureString(" ").X * 1.5f;
        //     Hacknet.Gui.TextItem.doFontLabel(
        //         new Microsoft.Xna.Framework.Vector2(x + gap, y), text,
        //         font, color, 300f, 26f, false);
        // }
    }

    internal static class ExecuteHook
    {
        internal static bool Prefix(OS __instance, string text)
        {
            try
            {
                var t = __instance.terminal;
                if (t == null || t.preventingExecution) return true;
                if (string.IsNullOrEmpty(text)) return true;
                if (!string.Equals(text, t.currentLine, StringComparison.Ordinal)) return true;
                if (!Shell.ShouldHandle(text)) return true;
                var os = __instance;
                var th = new System.Threading.Thread(delegate()
                {
                    try { Shell.Run(text, os); }
                    catch (Exception e) { try { os.write("coreutils: " + e.Message); } catch { } }
                });
                th.IsBackground = true;
                th.Name = "coreutils";
                th.Start();
                return false;
            }
            catch { return true; }
        }

        internal static void ProgramListPostfix()
        {
            try { Commands.RegisterCompletions(); } catch { }
        }
    }
}
