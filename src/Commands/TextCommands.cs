using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Hacknet;

namespace Coreutils
{
    internal static class TextCommands
    {
        internal static void Register()
        {
            Commands.Add("cat", Cat);
            Commands.Add("head", Head);
            Commands.Add("tail", Tail);
            Commands.Add("nl", Nl);
            Commands.Add("tac", Tac);
            Commands.Add("rev", Rev);
            Commands.Add("wc", Wc);
            Commands.Add("cut", Cut);
            Commands.Add("paste", Paste);
            Commands.Add("sort", Sort);
            Commands.Add("uniq", Uniq);
            Commands.Add("comm", Comm);
            Commands.Add("cmp", Cmp);
            Commands.Add("grep", Grep);
            Commands.Add("egrep", Grep);
            Commands.Add("fgrep", Grep);
            Commands.Add("sed", Sed);
            Commands.Add("strings", Strings);
            Commands.Add("tee", Tee);
            Commands.Add("count", Count);
            Commands.Add("od", Od);
            Commands.Add("xxd", Xxd);
        }

        private static List<string> Files(string[] a)
        {
            var f = new List<string>();
            foreach (var x in a) if (x.Length > 0 && x[0] != '-') f.Add(x);
            return f;
        }

        private static bool Flag(string[] a, string name)
        {
            foreach (var x in a) if (x == name) return true;
            return false;
        }

