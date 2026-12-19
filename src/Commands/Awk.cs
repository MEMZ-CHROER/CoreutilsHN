using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    // ── 极简 awk 表达式求值器 ──────────────────────────────────────
    internal sealed class AwkEval
    {
        internal string[] F = new string[0];
        internal Dictionary<string, double> V = new Dictionary<string, double>();
        internal int NR = 0, FNR = 0;
        internal double NF = 0;

        internal static double Num(object v)
        {
            if (v == null) return 0;
            if (v is double d) return d;
            string s = v.ToString();
            double dd;
            if (double.TryParse(s, out dd)) return dd;
            if (s.Length > 0 && (char.IsDigit(s[0]) || s[0] == '-'))
            {
                int j = 1;
                while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '.')) j++;
                if (double.TryParse(s.Substring(0, j), out dd)) return dd;
            }
            return 0;
        }

        internal static string Str(object v) { return v == null ? "" : v.ToString(); }

        internal static bool Truthy(object v)
        {
            if (v == null) return false;
            if (v is double d) return d != 0;
            string s = v.ToString();
            return s.Length > 0 && s != "0";
        }

        internal static string FormatNum(double d)
        {
            if (d == Math.Floor(d) && Math.Abs(d) < 1e15)
                return ((long)d).ToString();
            return d.ToString();
        }

        public object Eval(string expr)
        {
            int p = 0;
            return ParseExpr(expr, ref p);
        }

        private object ParseExpr(string s, ref int p)
        {
            object r = ParseTernary(s, ref p);
            SkipWs(s, ref p);
            return r;
        }

        private object ParseTernary(string s, ref int p)
        {
            object c = ParseOr(s, ref p);
            SkipWs(s, ref p);
            if (p < s.Length && s[p] == '?')
            {
                p++;
                object a = ParseTernary(s, ref p);
                SkipWs(s, ref p);
                if (p < s.Length && s[p] == ':')
                {
                    p++;
                    object b = ParseTernary(s, ref p);
                    return Truthy(c) ? a : b;
                }
            }
            return c;
        }

        private object ParseOr(string s, ref int p)
        {
            object l = ParseAnd(s, ref p);
            while (true)
            {
                SkipWs(s, ref p);
                if (StartsWith(s, p, "||"))
                {
                    p += 2;
                    object r = ParseAnd(s, ref p);
                    l = Truthy(l) || Truthy(r) ? 1.0 : 0.0;
                }
                else return l;
            }
        }

        private object ParseAnd(string s, ref int p)
        {
            object l = ParseCmp(s, ref p);
            while (true)
            {
                SkipWs(s, ref p);
                if (StartsWith(s, p, "&&"))
                {
                    p += 2;
                    object r = ParseCmp(s, ref p);
                    l = Truthy(l) && Truthy(r) ? 1.0 : 0.0;
                }
                else return l;
            }
        }

        private object ParseCmp(string s, ref int p)
        {
            object l = ParseAdd(s, ref p);
            while (true)
            {
                SkipWs(s, ref p);
                string op = null;
                if (StartsWith(s, p, "==")) op = "==";
                else if (StartsWith(s, p, "!=")) op = "!=";
                else if (p + 1 < s.Length && s[p] == '<' && s[p + 1] == '=') op = "<=";
                else if (p + 1 < s.Length && s[p] == '>' && s[p + 1] == '=') op = ">=";
                else if (p < s.Length && s[p] == '<') op = "<";
                else if (p < s.Length && s[p] == '>') op = ">";
                if (op != null)
                {
                    p += op.Length;
                    object r = ParseAdd(s, ref p);
                    l = Compare(l, r, op);
                }
                else return l;
            }
        }

        private object ParseAdd(string s, ref int p)
        {
            object l = ParseMul(s, ref p);
            while (true)
            {
                SkipWs(s, ref p);
                if (p < s.Length && s[p] == '+')
                {
                    p++;
                    object r = ParseMul(s, ref p);
                    l = l is string ? Str(l) + Str(r) : Num(l) + Num(r);
                }
                else if (p < s.Length && s[p] == '-' && p > 0 && char.IsWhiteSpace(s[p - 1]))
                {
                    p++;
                    object r = ParseMul(s, ref p);
                    l = Num(l) - Num(r);
                }
                else return l;
            }
        }

        private object ParseMul(string s, ref int p)
        {
            object l = ParseUnary(s, ref p);
            while (true)
            {
                SkipWs(s, ref p);
                if (p < s.Length && s[p] == '*')
                {
                    p++;
                    object r = ParseUnary(s, ref p);
                    l = Num(l) * Num(r);
                }
                else if (p < s.Length && s[p] == '/')
                {
                    p++;
                    object r = ParseUnary(s, ref p);
                    double d = Num(r);
                    l = d != 0 ? Num(l) / d : 0.0;
                }
                else if (p < s.Length && s[p] == '%')
                {
                    p++;
                    object r = ParseUnary(s, ref p);
                    double d = Num(r);
                    l = d != 0 ? Num(l) % d : 0.0;
                }
                else return l;
            }
        }

        private object ParseUnary(string s, ref int p)
        {
            SkipWs(s, ref p);
            if (p < s.Length && s[p] == '-') { p++; return -Num(ParseUnary(s, ref p)); }
            if (p < s.Length && s[p] == '+') { p++; return ParseUnary(s, ref p); }
            if (p < s.Length && s[p] == '!') { p++; return Truthy(ParseUnary(s, ref p)) ? 0.0 : 1.0; }
            object v = ParsePostfix(s, ref p);
            return v;
        }

        private object ParsePostfix(string s, ref int p)
        {
            object v = ParsePrimary(s, ref p);
            SkipWs(s, ref p);
            if (p < s.Length && s[p] == '^')
            {
                p++;
                object r = ParseUnary(s, ref p);
                return Math.Pow(Num(v), Num(r));
            }
            return v;
        }

        private object ParsePrimary(string s, ref int p)
        {
            SkipWs(s, ref p);
            if (p >= s.Length) return 0.0;
            char c = s[p];
            if (c == '(')
            {
                p++;
                object v = ParseExpr(s, ref p);
                SkipWs(s, ref p);
                if (p < s.Length && s[p] == ')') p++;
                return v;
            }
            if (c == '$')
            {
                p++;
                int start = p;
                while (p < s.Length && char.IsDigit(s[p])) p++;
                if (start >= p) return 0.0;
                int idx = int.Parse(s.Substring(start, p - start));
                if (idx == 0) return F.Length > 0 ? F[0] : "";
                return idx >= 1 && idx <= F.Length ? F[idx - 1] : "";
            }
            if (char.IsDigit(c))
            {
                int start = p;
                while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
                double d;
                if (double.TryParse(s.Substring(start, p - start), out d)) return d;
                return 0.0;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int start = p;
                while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] == '_')) p++;
                string id = s.Substring(start, p - start);
                SkipWs(s, ref p);
                if (p < s.Length && s[p] == '(')
                    return CallFunc(id, s, ref p);
                switch (id)
                {
                    case "NR": return NR;
                    case "FNR": return FNR;
                    case "NF": return NF;
                }
                double val;
                if (V.TryGetValue(id, out val)) return val;
                return 0.0;
            }
            if (c == '"' || c == '\'')
            {
                char q = c;
                p++;
                int start = p;
                while (p < s.Length && s[p] != q) p++;
                string str = s.Substring(start, p - start);
                if (p < s.Length) p++;
                return str;
            }
            p++;
            return "";
        }

        private object CallFunc(string name, string s, ref int p)
        {
            p++; // '('
            var args = new List<string>();
            int depth = 1;
            int argStart = p;
            while (p < s.Length && depth > 0)
            {
                if (s[p] == '(') depth++;
                else if (s[p] == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        if (p > argStart || args.Count > 0)
                            args.Add(s.Substring(argStart, p - argStart).Trim());
                        p++;
                        break;
                    }
                }
                else if (s[p] == ',' && depth == 1)
                {
                    args.Add(s.Substring(argStart, p - argStart).Trim());
                    argStart = p + 1;
                }
                p++;
            }
            var arr = new object[args.Count];
            for (int i = 0; i < args.Count; i++)
                arr[i] = Eval(args[i]);
            return Func(name, arr);
        }

        private object Func(string name, object[] a)
        {
            if (a.Length == 0)
            {
                switch (name)
                {
                    case "length":
                    case "toupper":
                    case "tolower":
                    case "ucfirst":
                    case "lcfirst":
                        return "";
                    default:
                        return 0.0;
                }
            }
            switch (name)
            {
                case "abs": return Math.Abs(AwkEval.Num(a[0]));
                case "sqrt": return Math.Sqrt(AwkEval.Num(a[0]));
                case "log": return Math.Log(AwkEval.Num(a[0]));
                case "exp": return Math.Exp(AwkEval.Num(a[0]));
                case "int": return Math.Floor(AwkEval.Num(a[0]));
                case "length":
                    return a[0] is string ? ((string)a[0]).Length : 0.0;
                case "toupper":
                    return AwkEval.Str(a[0]).ToUpperInvariant();
                case "tolower":
                    return AwkEval.Str(a[0]).ToLowerInvariant();
                case "ucfirst":
                {
                    string s = AwkEval.Str(a[0]);
                    return s.Length == 0 ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);
                }
                case "lcfirst":
                {
                    string s = AwkEval.Str(a[0]);
                    return s.Length == 0 ? "" : char.ToLowerInvariant(s[0]) + s.Substring(1);
                }
                case "index":
                {
                    string hay = a.Length > 0 ? AwkEval.Str(a[0]) : "";
                    string needle = a.Length > 1 ? AwkEval.Str(a[1]) : "";
                    if (needle.Length == 0) return 0.0;
                    int idx = hay.IndexOf(needle, StringComparison.Ordinal);
                    return idx >= 0 ? (double)(idx + 1) : 0.0;
                }
                case "substr":
                {
                    string hay = a.Length > 0 ? AwkEval.Str(a[0]) : "";
                    int start = a.Length > 1 ? (int)AwkEval.Num(a[1]) : 1;
                    int len = a.Length > 2 ? (int)AwkEval.Num(a[2]) : int.MaxValue;
                    if (start < 1) start = 1;
                    if (start > hay.Length) return "";
                    len = Math.Min(len, hay.Length - start + 1);
                    return hay.Substring(start - 1, len);
                }
                case "split":
                {
                    string s = a.Length > 0 ? AwkEval.Str(a[0]) : "";
                    string sep = a.Length > 1 ? AwkEval.Str(a[1]) : "";
                    string[] parts;
                    if (sep.Length == 0 || sep == " ")
                        parts = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    else
                        parts = s.Split(new[] { sep }, StringSplitOptions.None);
                    for (int i = 0; i < parts.Length; i++)
                        V["__arr_" + i] = i;
                    return (double)parts.Length;
                }
                case "sub":
                case "gsub":
                {
                    string s = a.Length > 0 ? AwkEval.Str(a[0]) : "";
                    string pat = a.Length > 1 ? AwkEval.Str(a[1]) : "";
                    string rep = a.Length > 2 ? AwkEval.Str(a[2]) : "";
                    if (pat.Length == 0) return 0.0;
                    int count = 0;
                    int from = 0;
                    while (from <= s.Length - pat.Length)
                    {
                        int idx = s.IndexOf(pat, from, StringComparison.Ordinal);
                        if (idx < 0) break;
                        s = s.Substring(0, idx) + rep + s.Substring(idx + pat.Length);
                        count++;
                        if (name == "sub") break;
                        from = idx + rep.Length;
                    }
                    V["$0__"] = AwkEval.Num(s.Length > 0 ? s : 0);
                    return (double)count;
                }
                case "sprintf":
                    return Sprintf(a);
                case "system":
                    return 0.0;
                default:
                    return 0.0;
            }
        }

        private static string Sprintf(object[] a)
        {
            string fmt = a.Length > 0 ? Str(a[0]) : "";
            var sb = new StringBuilder();
            int ai = 1;
            for (int i = 0; i < fmt.Length; i++)
            {
                if (fmt[i] == '%' && i + 1 < fmt.Length)
                {
                    char f = fmt[i + 1];
                    i++;
                    if (ai < a.Length)
                    {
                        string val = Str(a[ai++]);
                        switch (f)
                        {
                            case 'd':
                            case 'i':
                                long l;
                                sb.Append(long.TryParse(val, out l) ? l : 0);
                                break;
                            case 's': sb.Append(val); break;
                            case 'f':
                                double dd;
                                sb.Append(double.TryParse(val, out dd) ? dd.ToString("F2") : "0.00");
                                break;
                            case 'c': sb.Append(val.Length > 0 ? val[0].ToString() : ""); break;
                            case '%': sb.Append("%"); break;
                            default: sb.Append(f).Append(val); break;
                        }
                    }
                }
                else sb.Append(fmt[i]);
            }
            return sb.ToString();
        }

        private static double Num(object[] a, int i)
        {
            return i < a.Length ? Num(a[i]) : 0;
        }

        private static string Str(object[] a, int i)
        {
            return i < a.Length ? Str(a[i]) : "";
        }

        private object Compare(object l, object r, string op)
        {
            if (l is string ls && r is string rs)
            {
                int cmp = string.CompareOrdinal(ls, rs);
                switch (op)
                {
                    case "==": return cmp == 0 ? 1.0 : 0.0;
                    case "!=": return cmp != 0 ? 1.0 : 0.0;
                    case "<": return cmp < 0 ? 1.0 : 0.0;
                    case "<=": return cmp <= 0 ? 1.0 : 0.0;
                    case ">": return cmp > 0 ? 1.0 : 0.0;
                    case ">=": return cmp >= 0 ? 1.0 : 0.0;
                }
            }
            double ld = Num(l), rd = Num(r);
            switch (op)
            {
                case "==": return Math.Abs(ld - rd) < 1e-9 ? 1.0 : 0.0;
                case "!=": return Math.Abs(ld - rd) >= 1e-9 ? 1.0 : 0.0;
                case "<": return ld < rd ? 1.0 : 0.0;
                case "<=": return ld <= rd ? 1.0 : 0.0;
                case ">": return ld > rd ? 1.0 : 0.0;
                case ">=": return ld >= rd ? 1.0 : 0.0;
            }
            return 0.0;
        }

        private static void SkipWs(string s, ref int p)
        {
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
        }

        private static bool StartsWith(string s, int p, string w)
        {
            return s.Length - p >= w.Length && s.Substring(p, w.Length) == w;
        }
    }

    // ── awk 命令 ──────────────────────────────────────────────────
    internal static class AwkCommands
    {
        internal sealed class Rule
        {
            internal string Pattern;
            internal string[] Actions;
            internal bool IsEnd;
        }

        internal static void Register()
        {
            Commands.Add("awk", Awk);
        }

        private static int Awk(Ctx c, string[] args)
        {
            string sep = " ";
            var preVars = new Dictionary<string, double>();
            int i = 0;
            while (i < args.Length)
            {
                string a = args[i];
                if (a == "-F" && i + 1 < args.Length)
                {
                    sep = args[i + 1];
                    i += 2;
                    continue;
                }
                if (a.StartsWith("-F="))
                {
                    sep = a.Substring(3);
                    i++;
                    continue;
                }
                if (a == "-v" && i + 2 < args.Length)
                {
                    string kv = args[i + 1];
                    int eq = kv.IndexOf('=');
                    if (eq > 0)
                    {
                        string nm = kv.Substring(0, eq);
                        double val;
                        if (double.TryParse(kv.Substring(eq + 1), out val)) preVars[nm] = val;
                    }
                    i += 2;
                    continue;
                }
                if (a == "-f")
                {
                    // 脚本文件
                    i++;
                    break;
                }
                break;
            }
            if (i >= args.Length || i >= args.Length)
            {
                c.Err.WriteLine("awk: missing program");
                return 1;
            }
            string program = args[i++];
            var files = new List<string>();
            for (; i < args.Length; i++) files.Add(args[i]);

            string input;
            if (files.Count == 0)
            {
                input = c.Stdin;
            }
            else
            {
                var sb = new StringBuilder();
                foreach (var f in files)
                {
                    Folder dir;
                    var fe = Fs.ResolveFile(c.Os, f, out dir);
                    if (fe == null)
                    {
                        c.Err.WriteLine("awk: " + f + ": No such file or directory");
                        return 1;
                    }
                    sb.Append(fe.data);
                    if (!fe.data.EndsWith("\n")) sb.Append('\n');
                }
                input = sb.ToString();
            }

            var rules = ParseRules(program);
            var eval = new AwkEval();
            foreach (var kv in preVars) eval.V[kv.Key] = kv.Value;

            string[] lines = Fs.SplitLines(input);
            bool exitNow = false;
            for (int li = 0; li < lines.Length; li++)
            {
                eval.NR++;
                eval.FNR++;
                eval.F = SplitLine(lines[li], sep);
                eval.NF = eval.F.Length;

                foreach (var rule in rules)
                {
                    if (rule.IsEnd) continue;
                    bool run;
                    if (rule.Pattern == null || rule.Pattern.Length == 0)
                    {
                        run = true;
                    }
                    else
                    {
                        object pr = EvalInContext(rule.Pattern, eval);
                        run = AwkEval.Truthy(pr);
                    }
                    if (!run) continue;

                    bool next = false;
                    foreach (var stmtRaw in rule.Actions)
                    {
                        string stmt = stmtRaw.Trim();
                        if (stmt.Length == 0) continue;
                        if (stmt == "next") { next = true; break; }
                        if (stmt == "exit") { exitNow = true; break; }

                        if (stmt.StartsWith("print ") || stmt == "print")
                        {
                            string rest = stmt == "print" ? "" : stmt.Substring(5);
                            if (rest.Length == 0) rest = "$0";
                            string outStr;
                            if (rest == "$0")
                            {
                                outStr = string.Join("\t", eval.F);
                            }
                            else
                            {
                                var parts = SplitTopLevel(rest, ',');
                                var strs = new List<string>();
                                foreach (var p2 in parts)
                                {
                                    object v = EvalInContext(p2.Trim(), eval);
                                    strs.Add(v is double ? AwkEval.FormatNum((double)v) : AwkEval.Str(v));
                                }
                                outStr = string.Join("\t", strs.ToArray());
                            }
                            c.Out.WriteLine(outStr);
                        }
                        else if (stmt.StartsWith("printf "))
                        {
                            var parts = SplitTopLevel(stmt.Substring(6), ',');
                            if (parts.Length > 0)
                            {
                                string fmt = Unquote(parts[0]);
                                var fa = new object[parts.Length - 1];
                                for (int j = 0; j < fa.Length; j++)
                                    fa[j] = EvalInContext(parts[j + 1], eval);
                                c.Out.WriteLine(Sprintf(fmt, fa));
                            }
                        }
                        else
                        {
                            int eq = FindTopLevel(stmt, '=');
                            if (eq > 0)
                            {
                                string lhs = stmt.Substring(0, eq).Trim();
                                string rhs = stmt.Substring(eq + 1).Trim();
                                object rv = EvalInContext(rhs, eval);
                                string valStr = rv is double ? AwkEval.FormatNum((double)rv) : AwkEval.Str(rv);
                                if (lhs.StartsWith("$") && lhs.Length > 1 && char.IsDigit(lhs[1]))
                                {
                                    int idx = int.Parse(lhs.Substring(1));
                                    if (idx >= 1 && idx <= eval.F.Length)
                                        eval.F[idx - 1] = valStr;
                                }
                                else if (lhs.Length > 0 && (char.IsLetter(lhs[0]) || lhs[0] == '_'))
                                {
                                    eval.V[lhs] = AwkEval.Num(rv);
                                }
                            }
                        }
                    }
                    if (next || exitNow) break;
                }
                if (exitNow) break;
            }

            // END
            foreach (var rule in rules)
            {
                if (!rule.IsEnd) continue;
                foreach (var stmtRaw in rule.Actions)
                {
                    string stmt = stmtRaw.Trim();
                    if (stmt.Length == 0) continue;
                    if (stmt == "exit") return 0;
                    if (stmt.StartsWith("print ") || stmt == "print")
                    {
                        string rest = stmt == "print" ? "" : stmt.Substring(5);
                        if (rest.Length == 0) rest = "$0";
                        string outStr;
                        if (rest == "$0")
                            outStr = string.Join("\t", eval.F);
                        else
                        {
                            var parts = SplitTopLevel(rest, ',');
                            var strs = new List<string>();
                            foreach (var p2 in parts)
                            {
                                object v = EvalInContext(p2.Trim(), eval);
                                strs.Add(v is double ? AwkEval.FormatNum((double)v) : AwkEval.Str(v));
                            }
                            outStr = string.Join("\t", strs.ToArray());
                        }
                        c.Out.WriteLine(outStr);
                    }
                }
            }
            return 0;
        }

        private static object EvalInContext(string expr, AwkEval eval)
        {
            return eval.Eval(expr);
        }

        private static string Sprintf(string fmt, object[] args)
        {
            var sb = new StringBuilder();
            int ai = 0;
            for (int i = 0; i < fmt.Length; i++)
            {
                if (fmt[i] == '%' && i + 1 < fmt.Length)
                {
                    char f = fmt[i + 1];
                    i++;
                    if (ai < args.Length)
                    {
                        string val = AwkEval.Str(args[ai++]);
                        switch (f)
                        {
                            case 'd':
                            case 'i':
                                long l;
                                sb.Append(long.TryParse(val, out l) ? l : 0);
                                break;
                            case 's': sb.Append(val); break;
                            case 'f':
                                double dd;
                                sb.Append(double.TryParse(val, out dd) ? dd.ToString("F2") : "0.00");
                                break;
                            case 'c': sb.Append(val.Length > 0 ? val[0].ToString() : ""); break;
                            case '%': sb.Append("%"); break;
                            default: sb.Append(f).Append(val); break;
                        }
                    }
                    else if (f != '%') sb.Append(f);
                    else sb.Append("%");
                }
                else sb.Append(fmt[i]);
            }
            return sb.ToString();
        }

        private static Rule[] ParseRules(string program)
        {
            var list = new List<Rule>();
            int i = 0;
            while (i < program.Length)
            {
                int brace = program.IndexOf('{', i);
                if (brace < 0) break;
                string pattern = program.Substring(i, brace - i).Trim();
                int depth = 1;
                int j = brace + 1;
                while (j < program.Length && depth > 0)
                {
                    if (program[j] == '{') depth++;
                    else if (program[j] == '}') depth--;
                    j++;
                }
                if (depth > 0) break;
                string body = program.Substring(brace + 1, j - brace - 2);
                var actions = SplitAction(body);
                if (pattern == "END")
                {
                    list.Add(new Rule { IsEnd = true, Actions = actions });
                }
                else
                {
                    list.Add(new Rule { IsEnd = false, Pattern = pattern.Length > 0 ? pattern : null, Actions = actions });
                }
                i = j;
            }
            return list.ToArray();
        }

        private static string[] SplitAction(string body)
        {
            var list = new List<string>();
            int depth = 0;
            int start = 0;
            for (int i = 0; i < body.Length; i++)
            {
                char c2 = body[i];
                if (c2 == '(') depth++;
                else if (c2 == ')') depth--;
                else if (c2 == ';' && depth == 0)
                {
                    list.Add(body.Substring(start, i - start));
                    start = i + 1;
                }
            }
            list.Add(body.Substring(start));
            var result = new List<string>();
            foreach (var s2 in list)
                if (s2.Trim().Length > 0) result.Add(s2);
            return result.ToArray();
        }

        private static string[] SplitLine(string line, string sep)
        {
            if (string.IsNullOrEmpty(sep) || sep == " ")
                return line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            return line.Split(new[] { sep }, StringSplitOptions.None);
        }

        private static int FindTopLevel(string s, char c)
        {
            int depth = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '(') depth++;
                else if (ch == ')') depth--;
                else if (ch == c && depth == 0) return i;
            }
            return -1;
        }

        private static string[] SplitTopLevel(string s, char c)
        {
            var list = new List<string>();
            int depth = 0;
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '(') depth++;
                else if (ch == ')') depth--;
                else if (ch == c && depth == 0)
                {
                    list.Add(s.Substring(start, i - start));
                    start = i + 1;
                }
            }
            list.Add(s.Substring(start));
            var result = new List<string>();
            foreach (var item in list)
                if (item.Trim().Length > 0) result.Add(item.Trim());
            return result.ToArray();
        }

        private static string Unquote(string s)
        {
            if (s.Length >= 2)
            {
                if ((s[0] == '"' && s[s.Length - 1] == '"') || (s[0] == '\'' && s[s.Length - 1] == '\''))
                    return s.Substring(1, s.Length - 2);
            }
            return s;
        }
    }
}
