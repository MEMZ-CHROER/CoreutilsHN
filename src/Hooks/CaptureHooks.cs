using System.Text;
using Hacknet;

namespace Coreutils
{
    internal sealed class Capture
    {
        internal readonly Terminal Terminal;
        internal readonly StringBuilder Buf = new StringBuilder();
        internal Capture(Terminal t) { Terminal = t; }
        internal void Line(string s) { Buf.Append(s).Append('\n'); }
        internal void Raw(string s) { Buf.Append(s); }
        internal string Text { get { return Buf.ToString(); } }
    }

    internal static class CaptureHooks
    {
        [System.ThreadStatic]
        private static Capture _cap;

        internal static void Push(Capture c) { _cap = c; }
        internal static void Pop() { _cap = null; }

        internal static bool WriteLinePrefix(Terminal __instance, string text)
        {
            var c = _cap;
            if (c != null && ReferenceEquals(c.Terminal, __instance)) { c.Line(text); return false; }
            return true;
        }

        internal static bool WritePrefix(Terminal __instance, string text)
        {
            var c = _cap;
            if (c != null && ReferenceEquals(c.Terminal, __instance)) { c.Raw(text); return false; }
            return true;
        }
    }
}