        private static int OptInt(string[] a, string name, int def, out bool found)
        {
            found = false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == name && i + 1 < a.Length)
                {
                    int v; if (int.TryParse(a[i + 1], out v)) { found = true; return v; }
                }
                else if (a[i].StartsWith(name) && a[i].Length > name.Length)
                {
                    int v; if (int.TryParse(a[i].Substring(name.Length), out v)) { found = true; return v; }
                }
                else if (name == "-n" && a[i].Length > 1 && a[i][0] == '-' && a[i][1] >= '0' && a[i][1] <= '9')
                {
                    int v; if (int.TryParse(a[i].Substring(1), out v)) { found = true; return v; }
                }
            }
            return def;
        }

        private static int Cat(Ctx c, string[] a)
        {
            bool number = Flag(a, "-n");
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "cat", files, out data, out code)) return code;
            var lines = Fs.SplitLines(data);
            if (number) for (int i = 0; i < lines.Length; i++) c.Out.WriteLine((i + 1).ToString().PadLeft(6) + "\t" + lines[i]);
            else foreach (var l in lines) c.Out.WriteLine(l);
            if (files.Count == 1)
            {
                Folder d; var fe = Fs.ResolveFile(c.Os, files[0], out d);
                if (fe != null)
                {
                    try
                    {
                        // DisplayModule's doCatDisplay resolves the file by bare name
                        // inside LastDisplayedFileFolder, so feed it the resolved name.
                        c.Os.display.command = "cat";
                        c.Os.display.commandArgs = new[] { "cat", fe.name };
                        c.Os.displayCache = fe.data;
                        c.Os.display.LastDisplayedFileFolder = d;
                        c.Os.display.LastDisplayedFileSourceIP = (c.Os.connectedComp ?? c.Os.thisComputer).ip;
                        c.Os.display.typeChanged();
                    }
                    catch { }
                }
            }
            return 0;
        }

        private static int Head(Ctx c, string[] a)
        {
            bool f; int n = OptInt(a, "-n", 10, out f);
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "head", files, out data, out code)) return code;
            var lines = Fs.SplitLines(data);
            for (int i = 0; i < lines.Length && i < n; i++) c.Out.WriteLine(lines[i]);
            return 0;
        }

        private static int Tail(Ctx c, string[] a)
        {
            bool f; int n = OptInt(a, "-n", 10, out f);
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "tail", files, out data, out code)) return code;
            var lines = Fs.SplitLines(data);
            int start = Math.Max(0, lines.Length - n);
            for (int i = start; i < lines.Length; i++) c.Out.WriteLine(lines[i]);
            return 0;
        }

        private static int Nl(Ctx c, string[] a)
        {
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "nl", files, out data, out code)) return code;
            int n = 1;
            foreach (var l in Fs.SplitLines(data))
            {
                if (l.Trim().Length == 0) c.Out.WriteLine("");
                else c.Out.WriteLine(n++.ToString().PadLeft(6) + "\t" + l);
            }
            return 0;
        }

        private static int Tac(Ctx c, string[] a)
        {
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "tac", files, out data, out code)) return code;
            var lines = Fs.SplitLines(data);
            for (int i = lines.Length - 1; i >= 0; i--) c.Out.WriteLine(lines[i]);
            return 0;
        }

        private static int Rev(Ctx c, string[] a)
        {
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "rev", files, out data, out code)) return code;
            foreach (var l in Fs.SplitLines(data))
            {
                var ch = l.ToCharArray();
                Array.Reverse(ch);
                c.Out.WriteLine(new string(ch));
            }
            return 0;
        }

        private static int Wc(Ctx c, string[] a)
        {
            bool l = Flag(a, "-l"), w = Flag(a, "-w"), ch = Flag(a, "-c");
            if (!l && !w && !ch) { l = w = ch = true; }
            var files = Files(a);
            long tl = 0, tw = 0, tc = 0;
            if (files.Count == 0)
            {
                Count(c.Stdin, ref tl, ref tw, ref tc);
                Print(c.Out, l, w, ch, tl, tw, tc, "");
                return 0;
            }
            foreach (var p in files)
            {
                Folder d; var fe = Fs.ResolveFile(c.Os, p, out d);
                if (fe == null) { c.Err.WriteLine("wc: " + p + ": No such file or directory"); continue; }
                long a1 = 0, a2 = 0, a3 = 0;
                Count(fe.data, ref a1, ref a2, ref a3);
                tl += a1; tw += a2; tc += a3;
                Print(c.Out, l, w, ch, a1, a2, a3, p);
            }
            if (files.Count > 1) Print(c.Out, l, w, ch, tl, tw, tc, "total");
            return 0;
        }

        private static void Count(string s, ref long lines, ref long words, ref long chars)
        {
            chars += s.Length;
            lines += Fs.SplitLines(s).Length;
            bool inWord = false;
            foreach (var ch in s)
            {
                if (char.IsWhiteSpace(ch)) inWord = false;
                else if (!inWord) { inWord = true; words++; }
            }
        }

        private static void Print(System.IO.TextWriter o, bool l, bool w, bool ch, long a, long b, long c, string name)
        {
            var parts = new List<string>();
            if (l) parts.Add(a.ToString());
            if (w) parts.Add(b.ToString());
            if (ch) parts.Add(c.ToString());
            o.WriteLine(string.Join(" ", parts) + (name.Length > 0 ? " " + name : ""));
        }

        private static List<int> Range(string s)
        {
            var r = new List<int>();
            foreach (var part in s.Split(','))
            {
                var p = part.Split('-');
                if (p.Length == 1) { int v; if (int.TryParse(p[0], out v)) r.Add(v); }
                else
                {
                    int lo = 1, hi = int.MaxValue;
                    if (p[0].Length > 0) int.TryParse(p[0], out lo);
                    if (p[1].Length > 0) int.TryParse(p[1], out hi);
                    for (int i = lo; i <= hi && i < 100000; i++) r.Add(i);
                }
            }
            return r;
        }

        private static int Cut(Ctx c, string[] a)
        {
            string delim = "\t"; string fields = null; string chars = null;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-d" && i + 1 < a.Length) delim = a[++i];
                else if (a[i] == "-f" && i + 1 < a.Length) fields = a[++i];
                else if (a[i] == "-c" && i + 1 < a.Length) chars = a[++i];
                else if (a[i].Length > 0 && a[i][0] != '-') files.Add(a[i]);
            }
            string data; int code;
            if (!Fs.ReadInputs(c, "cut", files, out data, out code)) return code;
            var idx = fields != null ? Range(fields) : null;
            var cidx = chars != null ? Range(chars) : null;
            foreach (var line in Fs.SplitLines(data))
            {
                if (cidx != null)
                {
                    var sb = new StringBuilder();
                    foreach (var i in cidx) if (i >= 1 && i <= line.Length) sb.Append(line[i - 1]);
                    c.Out.WriteLine(sb.ToString());
                }
                else
                {
                    var parts = delim.Length == 0 ? line.ToCharArray().Select(x => x.ToString()).ToArray() : line.Split(new[] { delim }, StringSplitOptions.None);
                    var sb = new StringBuilder();
                    bool first = true;
                    foreach (var i in idx)
                    {
                        if (i >= 1 && i <= parts.Length)
                        {
                            if (!first) sb.Append(delim);
                            sb.Append(parts[i - 1]);
                            first = false;
                        }
                    }
                    c.Out.WriteLine(sb.ToString());
                }
            }
            return 0;
        }

        private static int Paste(Ctx c, string[] a)
        {
            string delim = "\t";
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-d" && i + 1 < a.Length) delim = a[++i];
                else if (a[i].Length > 0 && a[i][0] != '-') files.Add(a[i]);
            }
            if (files.Count == 0) { foreach (var l in Fs.SplitLines(c.Stdin)) c.Out.WriteLine(l); return 0; }
            var sets = new List<string[]>();
            int max = 0;
            foreach (var p in files)
            {
                Folder d; var fe = Fs.ResolveFile(c.Os, p, out d);
                if (fe == null) { c.Err.WriteLine("paste: " + p + ": No such file or directory"); return 1; }
                var ls = Fs.SplitLines(fe.data);
                sets.Add(ls);
                if (ls.Length > max) max = ls.Length;
            }
            for (int i = 0; i < max; i++)
            {
                var sb = new StringBuilder();
                for (int j = 0; j < sets.Count; j++)
                {
                    if (j > 0) sb.Append(delim);
                    if (i < sets[j].Length) sb.Append(sets[j][i]);
                }
                c.Out.WriteLine(sb.ToString());
            }
            return 0;
        }

        private static int Sort(Ctx c, string[] a)
        {
            bool rev = Flag(a, "-r"), num = Flag(a, "-n"), uniq = Flag(a, "-u"), fold = Flag(a, "-f");
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "sort", files, out data, out code)) return code;
            var lines = Fs.SplitLines(data).ToList();
            if (num)
            {
                lines.Sort((x, y) =>
                {
                    double dx, dy;
                    double.TryParse(x.Trim(), out dx); double.TryParse(y.Trim(), out dy);
                    return dx.CompareTo(dy);
                });
            }
            else if (fold) lines.Sort(StringComparer.OrdinalIgnoreCase);
            else lines.Sort(StringComparer.Ordinal);
            if (rev) lines.Reverse();
            string prev = null;
            foreach (var l in lines)
            {
                if (uniq && prev == l) continue;
                c.Out.WriteLine(l);
                prev = l;
            }
            return 0;
        }

        private static int Uniq(Ctx c, string[] a)
        {
            bool cnt = Flag(a, "-c"), onlyDup = Flag(a, "-d"), onlyUniq = Flag(a, "-u");
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "uniq", files, out data, out code)) return code;
            var lines = Fs.SplitLines(data);
            int i = 0;
            while (i < lines.Length)
            {
                int j = i + 1; while (j < lines.Length && lines[j] == lines[i]) j++;
                int n = j - i;
                bool print = onlyDup ? n > 1 : (onlyUniq ? n == 1 : true);
                if (print)
                {
                    if (cnt) c.Out.WriteLine(n.ToString().PadLeft(7) + " " + lines[i]);
                    else c.Out.WriteLine(lines[i]);
                }
                i = j;
            }
            return 0;
        }

        private static int Comm(Ctx c, string[] a)
        {
            bool s1 = Flag(a, "-1"), s2 = Flag(a, "-2"), s3 = Flag(a, "-3");
            var files = Files(a);
            if (files.Count != 2) { c.Err.WriteLine("comm: needs 2 files"); return 1; }
            Folder d1, d2;
            var f1 = Fs.ResolveFile(c.Os, files[0], out d1);
            var f2 = Fs.ResolveFile(c.Os, files[1], out d2);
            if (f1 == null || f2 == null) { c.Err.WriteLine("comm: No such file or directory"); return 1; }
            var l1 = Fs.SplitLines(f1.data); var l2 = Fs.SplitLines(f2.data);
            int i1 = 0, i2 = 0;
            while (i1 < l1.Length || i2 < l2.Length)
            {
                int cmp = i1 >= l1.Length ? 1 : (i2 >= l2.Length ? -1 : string.CompareOrdinal(l1[i1], l2[i2]));
                if (cmp == 0)
                {
                    if (!s3) c.Out.WriteLine("\t\t" + l1[i1]);
                    i1++; i2++;
                }
                else if (cmp < 0)
                {
                    if (!s1) c.Out.WriteLine(l1[i1]);
                    i1++;
                }
                else
                {
                    if (!s2) c.Out.WriteLine("\t" + l2[i2]);
                    i2++;
                }
            }
            return 0;
        }

        private static int Cmp(Ctx c, string[] a)
        {
            if (a.Length < 2) { c.Err.WriteLine("cmp: needs 2 files"); return 1; }
            Folder d1, d2;
            var f1 = Fs.ResolveFile(c.Os, a[0], out d1);
            var f2 = Fs.ResolveFile(c.Os, a[1], out d2);
            if (f1 == null || f2 == null) { c.Err.WriteLine("cmp: No such file or directory"); return 2; }
            string s1 = f1.data, s2 = f2.data;
            int min = Math.Min(s1.Length, s2.Length);
            for (int i = 0; i < min; i++)
            {
                if (s1[i] != s2[i])
                {
                    int line = 1; for (int k = 0; k < i; k++) if (s1[k] == '\n') line++;
                    c.Out.WriteLine(a[0] + " " + a[1] + " differ: byte " + (i + 1) + ", line " + line);
                    return 1;
                }
            }
            if (s1.Length != s2.Length)
            {
                c.Out.WriteLine("cmp: EOF on " + (s1.Length < s2.Length ? a[0] : a[1]));
                return 1;
            }
            return 0;
        }

        private static int Grep(Ctx c, string[] a)
        {
            bool ic = Flag(a, "-i"), inv = Flag(a, "-v"), num = Flag(a, "-n"),
                 cnt = Flag(a, "-c"), fixedStr = Flag(a, "-F"), rec = Flag(a, "-r") || Flag(a, "-R");
            string pattern = null;
            var files = new List<string>();
            bool noMoreFlags = false;
            for (int i = 0; i < a.Length; i++)
            {
                var x = a[i];
                if (!noMoreFlags && x == "--") { noMoreFlags = true; continue; }
                if (!noMoreFlags && x.Length > 1 && x[0] == '-')
                {
                    if (x == "-e" && i + 1 < a.Length) { pattern = a[++i]; continue; }
                    continue;
                }
                if (pattern == null) pattern = x; else files.Add(x);
            }
            if (pattern == null) { c.Err.WriteLine("grep: no pattern"); return 2; }
            Regex re = null;
            if (!fixedStr)
            {
                var opts = RegexOptions.None;
                if (ic) opts |= RegexOptions.IgnoreCase;
                try { re = new Regex(pattern, opts); }
                catch (Exception e) { c.Err.WriteLine("grep: " + e.Message); return 2; }
            }
            bool multi = rec || files.Count > 1;
            int total = 0;
            if (rec)
            {
                var roots = files.Count == 0 ? new List<string> { "." } : files;
                foreach (var root in roots)
                {
                    var dir = Fs.ResolveDir(c.Os, root);
                    if (dir == null) { c.Err.WriteLine("grep: " + root + ": No such file or directory"); continue; }
                    Fs.Walk(dir, Fs.AbsPath(c.Os, dir).TrimEnd('/'), delegate(Folder f, string p) { },
                        delegate(FileEntry fe, string p) { total += GrepText(c, fe.data, p, re, pattern, ic, inv, num, cnt, fixedStr); });
                    Folder d0 = dir;
                    foreach (var fe in d0.files) total += GrepText(c, fe.data, Fs.AbsPath(c.Os, d0) + "/" + fe.name, re, pattern, ic, inv, num, cnt, fixedStr);
                }
            }
            else if (files.Count == 0)
            {
                total += GrepText(c, c.Stdin, null, re, pattern, ic, inv, num, cnt, fixedStr);
            }
            else
            {
                foreach (var p in files)
                {
                    Folder d; var fe = Fs.ResolveFile(c.Os, p, out d);
                    if (fe == null) { c.Err.WriteLine("grep: " + p + ": No such file or directory"); continue; }
                    total += GrepText(c, fe.data, multi ? p : null, re, pattern, ic, inv, num, cnt, fixedStr);
                }
            }
            return total > 0 ? 0 : 1;
        }

        private static int GrepText(Ctx c, string text, string name, Regex re, string pattern,
            bool ic, bool inv, bool num, bool cnt, bool fixedStr)
        {
            var lines = Fs.SplitLines(text);
            int hits = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                bool m = fixedStr
                    ? (ic ? lines[i].IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0
                          : lines[i].IndexOf(pattern, StringComparison.Ordinal) >= 0)
                    : re.IsMatch(lines[i]);
                if (inv) m = !m;
                if (!m) continue;
                hits++;
                if (cnt) continue;
                var sb = new StringBuilder();
                if (name != null) sb.Append(name).Append(':');
                if (num) sb.Append(i + 1).Append(':');
                sb.Append(lines[i]);
                c.Out.WriteLine(sb.ToString());
            }
            if (cnt) c.Out.WriteLine((name != null ? name + ":" : "") + hits);
            return hits;
        }

        private static int Sed(Ctx c, string[] a)
        {
            bool quiet = false;
            string script = null;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-n") { quiet = true; continue; }
                if (a[i] == "-e" && i + 1 < a.Length) { script = a[++i]; continue; }
                if (script == null) script = a[i]; else files.Add(a[i]);
            }
            if (script == null) { c.Err.WriteLine("sed: no script"); return 2; }
            string data; int code;
            if (!Fs.ReadInputs(c, "sed", files, out data, out code)) return code;
            Regex re = null; string repl = null; bool global = false;
            bool del = false, plainPrint = false, pFlag = false;
            if (script.Length > 1 && script[0] == 's')
            {
                char delim = script[1];
                int p1 = script.IndexOf(delim, 2);
                int p2 = p1 < 0 ? -1 : script.IndexOf(delim, p1 + 1);
                if (p1 < 0 || p2 < 0) { c.Err.WriteLine("sed: bad s command"); return 2; }
                string pat = script.Substring(2, p1 - 2);
                repl = script.Substring(p1 + 1, p2 - p1 - 1);
                string flags = script.Substring(p2 + 1);
                global = flags.IndexOf('g') >= 0;
                pFlag = flags.IndexOf('p') >= 0;
                try { re = new Regex(pat); }
                catch (Exception e) { c.Err.WriteLine("sed: " + e.Message); return 2; }
                repl = repl.Replace("&", "$0");
            }
            else if (script.Trim() == "d") del = true;
            else if (script.Trim() == "p") plainPrint = true;
            foreach (var line in Fs.SplitLines(data))
            {
                if (del) continue;
                string outLine = line;
                bool changed = false;
                if (re != null)
                {
                    outLine = global ? re.Replace(line, repl) : re.Replace(line, repl, 1);
                    changed = outLine != line;
                }
                if (!quiet) c.Out.WriteLine(outLine);
                else if (plainPrint || (pFlag && changed)) c.Out.WriteLine(outLine);
            }
            return 0;
        }

        private static int Strings(Ctx c, string[] a)
        {
            bool f; int min = OptInt(a, "-n", 4, out f);
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "strings", files, out data, out code)) return code;
            var sb = new StringBuilder();
            foreach (var ch in data)
            {
                if (ch >= 32 && ch < 127) sb.Append(ch);
                else
                {
                    if (sb.Length >= min) c.Out.WriteLine(sb.ToString());
                    sb.Length = 0;
                }
            }
            if (sb.Length >= min) c.Out.WriteLine(sb.ToString());
            return 0;
        }

        private static int Tee(Ctx c, string[] a)
        {
            bool append = Flag(a, "-a");
            var files = Files(a);
            foreach (var p in files)
            {
                var dir = Fs.ResolveDir(c.Os, Fs.DirName(p) == "." ? "" : Fs.DirName(p));
                if (dir == null) { c.Err.WriteLine("tee: " + p + ": No such file or directory"); continue; }
                string name = Fs.BaseName(p);
                var fe = dir.searchForFile(name);
                if (fe != null) { if (append) fe.data += c.Stdin; else fe.data = c.Stdin; }
                else dir.files.Add(new FileEntry(c.Stdin, name));
            }
            c.Out.Write(c.Stdin);
            return 0;
        }

        private static int Count(Ctx c, string[] a)
        {
            string pattern = null; var files = new List<string>();
            foreach (var x in a)
            {
                if (x.Length > 0 && x[0] == '-') continue;
                if (pattern == null) pattern = x; else files.Add(x);
            }
            string data; int code;
            if (!Fs.ReadInputs(c, "count", files, out data, out code)) return code;
            var lines = Fs.SplitLines(data);
            int n = 0;
            foreach (var l in lines)
            {
                if (pattern == null || l.IndexOf(pattern, StringComparison.Ordinal) >= 0) n++;
            }
            c.Out.WriteLine(n.ToString());
            return 0;
        }

        private static int Od(Ctx c, string[] a)
        {
            bool chars = Flag(a, "-c"), hex = Flag(a, "-x"), octal = Flag(a, "-o");
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "od", files, out data, out code)) return code;
            var bytes = Encoding.UTF8.GetBytes(data);
            for (int off = 0; off < bytes.Length; off += 16)
            {
                var sb = new StringBuilder();
                sb.Append(off.ToString("0000000")).Append(' ');
                for (int i = 0; i < 16; i++)
                {
                    if (off + i < bytes.Length)
                    {
                        byte b = bytes[off + i];
                        if (chars) sb.Append(b >= 32 && b < 127 ? ((char)b).ToString() : (b == 10 ? "\\n" : "."));
                        else if (hex) sb.Append(b.ToString("x2")).Append(' ');
                        else if (octal) sb.Append(Convert.ToString(b, 8).PadLeft(3, '0')).Append(' ');
                        else sb.Append(Convert.ToString(b, 8).PadLeft(3, '0')).Append(' ');
                    }
                    else sb.Append(chars ? "" : "   ");
                }
                c.Out.WriteLine(sb.ToString().TrimEnd());
            }
            c.Out.WriteLine(bytes.Length.ToString("0000000"));
            return 0;
        }

        private static int Xxd(Ctx c, string[] a)
        {
            bool plain = Flag(a, "-p");
            var files = Files(a);
            string data; int code;
            if (!Fs.ReadInputs(c, "xxd", files, out data, out code)) return code;
            var bytes = Encoding.UTF8.GetBytes(data);
            if (plain)
            {
                var sb = new StringBuilder();
                foreach (var b in bytes) sb.Append(b.ToString("x2"));
                c.Out.WriteLine(sb.ToString());
                return 0;
            }
            for (int off = 0; off < bytes.Length; off += 16)
            {
                var hexPart = new StringBuilder();
                var txt = new StringBuilder();
                for (int i = 0; i < 16; i++)
                {
                    if (off + i < bytes.Length)
                    {
                        byte b = bytes[off + i];
                        hexPart.Append(b.ToString("x2"));
                        txt.Append(b >= 32 && b < 127 ? (char)b : '.');
                    }
                    else { hexPart.Append("  "); txt.Append(' '); }
                    if (i == 7) hexPart.Append(" ");
                }
                c.Out.WriteLine(off.ToString("x8") + ": " + hexPart + "  " + txt);
            }
            return 0;
        }
    }
}
