using System;
using BepInEx;
using BepInEx.Hacknet;
using HarmonyLib;
using Hacknet;

namespace Coreutils
{
    [BepInPlugin("dev.csel.coreutils", "CoreutilsHN-CSEL", "1.0.0")]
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
            var pl = AccessTools.TypeByName("Hacknet.ProgramList");
            if (pl != null)
                TryPatch(h, AccessTools.Method(pl, "init"), null,
                    new HarmonyMethod(typeof(ExecuteHook), nameof(ExecuteHook.ProgramListPostfix)), "ProgramList.init");
            Console.WriteLine("[Coreutils] v1.0.0 loaded - CSEL " + (CselLink.Detected ? "detected" : "not detected (standalone mode)"));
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

    internal static class CselLink
    {
        private static bool? _detected;
        internal static bool Detected
        {
            get
            {
                if (_detected.HasValue) return _detected.Value;
                bool found = false;
                try
                {
                    foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (a.GetName().Name == "CSEL") { found = true; break; }
                    }
                }
                catch { }
                _detected = found;
                return found;
            }
        }
    }

    internal static class MenuOverlay
    {
        internal static void Postfix()
        {
            try
            {
                var c = new Microsoft.Xna.Framework.Color?(Microsoft.Xna.Framework.Color.Magenta);
                Label(816f, 244f, "+ Coreutils v1.0.0", c);
                float y = 267f;
                float x = 818f;
                if (CselLink.Detected)
                {
                    Bullet(x, y, "CSEL Detected ! Enjoy!", c);
                }
                else
                {
                    Bullet(x, y, "CSEL Not Found !", c);
                    y += 18f;
                    Bullet(x, y, "But you can still using it !", c);
                    y += 18f;
                    Bullet(x, y, "Enjoy !", c);
                }
            }
            catch { }
        }

        private static void Label(float x, float y, string text, Microsoft.Xna.Framework.Color? color)
        {
            Hacknet.Gui.TextItem.doFontLabel(
                new Microsoft.Xna.Framework.Vector2(x, y), text,
                Hacknet.GuiData.smallfont, color, 300f, 26f, false);
        }

        /// <summary>Draws "*" then the text at 1.5 space-widths to its right.</summary>
        private static void Bullet(float x, float y, string text, Microsoft.Xna.Framework.Color? color)
        {
            var font = Hacknet.GuiData.smallfont;
            Label(x, y, "*", color);
            float gap = font.MeasureString("*").X + font.MeasureString(" ").X * 1.5f;
            Hacknet.Gui.TextItem.doFontLabel(
                new Microsoft.Xna.Framework.Vector2(x + gap, y), text,
                font, color, 300f, 26f, false);
        }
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
