using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Hacknet;

namespace Coreutils
{
    internal static class ExtraTextCommands
    {
        internal static void Register()
        {
            Commands.Add("tr", Tr);
            Commands.Add("fold", Fold);
            Commands.Add("expand", Expand);
            Commands.Add("unexpand", Unexpand);
            Commands.Add("fmt", Fmt);
            Commands.Add("diff", Diff);
            Commands.Add("split", Split);
            Commands.Add("shuf", Shuf);
            Commands.Add("expr", Expr);
            Commands.Add("dos2unix", Dos2Unix);
            Commands.Add("unix2dos", Unix2Dos);
            Commands.Add("sum", Sum);
        }

        private static string ReadInput(Ctx c, string[] args, out int code, out string cmdName)
        {
            code = 0;
            cmdName = "tr";
            var files = new List<string>();
            foreach (var x in args) if (x.Length > 0 && x[0] != '-') files.Add(x);
            if (files.Count == 0) return c.Stdin;
            var sb = new StringBuilder();
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null)
                {
                    c.Err.WriteLine("tr: " + f + ": No such file or directory");
                    code = 1;
                    return sb.ToString();
                }
                sb.Append(fe.data);
            }
            return sb.ToString();
        }

        // ── tr ────────────────────────────────────────────────────
        private static int Tr(Ctx c, string[] a)
        {
            string set1 = "", set2 = "";
            int start = 0;
            bool delete = false, squeeze = false, complement = false;
            for (int i = 0; i < a.Length; i++)
            {
                string arg = a[i];
                if (arg == "--") { start = i + 1; break; }
                if (arg.StartsWith("-") && arg.Length > 1 && arg[0] == '-' && arg[1] != '-')
                {
                    for (int j = 1; j < arg.Length; j++)
                    {
                        switch (arg[j])
                        {
                            case 'd': delete = true; break;
                            case 's': squeeze = true; break;
                            case 'c': complement = true; break;
                            default:
                                c.Err.WriteLine("tr: invalid option -- '" + arg[j] + "'");
                                c.Err.WriteLine("Usage: tr [SETOUT1...] [SETOUT2]");
                                return 1;
                        }
                    }
                    continue;
                }
                if (start > 0)
                {
                    if (start == i) set1 = arg;
                    else if (start == i - 1) set2 = arg;
                    else { c.Err.WriteLine("tr: too many arguments"); return 1; }
                    start++;
                }
                else if (string.IsNullOrEmpty(set1)) set1 = arg;
                else if (string.IsNullOrEmpty(set2)) set2 = arg;
                else { c.Err.WriteLine("tr: too many arguments"); return 1; }
            }

            string input;
            int code;
            string cmdName;
            input = ReadInput(c, a, out code, out cmdName);
            if (code != 0) return code;
            if (input.Length == 0) return 0;

            var cs1 = CharSet(set1, delete ? null : null);
            var cs2 = delete ? null : CharSet(set2, null);

            string result;
            if (delete)
            {
                result = DeleteChars(input, cs1, complement);
            }
            else if (cs1.Length > 0 && cs2 != null && cs2.Length > 0)
            {
                result = Translate(input, cs1, cs2);
            }
            else
            {
                c.Err.WriteLine("tr: missing SET2 when performing translation");
                return 1;
            }

            if (squeeze)
            {
                var sb = new StringBuilder(result.Length);
                char last = '\0';
                foreach (char ch in result)
                {
                    if (ch == last) continue;
                    sb.Append(ch);
                    last = ch;
                }
                result = sb.ToString();
            }

            c.Out.Write(result);
            if (!result.EndsWith("\n")) c.Out.WriteLine();
            return 0;
        }

        private static char[] CharSet(string s, string unused)
        {
            if (string.IsNullOrEmpty(s)) return new char[0];
            var list = new List<char>();
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (i + 1 < s.Length && s[i + 1] == '-')
                {
                    char end = s[i + 2 < s.Length ? i + 2 : i + 1];
                    for (char c2 = ch; c2 <= end; c2++) list.Add(c2);
                    i += 2;
                    continue;
                }
                list.Add(ch);
            }
            var distinct = list.Distinct().ToList();
            var arr = new char[distinct.Count];
            distinct.CopyTo(arr);
            return arr;
        }

        private static string DeleteChars(string input, char[] set, bool complement)
        {
            if (set.Length == 0) return input;
            var keep = new HashSet<char>(set);
            var sb = new StringBuilder(input.Length);
            foreach (char ch in input)
            {
                bool drop = keep.Contains(ch);
                if (complement) drop = !drop;
                if (!drop) sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string Translate(string input, char[] from, char[] to)
        {
            var map = new Dictionary<char, char>();
            // GNU tr：SET2 短于 SET1 时，SET1 超出的部分映射到 SET2 最后一个字符
            for (int i = 0; i < from.Length; i++)
            {
                char toCh = to.Length > 0 ? to[Math.Min(i, to.Length - 1)] : '\0';
                map[from[i]] = toCh;
            }
            var sb = new StringBuilder(input.Length);
            foreach (char ch in input)
            {
                char mapped;
                if (map.TryGetValue(ch, out mapped))
                    sb.Append(mapped == '\0' ? "" : mapped.ToString());
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        // ── fold ───────────────────────────────────────────────────
        private static int Fold(Ctx c, string[] a)
        {
            int width = 79;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-w" && i + 1 < a.Length) { if (int.TryParse(a[++i], out width)) { } else { c.Err.WriteLine("fold: invalid width"); return 1; } continue; }
                if (x.StartsWith("-w") && x.Length > 2) { int w; if (int.TryParse(x.Substring(2), out w)) { width = w; } continue; }
                if (x.StartsWith("-") && x.Length > 1) continue;
                files.Add(x);
            }
            string input;
            if (files.Count == 0) input = c.Stdin;
            else
            {
                var sb = new StringBuilder();
                foreach (var f in files)
                {
                    Folder dir;
                    var fe = Fs.ResolveFile(c.Os, f, out dir);
                    if (fe == null) { c.Err.WriteLine("fold: " + f + ": No such file or directory"); return 1; }
                    sb.Append(fe.data);
                }
                input = sb.ToString();
            }
            if (width <= 0) width = 79;
            foreach (var line in Fs.SplitLines(input))
            {
                if (line.Length <= width) { c.Out.WriteLine(line); continue; }
                int start = 0;
                while (start < line.Length)
                {
                    int end = Math.Min(start + width, line.Length);
                    if (end < line.Length)
                    {
                        int sp = line.LastIndexOf(' ', end - 1, start);
                        if (sp > start) end = sp + 1;
                    }
                    c.Out.WriteLine(line.Substring(start, end - start));
                    start = end;
                }
            }
            return 0;
        }

        // ── expand / unexpand ──────────────────────────────────────
        private static int Expand(Ctx c, string[] a)
        {
            int tab = 8;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-t" && i + 1 < a.Length) { if (int.TryParse(a[++i], out tab)) { } else { c.Err.WriteLine("expand: invalid tab stop"); return 1; } continue; }
                if (x.StartsWith("-t") && x.Length > 2) { int t; if (int.TryParse(x.Substring(2), out t)) { tab = t; } continue; }
                if (x.StartsWith("-") && x.Length > 1) continue;
                files.Add(x);
            }
            if (tab <= 0) tab = 8;
            string input;
            if (files.Count == 0) input = c.Stdin;
            else
            {
                var sb = new StringBuilder();
                foreach (var f in files)
                {
                    Folder dir;
                    var fe = Fs.ResolveFile(c.Os, f, out dir);
                    if (fe == null) { c.Err.WriteLine("expand: " + f + ": No such file or directory"); return 1; }
                    sb.Append(fe.data);
                }
                input = sb.ToString();
            }
            var sb2 = new StringBuilder(input.Length + tab);
            int col = 0;
            foreach (var ch in input)
            {
                if (ch == '\n') { sb2.Append(ch); col = 0; continue; }
                if (ch == '\t')
                {
                    int next = ((col / tab) + 1) * tab;
                    while (col < next) { sb2.Append(' '); col++; }
                    continue;
                }
                sb2.Append(ch);
                col++;
            }
            c.Out.Write(sb2.ToString());
            if (!input.EndsWith("\n") && input.Length > 0) c.Out.WriteLine();
            return 0;
        }

        private static int Unexpand(Ctx c, string[] a)
        {
            int tab = 8;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-t" && i + 1 < a.Length) { if (int.TryParse(a[++i], out tab)) { } else { c.Err.WriteLine("unexpand: invalid tab stop"); return 1; } continue; }
                if (x.StartsWith("-t") && x.Length > 2) { int t; if (int.TryParse(x.Substring(2), out t)) { tab = t; } continue; }
                if (x.StartsWith("-") && x.Length > 1) continue;
                files.Add(x);
            }
            if (tab <= 0) tab = 8;
            string input;
            if (files.Count == 0) input = c.Stdin;
            else
            {
                var sb = new StringBuilder();
                foreach (var f in files)
                {
                    Folder dir;
                    var fe = Fs.ResolveFile(c.Os, f, out dir);
                    if (fe == null) { c.Err.WriteLine("unexpand: " + f + ": No such file or directory"); return 1; }
                    sb.Append(fe.data);
                }
                input = sb.ToString();
            }
            var sb2 = new StringBuilder(input.Length);
            int col = 0;
            bool pending = false;
            foreach (var ch in input)
            {
                if (ch == '\n') { sb2.Append(ch); col = 0; pending = false; continue; }
                if (ch == ' ')
                {
                    if (pending || col % tab == 0)
                    {
                        sb2.Append('\t');
                        col += 1;
                    }
                    else
                    {
                        sb2.Append(' ');
                        col++;
                    }
                    pending = true;
                    continue;
                }
                sb2.Append(ch);
                col++;
                pending = false;
            }
            c.Out.Write(sb2.ToString());
            if (!input.EndsWith("\n") && input.Length > 0) c.Out.WriteLine();
            return 0;
        }

        // ── fmt ────────────────────────────────────────────────────
        private static int Fmt(Ctx c, string[] a)
        {
            int width = 79;
            bool wrap = true;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-w" && i + 1 < a.Length) { if (int.TryParse(a[++i], out width)) { } else { c.Err.WriteLine("fmt: invalid width"); return 1; } continue; }
                if (x.StartsWith("-w") && x.Length > 2) { int w; if (int.TryParse(x.Substring(2), out w)) { width = w; } continue; }
                if (x == "-c" || x == "--crlf") wrap = false;
                if (x.StartsWith("-") && x.Length > 1) continue;
                files.Add(x);
            }
            string input;
            if (files.Count == 0) input = c.Stdin;
            else
            {
                var sbInput = new StringBuilder();
                foreach (var f in files)
                {
                    Folder dir;
                    var fe = Fs.ResolveFile(c.Os, f, out dir);
                    if (fe == null) { c.Err.WriteLine("fmt: " + f + ": No such file or directory"); return 1; }
                    sbInput.Append(fe.data);
                }
                input = sbInput.ToString();
            }
            var words = input.Split(new[] { ' ', '\t', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return 0;
            var sbFmt = new StringBuilder();
            int col = 0;
            bool hasSpace = false;
            foreach (var word in words)
            {
                int wlen = word.Length;
                if (col == 0)
                {
                    sbFmt.Append(word);
                    col = wlen;
                    hasSpace = false;
                }
                else if (wrap && col + 1 + wlen > width)
                {
                    sbFmt.Append('\n');
                    sbFmt.Append(word);
                    col = wlen;
                    hasSpace = false;
                }
                else
                {
                    sbFmt.Append(' ');
                    sbFmt.Append(word);
                    col += 1 + wlen;
                }
            }
            if (wrap)
            {
                var sb2 = new StringBuilder();
                int cur = 0;
                foreach (var word in words)
                {
                    int wlen = word.Length;
                    if (cur == 0) { sb2.Append(word); cur = wlen; }
                    else if (cur + 1 + wlen > width) { sb2.Append('\n'); sb2.Append(word); cur = wlen; }
                    else { sb2.Append(' '); sb2.Append(word); cur += 1 + wlen; }
                }
                c.Out.Write(sb2.ToString());
            }
            else
            {
                c.Out.Write(sbFmt.ToString());
            }
            c.Out.WriteLine();
            return 0;
        }

        // ── diff ────────────────────────────────────────────────────
        private static int Diff(Ctx c, string[] a)
        {
            bool unified = false, ctx = false, quiet = false, recursive = false, ignoreCase = false;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-u") { unified = true; continue; }
                if (x == "-c") { ctx = true; continue; }
                if (x == "-q") { quiet = true; continue; }
                if (x == "-r") { recursive = true; continue; }
                if (x == "-i") { ignoreCase = true; continue; }
                if (x == "-b") continue;
                if (x.StartsWith("-") && x.Length > 1) continue;
                files.Add(x);
            }
            if (files.Count != 2)
            {
                c.Err.WriteLine("Usage: diff [-u | -c | -q | -r | -i] FILE1 FILE2");
                return 2;
            }
            Folder d1, d2;
            var f1 = Fs.ResolveFile(c.Os, files[0], out d1);
            var f2 = Fs.ResolveFile(c.Os, files[1], out d2);
            if (f1 == null) { c.Err.WriteLine("diff: " + files[0] + ": No such file or directory"); return 2; }
            if (f2 == null) { c.Err.WriteLine("diff: " + files[1] + ": No such file or directory"); return 2; }

            string s1 = f1.data, s2 = f2.data;
            var l1 = Fs.SplitLines(s1);
            var l2 = Fs.SplitLines(s2);

            int code = 0;
            if (l1.Length == l2.Length)
            {
                for (int i = 0; i < l1.Length; i++)
                {
                    string a1 = l1[i], a2 = l2[i];
                    if (ignoreCase) { if (string.Equals(a1, a2, StringComparison.OrdinalIgnoreCase)) continue; }
                    else if (a1 == a2) continue;
                    if (quiet) { c.Out.WriteLine("Files " + files[0] + " and " + files[1] + " differ"); return 1; }
                    if (unified)
                    {
                        c.Out.WriteLine("--- " + files[0]);
                        c.Out.WriteLine("+++ " + files[1]);
                        int start = Math.Max(0, i - 3), end = Math.Min(l1.Length - 1, i + 3);
                        for (int j = start; j <= end; j++)
                        {
                            if (j >= l2.Length) { c.Out.WriteLine("+"); continue; }
                            string b1 = l1[j], b2 = j < l2.Length ? l2[j] : "";
                            bool same = ignoreCase ? string.Equals(b1, b2, StringComparison.OrdinalIgnoreCase) : b1 == b2;
                            if (same) c.Out.WriteLine(" " + b1);
                            else { if (j < l2.Length) c.Out.WriteLine("-" + b1); else c.Out.WriteLine("-" + b1); if (j < l2.Length) c.Out.WriteLine("+" + b2); }
                        }
                    }
                    else
                    {
                        c.Out.WriteLine((i + 1) + "c" + (i + 1));
                        c.Out.WriteLine("< " + l1[i]);
                        if (i < l2.Length) c.Out.WriteLine("> " + l2[i]);
                    }
                    code = 1;
                    break;
                }
            }
            else if (l1.Length < l2.Length)
            {
                if (quiet) { c.Out.WriteLine("Files " + files[0] + " and " + files[1] + " differ"); return 1; }
                int n = l1.Length;
                for (int i = 0; i < n; i++)
                {
                    if (i < l1.Length && i < l2.Length && (ignoreCase ? string.Equals(l1[i], l2[i], StringComparison.OrdinalIgnoreCase) : l1[i] == l2[i])) continue;
                    if (unified) { c.Out.WriteLine("-" + l1[i]); c.Out.WriteLine("+"); }
                    else { c.Out.WriteLine((i + 1) + "d" + (i + 1)); c.Out.WriteLine("< " + l1[i]); }
                    code = 1;
                }
                if (n < l2.Length)
                {
                    if (unified) c.Out.WriteLine("+" + l2[n]);
                    else c.Out.WriteLine((n + 1) + "," + l2.Length + "a" + (n + 1));
                    for (int i = n; i < l2.Length; i++)
                    {
                        if (unified) c.Out.WriteLine("+" + l2[i]);
                        else c.Out.WriteLine("> " + l2[i]);
                    }
                    code = 1;
                }
            }
            else
            {
                if (quiet) { c.Out.WriteLine("Files " + files[0] + " and " + files[1] + " differ"); return 1; }
                int n = l2.Length;
                for (int i = 0; i < n; i++)
                {
                    if (i < l1.Length && i < l2.Length && (ignoreCase ? string.Equals(l1[i], l2[i], StringComparison.OrdinalIgnoreCase) : l1[i] == l2[i])) continue;
                    if (unified) c.Out.WriteLine("+" + l2[i]);
                    else c.Out.WriteLine((i + 1) + "a" + (i + 1) + "a" + (i + 1));
                    code = 1;
                }
            }
            return code;
        }

        // ── split ───────────────────────────────────────────────────
        private static int Split(Ctx c, string[] a)
        {
            int lines = 1000;
            string prefix = "x";
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-l" && i + 1 < a.Length) { if (int.TryParse(a[++i], out lines)) { } else { c.Err.WriteLine("split: invalid line count"); return 1; } continue; }
                if (x.StartsWith("-l") && x.Length > 2) { int n; if (int.TryParse(x.Substring(2), out n)) { lines = n; } continue; }
                if (x == "-d") continue;
                if (x.StartsWith("-") && x.Length > 1) continue;
                // GNU split: split [INPUT [PREFIX]] — 第一个参数是输入文件，第二个是前缀
                if (files.Count == 0) { files.Add(x); }
                else if (prefix == "x") { prefix = x; }
                else files.Add(x);
            }
            if (lines <= 0) lines = 1;
            string input;
            if (files.Count == 0) input = c.Stdin;
            else
            {
                var sb2 = new StringBuilder();
                foreach (var f in files)
                {
                    Folder dir;
                    var fe = Fs.ResolveFile(c.Os, f, out dir);
                    if (fe == null) { c.Err.WriteLine("split: " + f + ": No such file or directory"); return 1; }
                    sb2.Append(fe.data);
                }
                input = sb2.ToString();
            }
            var lines2 = Fs.SplitLines(input);
            int chunk = 0;
            for (int i = 0; i < lines2.Length; i += lines)
            {
                var sb3 = new StringBuilder();
                for (int j = i; j < Math.Min(i + lines, lines2.Length); j++)
                    sb3.Append(lines2[j]).Append('\n');
                string name = prefix + chunk.ToString("d2");
                var dir = Fs.ResolveDir(c.Os, "");
                if (dir != null)
                {
                    dir.files.Add(new FileEntry(sb3.ToString(), name));
                }
                c.Out.WriteLine(name);
                chunk++;
            }
            return 0;
        }

        // ── shuf ────────────────────────────────────────────────────
        private static int Shuf(Ctx c, string[] a)
        {
            int n = -1;
            var files = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-n" && i + 1 < a.Length) { if (int.TryParse(a[++i], out n)) { } else { c.Err.WriteLine("shuf: invalid count"); return 1; } continue; }
                if (x.StartsWith("-n") && x.Length > 2) { int v; if (int.TryParse(x.Substring(2), out v)) { n = v; } continue; }
                if (x.StartsWith("-") && x.Length > 1) continue;
                files.Add(x);
            }
            string input;
            if (files.Count == 0) input = c.Stdin;
            else
            {
                var sb = new StringBuilder();
                foreach (var f in files)
                {
                    Folder dir;
                    var fe = Fs.ResolveFile(c.Os, f, out dir);
                    if (fe == null) { c.Err.WriteLine("shuf: " + f + ": No such file or directory"); return 1; }
                    sb.Append(fe.data);
                }
                input = sb.ToString();
            }
            var lines = Fs.SplitLines(input).ToList();
            var rnd = new Random();
            for (int i = lines.Count - 1; i > 0; i--)
            {
                int j = rnd.Next(i + 1);
                var tmp = lines[i];
                lines[i] = lines[j];
                lines[j] = tmp;
            }
            if (n >= 0 && lines.Count > n) lines = lines.Take(n).ToList();
            foreach (var line in lines) c.Out.WriteLine(line);
            return 0;
        }

        // ── expr ────────────────────────────────────────────────────
        private static int Expr(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: expr EXPRESSION");
                return 1;
            }
            string expr = string.Join(" ", a);
            int code = ExprEval.Eval(expr.Trim());
            c.Out.WriteLine(code);
            return code == 0 ? 1 : 0;
        }

        private sealed class ExprEval
        {
            public static int Eval(string s)
            {
                int p = 0;
                int v = ParseTerm(s, ref p);
                while (p < s.Length)
                {
                    char ch = s[p];
                    if (ch == '+') { p++; v += ParseTerm(s, ref p); }
                    else if (ch == '-') { p++; v -= ParseTerm(s, ref p); }
                    else if (ch == '*') { p++; v *= ParseTerm(s, ref p); }
                    else if (ch == '/') { int d = ParseTerm(s, ref p); if (d != 0) v /= d; }
                    else if (ch == '%') { int d = ParseTerm(s, ref p); if (d != 0) v %= d; }
                    else if (ch == '=' && p + 1 < s.Length && s[p + 1] == '=') { p += 2; int r = ParseTerm(s, ref p); v = v == r ? 1 : 0; }
                    else if (ch == '<' || ch == '>')
                    {
                        bool notEq = false;
                        if (p + 1 < s.Length && s[p + 1] == '=') { notEq = true; p++; }
                        p++;
                        int r = ParseTerm(s, ref p);
                        bool result;
                        if (ch == '<') result = notEq ? v > r : v < r;
                        else result = notEq ? v < r : v > r;
                        v = result ? 1 : 0;
                    }
                    else break;
                }
                return v;
            }

            private static int ParseTerm(string s, ref int p)
            {
                while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
                if (p < s.Length && s[p] == '(')
                {
                    p++;
                    int vv = Eval(s.Substring(p));
                    return vv;
                }
                int start = p;
                while (p < s.Length && char.IsDigit(s[p])) p++;
                if (p == start)
                {
                    string str = s.Substring(start);
                    int vv2;
                    if (int.TryParse(str, out vv2)) return vv2;
                    return 0;
                }
                string numStr = s.Substring(start, p - start);
                int vv3;
                if (int.TryParse(numStr, out vv3)) return vv3;
                return 0;
            }
        }

        // ── dos2unix / unix2dos / sum ──────────────────────────────
        private static int Dos2Unix(Ctx c, string[] a)
        {
            var files = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (files.Count == 0)
            {
                string input = c.Stdin.Replace("\r\n", "\n");
                c.Out.Write(input);
                if (input.Length > 0 && !input.EndsWith("\n")) c.Out.WriteLine();
                return 0;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null) { c.Err.WriteLine("dos2unix: " + f + ": No such file or directory"); code = 1; continue; }
                fe.data = fe.data.Replace("\r\n", "\n").Replace("\r", "\n");
            }
            return code;
        }

        private static int Unix2Dos(Ctx c, string[] a)
        {
            var files = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (files.Count == 0)
            {
                string input = c.Stdin.Replace("\n", "\r\n");
                c.Out.Write(input);
                if (input.Length > 0 && !input.EndsWith("\n")) c.Out.WriteLine();
                return 0;
            }
            int code = 0;
            foreach (var f in files)
            {
                Folder dir;
                var fe = Fs.ResolveFile(c.Os, f, out dir);
                if (fe == null) { c.Err.WriteLine("unix2dos: " + f + ": No such file or directory"); code = 1; continue; }
                fe.data = fe.data.Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
            return code;
        }

        private static int Sum(Ctx c, string[] a)
        {
            var files = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (files.Count == 0) files.Add(null);
            int code = 0;
            foreach (var f in files)
            {
                string data;
                if (f == null)
                {
                    data = c.Stdin;
                }
                else
                {
                    Folder dir;
                    var fe = Fs.ResolveFile(c.Os, f, out dir);
                    if (fe == null) { c.Err.WriteLine("sum: " + f + ": No such file or directory"); code = 1; continue; }
                    data = fe.data;
                }
                int checksum = 0;
                foreach (byte b in Encoding.UTF8.GetBytes(data))
                {
                    checksum = (checksum >> 1) | ((checksum & 1) << 15);
                    checksum ^= b;
                }
                c.Out.WriteLine(checksum.ToString("X") + "  " + (f ?? "standard input"));
            }
            return code;
        }
    }
}
