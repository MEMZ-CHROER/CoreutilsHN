using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal sealed class Ctx
    {
        internal readonly OS Os;
        internal readonly Computer Target;
        internal readonly Computer Local;
        internal readonly string Stdin;
        internal readonly TextWriter Out;
        internal readonly TextWriter Err;
        internal readonly Dictionary<string, string> Env;

        internal Ctx(OS os, string stdin, TextWriter output, TextWriter error)
        {
            Os = os;
            Local = os.thisComputer;
            Target = os.connectedComp ?? os.thisComputer;
            Stdin = stdin ?? "";
            Out = output;
            Err = error;
            string user = (Target.currentUser.name != null) ? Target.currentUser.name : "admin";
            Env = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "USER", user }, { "LOGNAME", user }, { "HOME", "/home/" + user },
                { "HOSTNAME", Target.idName ?? Target.name ?? Target.ip },
                { "PWD", Fs.DisplayPath(os) }, { "SHELL", "/bin/sh" },
                { "PATH", "/bin:/usr/bin" }, { "TERM", "hacknet" }
            };
            var se = Shell.GetSessionEnv(os);
            if (se != null)
                foreach (var kv in se) Env[kv.Key] = kv.Value;
        }

        internal string[] StdinLines()
        {
            if (Stdin.Length == 0) return new string[0];
            return Stdin.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        internal string Expand(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('$') < 0) return s;
            var sb = new StringBuilder();
            var pos = Shell.GetPositional(Os);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '$') { sb.Append(s[i]); continue; }
                if (i + 1 < s.Length && s[i + 1] == '{')
                {
                    int end = s.IndexOf('}', i + 2);
                    if (end < 0) { sb.Append(s[i]); continue; }
                    string name = s.Substring(i + 2, end - i - 2);
                    string ev; sb.Append(Env.TryGetValue(name, out ev) ? ev : "");
                    i = end;
                }
                else
                {
                    int j = i + 1;
                    if (j < s.Length && s[j] >= '1' && s[j] <= '9')
                    {
                        int idx = s[j] - '1';
                        string pv = (pos != null && idx < pos.Count) ? pos[idx] : "";
                        sb.Append(pv);
                        i = j;
                        continue;
                    }
                    if (j < s.Length && (s[j] == '@' || s[j] == '*' || s[j] == '#'))
                    {
                        if (s[j] == '#') sb.Append(pos != null ? pos.Count.ToString() : "0");
                        else sb.Append(pos != null ? string.Join(" ", pos.ToArray()) : "");
                        i = j;
                        continue;
                    }
                    while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                    if (j == i + 1) { sb.Append('$'); continue; }
                    string name = s.Substring(i + 1, j - i - 1);
                    string ev; sb.Append(Env.TryGetValue(name, out ev) ? ev : "");
                    i = j - 1;
                }
            }
            return sb.ToString();
        }
    }

    internal static class Shell
    {
        private enum K { Word, Pipe, And, Or, Semi, Out, App, Amp }
        private struct Tok { internal K Kind; internal string Text; internal bool Quoted; }
        internal sealed class Stage { internal List<string> Args = new List<string>(); internal bool Redirect; internal bool Append; internal string Target; }
        internal sealed class PipelineStmt { internal string Op = ";"; internal List<Stage> Stages = new List<Stage>(); internal bool Background; }
        private sealed class SeqStmtEx : Stmt { internal List<Stmt> Items = new List<Stmt>(); }

        // ── Persistent session state (per OS) ──────────────────────
        private static readonly Dictionary<OS, Dictionary<string, string>> SessionEnv =
            new Dictionary<OS, Dictionary<string, string>>();
        private static readonly Dictionary<OS, List<string>> Positional =
            new Dictionary<OS, List<string>>();
        // alias 全局存储（跨会话/跨 OS 生效，.zshrc 定义的 alias 处处可用）
        // ShouldHandle（游戏线程）与命令线程并发读写，所有访问走锁
        private static readonly Dictionary<string, string> Aliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly object AliasLock = new object();

        // shell 函数表（per OS，会话生命周期）
        private static readonly Dictionary<OS, Dictionary<string, FuncStmt>> Functions =
            new Dictionary<OS, Dictionary<string, FuncStmt>>();
        private static readonly object FuncLock = new object();
        // local 变量栈（函数调用链）
        [ThreadStatic] private static List<Dictionary<string, string>> LocalScopes;

        internal static void ClearFunctions(OS os)
        {
            lock (FuncLock) { Functions.Remove(os); }
        }

        private static Dictionary<string, FuncStmt> FuncsOf(OS os)
        {
            lock (FuncLock)
            {
                Dictionary<string, FuncStmt> d;
                if (!Functions.TryGetValue(os, out d)) { d = new Dictionary<string, FuncStmt>(StringComparer.Ordinal); Functions[os] = d; }
                return d;
            }
        }

        internal static Dictionary<string, string> GetSessionEnv(OS os)
        {
            Dictionary<string, string> d;
            return SessionEnv.TryGetValue(os, out d) ? d : null;
        }

        internal static List<string> GetPositional(OS os)
        {
            List<string> l;
            return Positional.TryGetValue(os, out l) ? l : null;
        }

        internal static void SetSessionEnv(OS os, string name, string value)
        {
            Dictionary<string, string> d;
            if (!SessionEnv.TryGetValue(os, out d))
            {
                d = new Dictionary<string, string>(StringComparer.Ordinal);
                SessionEnv[os] = d;
            }
            d[name] = value;
        }

        internal static void UnsetSessionEnv(OS os, string name)
        {
            Dictionary<string, string> d;
            if (SessionEnv.TryGetValue(os, out d)) d.Remove(name);
        }

        internal static void SetPositional(OS os, List<string> args)
        {
            if (args == null || args.Count == 0) Positional.Remove(os);
            else Positional[os] = new List<string>(args);
        }

        /// <summary>local 变量：写入最内层 local 作用域（无作用域时落到会话环境）。</summary>
        internal static void SetLocal(OS os, string name, string value)
        {
            if (LocalScopes != null && LocalScopes.Count > 0)
                LocalScopes[LocalScopes.Count - 1][name] = value;
            else SetSessionEnv(os, name, value);
        }

        internal static Dictionary<string, string> GetAliases(OS os)
        {
            lock (AliasLock)
            {
                return Aliases.Count > 0 ? new Dictionary<string, string>(Aliases, StringComparer.OrdinalIgnoreCase) : null;
            }
        }

        internal static void SetAlias(OS os, string name, string value)
        {
            lock (AliasLock) { Aliases[name] = value; }
        }

        // ── Command substitution $(...) ────────────────────────────
        internal static string ExpandSubstitutions(string line, OS os)
        {
            var sb = new StringBuilder();
            int i = 0;
            bool inS = false, inD = false;
            while (i < line.Length)
            {
                char ch = line[i];
                // 引号状态跟踪：单引号内不展开 $()；双引号内展开但结果保持单 token
                if (!inD && ch == '\'') { inS = !inS; sb.Append(ch); i++; continue; }
                if (!inS && ch == '"') { inD = !inD; sb.Append(ch); i++; continue; }
                if (line[i] == '$' && i + 1 < line.Length && line[i + 1] == '(')
                {
                    int depth = 1, j = i + 2;
                    bool subS = false, subD = false;
                    while (j < line.Length && depth > 0)
                    {
                        char c = line[j];
                        if (!subS && !subD)
                        {
                            if (c == '\'') subS = true;
                            else if (c == '"') subD = true;
                            else if (c == '(') depth++;
                            else if (c == ')') depth--;
                        }
                        else if (subS && c == '\'') subS = false;
                        else if (subD && c == '"') subD = false;
                        j++;
                    }
                    if (depth == 0)
                    {
                        string inner = line.Substring(i + 2, j - i - 3);
                        string result = RunSubstitution(inner, os);
                        result = result.TrimEnd('\n', '\r');
                        if (inD)
                        {
                            // 双引号内：结果保持单 token；转义内部双引号防截断
                            sb.Append(result.Replace("\"", "\\\""));
                        }
                        else
                        {
                            // 命令位置：多词结果作为多个 token 插入（外层 Lex 按空白分词）
                            sb.Append(result.Replace("\"", "'"));
                        }
                        i = j;
                        continue;
                    }
                    sb.Append(line[i]);
                    i++;
                    continue;
                }

                sb.Append(line[i]);
                i++;
            }
            return sb.ToString();
        }

        private static string RunSubstitution(string inner, OS os)
        {
            inner = ExpandSubstitutions(inner, os);
            var toks = Lex(inner);
            toks = ExpandGlobs(toks, os);
            var program = ParseProgram(toks, os);
            var origSink = Sink;
            var buf = new StringBuilder();
            Sink = delegate(OS o, string s) { buf.Append(s).Append('\n'); };
            try
            {
                ExecStmt(program, os);
            }
            catch (ReturnSignal)
            {
                // $() 内的 return：输出已收集，忽略信号
            }
            finally
            {
                Sink = origSink;
            }
            return buf.ToString();
        }

        internal static bool ShouldHandle(string line)
        {
            var toks = Lex(line);
            if (toks.Count == 0) return false;
            if (line.IndexOf("$(", StringComparison.Ordinal) >= 0 ||
                line.IndexOf("$((=", StringComparison.Ordinal) >= 0) return true;
            foreach (var t in toks) if (t.Kind != K.Word) return true;
            if (toks[0].Kind != K.Word) return false;
            if (Commands.Map.ContainsKey(toks[0].Text)) return true;
            // shell 关键字 / 控制流开头（if/for/while/case/function）→ 接管
            if (ControlKeywords.Contains(toks[0].Text)) return true;
            // 函数定义 name() 或已定义函数调用
            if (toks.Count >= 3 && toks[1].Text == "(" && toks[2].Text == ")") return true;
            if (FuncNameExists(toks[0].Text)) return true;
            // 首词是已定义的 alias → 也由 shell 接管
            var aliases = GetAliases(null);
            if (aliases != null)
            {
                foreach (var kv in aliases)
                    if (string.Equals(kv.Key, toks[0].Text, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool FuncNameExists(string name)
        {
            lock (FuncLock)
            {
                foreach (var kv in Functions)
                    if (kv.Value.ContainsKey(name)) return true;
            }
            return false;
        }

        internal static int Run(string line, OS os)
        {
            try { os.validCommand = true; } catch { }
            line = ExpandHereDocs(line, os);
            line = ExpandArithmetic(line, os);
            line = ExpandSubstitutions(line, os);
            var toks = Lex(line);
            toks = ExpandVarsInTokens(toks, os);
            toks = ExpandGlobs(toks, os);
            var program = ParseProgram(toks, os);
            try
            {
                return ExecStmt(program, os);
            }
            catch (ReturnSignal sig)
            {
                return sig.Code; // 顶层 return：当作退出码
            }
        }

        /// <summary>$(( EXPR )) 算术展开（在 $() 之前处理）。</summary>
        private static string ExpandArithmetic(string line, OS os)
        {
            if (line.IndexOf("$((", StringComparison.Ordinal) < 0) return line;
            var sb = new StringBuilder();
            int i = 0;
            bool inS = false, inD = false;
            while (i < line.Length)
            {
                char ch = line[i];
                if (!inD && ch == '\'') { inS = !inS; sb.Append(ch); i++; continue; }
                if (!inS && ch == '"') { inD = !inD; sb.Append(ch); i++; continue; }
                if (!inS && i + 2 < line.Length && ch == '$' && line[i + 1] == '(' && line[i + 2] == '(')
                {
                    int depth = 2, j = i + 3;
                    bool subS = false, subD = false;
                    while (j < line.Length && depth > 0)
                    {
                        char c = line[j];
                        if (!subS && !subD)
                        {
                            if (c == '\'') subS = true;
                            else if (c == '"') subD = true;
                            else if (c == '(') depth++;
                            else if (c == ')') depth--;
                        }
                        else if (subS && c == '\'') subS = false;
                        else if (subD && c == '"') subD = false;
                        j++;
                    }
                    if (depth == 0)
                    {
                        string expr = line.Substring(i + 3, j - i - 4);
                        expr = ExpandArithmetic(expr, os);
                        // 变量替换（去 $ 前缀交给 bc 式求值）
                        string expanded = ExpandOne(expr, os);
                        string val = EvalArith(expanded, os);
                        sb.Append(val);
                        i = j;
                        continue;
                    }
                }
                sb.Append(line[i]);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>算术表达式求值：数字、+ - * / % **、括号、变量名（查会话/局部环境）。</summary>
        private static string EvalArith(string expr, OS os)
        {
            try
            {
                string s = expr.Replace("$", "");
                var env = GetSessionEnv(os);
                if (LocalScopes != null && LocalScopes.Count > 0)
                {
                    // 局部作用域优先
                    foreach (var kv in LocalScopes[LocalScopes.Count - 1])
                        s = System.Text.RegularExpressions.Regex.Replace(s,
                            @"\b" + System.Text.RegularExpressions.Regex.Escape(kv.Key) + @"\b", kv.Value);
                }
                if (env != null)
                {
                    foreach (var kv in env)
                        s = System.Text.RegularExpressions.Regex.Replace(s,
                            @"\b" + System.Text.RegularExpressions.Regex.Escape(kv.Key) + @"\b", kv.Value);
                }
                var pos = 0;
                double v = ArithExpr(s, ref pos);
                if (v == Math.Floor(v) && Math.Abs(v) < 1e15) return ((long)v).ToString();
                return v.ToString("0.##########");
            }
            catch { return "0"; }
        }

        private static double ArithExpr(string s, ref int p)
        {
            double v = ArithTerm(s, ref p);
            while (p < s.Length)
            {
                if (s[p] == '+') { p++; v += ArithTerm(s, ref p); }
                else if (s[p] == '-') { p++; v -= ArithTerm(s, ref p); }
                else break;
            }
            return v;
        }

        private static double ArithTerm(string s, ref int p)
        {
            double v = ArithPow(s, ref p);
            while (p < s.Length)
            {
                if (s[p] == '*') { p++; v *= ArithPow(s, ref p); }
                else if (s[p] == '/') { double d = ArithPow(s, ref p); v = d != 0 ? v / d : 0; }
                else if (s[p] == '%') { double d = ArithPow(s, ref p); v = d != 0 ? v % d : 0; }
                else break;
            }
            return v;
        }

        private static double ArithPow(string s, ref int p)
        {
            double v = ArithUnary(s, ref p);
            while (p + 1 < s.Length && s[p] == '*' && s[p + 1] == '*')
            {
                p += 2;
                v = Math.Pow(v, ArithUnary(s, ref p));
            }
            return v;
        }

        private static double ArithUnary(string s, ref int p)
        {
            while (p < s.Length && char.IsWhiteSpace(s[p])) p++;
            if (p < s.Length && s[p] == '-') { p++; return -ArithUnary(s, ref p); }
            if (p < s.Length && s[p] == '+') { p++; return ArithUnary(s, ref p); }
            if (p < s.Length && s[p] == '(')
            {
                p++;
                double v = ArithExpr(s, ref p);
                if (p < s.Length && s[p] == ')') p++;
                return v;
            }
            int start = p;
            while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
            if (p > start)
            {
                double v;
                if (double.TryParse(s.Substring(start, p - start), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out v)) return v;
            }
            return 0;
        }

        /// <summary>here-doc：CMD <<TAG …TAG 展开为 CMD 的 stdin（在词法分析前剥离）。</summary>
        private static string ExpandHereDocs(string line, OS os)
        {
            if (line.IndexOf("<<", StringComparison.Ordinal) < 0) return line;
            var sb = new StringBuilder();
            int i = 0;
            bool inS = false, inD = false;
            while (i < line.Length)
            {
                char ch = line[i];
                if (!inD && ch == '\'') { inS = !inS; sb.Append(ch); i++; continue; }
                if (!inS && ch == '"') { inD = !inD; sb.Append(ch); i++; continue; }
                if (!inS && ch == '<' && i + 1 < line.Length && line[i + 1] == '<' &&
                    !(i + 2 < line.Length && line[i + 2] == '<'))
                {
                    int j = i + 2;
                    while (j < line.Length && (line[j] == ' ' || line[j] == '\t')) j++;
                    // 消除型 here-doc << 被当作重定向 —— Hacknet 无多行输入，从后续文本取 TAG 行内内容：
                    // 语法 CMD <<TAG TEXT TAG（同行约定，Hacknet 单行 shell 的实用变体）
                    int tagStart = j;
                    while (j < line.Length && line[j] != ' ' && line[j] != '\t') j++;
                    string tag = line.Substring(tagStart, j - tagStart);
                    if (tag.Length == 0) { sb.Append(line[i]); i++; continue; }
                    // TEXT 从 tag 之后到行尾（或下一个 TAG 出现处）
                    string rest = line.Substring(j);
                    string text;
                    int tagPos = rest.IndexOf(tag, StringComparison.Ordinal);
                    if (tagPos >= 0) text = rest.Substring(0, tagPos);
                    else text = rest;
                    text = text.TrimStart(' ', '\t');
                    PendingHereDoc = text;
                    sb.Append("<<").Append(tag);
                    i = tagPos >= 0 ? j + tagPos + tag.Length : line.Length;
                    continue;
                }
                sb.Append(line[i]);
                i++;
            }
            return sb.ToString();
        }

        [ThreadStatic] internal static string PendingHereDoc;

        /// <summary>
        /// 对未加引号的 Word token 做 $VAR / $1..$9 / $@ / $* / $# 展开（单 token 内，保留分词）。
        /// 带引号的 token（'...'/"..."）同样展开变量（与 sh 双引号语义一致）。
        /// </summary>
        private static List<Tok> ExpandVarsInTokens(List<Tok> toks, OS os)
        {
            var outList = new List<Tok>(toks.Count);
            var tmpCtx = new Ctx(os, "", new System.IO.StringWriter(), new System.IO.StringWriter());
            foreach (var t in toks)
            {
                if (t.Kind != K.Word || t.Text.IndexOf('$') < 0) { outList.Add(t); continue; }
                // ${VAR} 形式带花括号，展开后可能含空格 → 需保持为单 token；
                // $VAR 简单形式若值含空白 → 拆成多个 token
                string expanded = tmpCtx.Expand(t.Text);
                if (expanded == t.Text) { outList.Add(t); continue; }
                if (expanded.Length == 0) continue; // 空值 token 消失（sh 语义）
                if (expanded.IndexOf(' ') < 0 && expanded.IndexOf('	') < 0)
                {
                    outList.Add(new Tok { Kind = K.Word, Text = expanded, Quoted = t.Quoted });
                }
                else if (t.Quoted)
                {
                    outList.Add(new Tok { Kind = K.Word, Text = expanded, Quoted = true });
                }
                else
                {
                    var parts = expanded.Split(new[] { ' ', '	' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var p in parts)
                        outList.Add(new Tok { Kind = K.Word, Text = p, Quoted = false });
                }
            }
            return outList;
        }

        // ── Lexer ────────────────────────────────────────────────────
        private static List<Tok> Lex(string s)
        {
            var list = new List<Tok>();
            var sb = new StringBuilder();
            bool any = false, quoted = false;
            Action flush = delegate
            {
                if (any)
                {
                    list.Add(new Tok { Kind = K.Word, Text = sb.ToString(), Quoted = quoted });
                    sb.Length = 0; any = false; quoted = false;
                }
            };
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\t') { flush(); continue; }
                if (c == '\'' || c == '"')
                {
                    char q = c; any = true; quoted = true; i++;
                    while (i < s.Length && s[i] != q) { sb.Append(s[i]); i++; }
                    continue;
                }
                if (c == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1]); i++; any = true; quoted = true; continue; }
                if (c == '|')
                {
                    flush();
                    if (i + 1 < s.Length && s[i + 1] == '|') { list.Add(new Tok { Kind = K.Or }); i++; }
                    else list.Add(new Tok { Kind = K.Pipe });
                    continue;
                }
                if (c == '&')
                {
                    flush();
                    if (i + 1 < s.Length && s[i + 1] == '&') { list.Add(new Tok { Kind = K.And }); i++; }
                    else list.Add(new Tok { Kind = K.Amp });
                    continue;
                }
                if (c == ';' || c == '(' || c == ')' || c == '{' || c == '}')
                {
                    flush();
                    if (c == ';') { list.Add(new Tok { Kind = K.Semi }); continue; }
                    list.Add(new Tok { Kind = K.Word, Text = c.ToString(), Quoted = false });
                    continue;
                }
                if (c == '>')
                {
                    flush();
                    if (i + 1 < s.Length && s[i + 1] == '>') { list.Add(new Tok { Kind = K.App }); i++; }
                    else list.Add(new Tok { Kind = K.Out });
                    continue;
                }
                sb.Append(c); any = true;
            }
            flush();
            return MergeDoubleBracket(list);
        }

        /// <summary>
        /// 把 [[ ... ]] 区间内的所有 token 合并为单个带引号 Word，
        /// 使 [[ -f a && -f b ]] 里的 &&/|| 不会被当作 shell 操作符拆开。
        /// </summary>
        private static List<Tok> MergeDoubleBracket(List<Tok> list)
        {
            int open = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Kind == K.Word && list[i].Text == "[[") { open = i; break; }
            }
            if (open < 0) return list;
            int close = -1;
            for (int i = open + 1; i < list.Count; i++)
            {
                if (list[i].Kind == K.Word && list[i].Text == "]]") { close = i; break; }
                if (list[i].Kind != K.Word) break; // 没找到 ]] 且出现操作符 → 不合并
            }
            if (close < 0) return list;
            var merged = new List<Tok>();
            for (int i = 0; i < open; i++) merged.Add(list[i]);
            var words = new List<string>();
            for (int i = open + 1; i < close; i++) words.Add(list[i].Text);
            merged.Add(new Tok { Kind = K.Word, Text = string.Join(" ", words.ToArray()), Quoted = true });
            for (int i = close + 1; i < list.Count; i++) merged.Add(list[i]);
            return merged;
        }

        // ── Glob expansion ───────────────────────────────────────────
        private static bool HasGlobMeta(string s)
        {
            return s.IndexOf('*') >= 0 || s.IndexOf('?') >= 0 || s.IndexOf('[') >= 0;
        }

        private static List<Tok> ExpandGlobs(List<Tok> toks, OS os)
        {
            var outList = new List<Tok>(toks.Count);
            foreach (var t in toks)
            {
                if (t.Kind != K.Word || t.Quoted || !HasGlobMeta(t.Text))
                {
                    outList.Add(t);
                    continue;
                }
                var matches = GlobExpand(t.Text, os);
                if (matches.Count == 0)
                {
                    outList.Add(t);
                    continue;
                }
                foreach (var m in matches)
                    outList.Add(new Tok { Kind = K.Word, Text = m, Quoted = false });
            }
            return outList;
        }

        private static List<string> GlobExpand(string pattern, OS os)
        {
            var result = new List<string>();
            string dirPart = Fs.DirName(pattern);
            string basePat = Fs.BaseName(pattern);
            if (basePat.Length == 0 || !HasGlobMeta(basePat)) return result;
            Folder dir = Fs.ResolveDir(os, dirPart == "." ? "" : dirPart);
            if (dir == null) return result;
            var names = Fs.GlobMatches(dir, basePat);
            foreach (var n in names)
                result.Add(dirPart == "." ? n : Fs.JoinPath(dirPart, n));
            return result;
        }

        // ── Control-flow AST ─────────────────────────────────────────
        private abstract class Stmt { internal string Op = ";"; }
        private sealed class SeqStmt : Stmt { internal List<Stmt> Items = new List<Stmt>(); }
        private sealed class PipeStmt : Stmt { internal PipelineStmt Pipe; }
        private sealed class IfStmt : Stmt { internal Stmt Cond; internal Stmt Then; internal Stmt Else; }
        private sealed class ForStmt : Stmt { internal string Var; internal List<string> Words; internal Stmt Body; }
        private sealed class WhileStmt : Stmt { internal Stmt Cond; internal Stmt Body; }
        private sealed class FuncStmt : Stmt { internal string Name; internal List<string> Params; internal Stmt Body; }
        private sealed class CaseStmt : Stmt
        {
            internal string Word;
            internal List<KeyValuePair<List<string>, Stmt>> Arms = new List<KeyValuePair<List<string>, Stmt>>();
        }
        internal sealed class ReturnSignal : Exception { internal int Code; internal ReturnSignal(int code) : base("return") { Code = code; } }

        private static readonly HashSet<string> ControlKeywords =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "if", "then", "else", "fi", "for", "in", "do", "done", "while", "case", "esac", "function"
            };

        private static bool IsControlKeyword(string w)
        {
            return ControlKeywords.Contains(w);
        }

        private static Stmt ParseProgram(List<Tok> toks, OS os)
        {
            int i = 0;
            return ParseSeq(toks, ref i, new HashSet<string>(StringComparer.Ordinal), os);
        }

        private static SeqStmt ParseSeq(List<Tok> toks, ref int i, HashSet<string> stops, OS os)
        {
            var seq = new List<Stmt>();
            string pendingOp = ";";
            while (i < toks.Count)
            {
                bool sep = false;
                while (i < toks.Count && toks[i].Kind != K.Word)
                {
                    if (toks[i].Kind == K.And) { pendingOp = "&&"; sep = true; }
                    else if (toks[i].Kind == K.Or) { pendingOp = "||"; sep = true; }
                    else if (toks[i].Kind == K.Semi) { pendingOp = ";"; sep = true; }
                    i++;
                }
                if (i >= toks.Count) break;
                if (toks[i].Kind == K.Word && stops != null && stops.Contains(toks[i].Text)) break;
                int before = i;
                var st = ParseStmt(toks, ref i, os);
                if (i == before)
                {
                    // 解析器没有消费任何 token（如孤立关键字 done/fi/then/else）：
                    // 跳过该 token，避免 ParseSeq 无限循环
                    i++;
                    pendingOp = ";";
                    continue;
                }
                if (st != null) { st.Op = pendingOp; seq.Add(st); }
                pendingOp = ";";
            }
            var s = new SeqStmt { Items = seq };
            return s;
        }

        private static Stmt ParseStmt(List<Tok> toks, ref int i, OS os)
        {
            if (i < toks.Count && toks[i].Kind == K.Word)
            {
                string kw = toks[i].Text;
                if (kw == "if") return ParseIf(toks, ref i, os);
                if (kw == "for") return ParseFor(toks, ref i, os);
                if (kw == "while") return ParseWhile(toks, ref i, os);
                if (kw == "case") return ParseCase(toks, ref i, os);
                if (kw == "function") return ParseFunc(toks, ref i, os);
                // POSIX 风格函数定义：name ( )
                if (i + 2 < toks.Count && toks[i + 1].Kind == K.Word && toks[i + 1].Text == "(" &&
                    toks[i + 2].Kind == K.Word && toks[i + 2].Text == ")")
                    return ParseFunc(toks, ref i, os);
            }
            var pipe = ParsePipeline(toks, ref i);
            return new PipeStmt { Pipe = pipe };
        }

        private static Stmt ParseFunc(List<Tok> toks, ref int i, OS os)
        {
            bool hasKw = toks[i].Text == "function";
            i++; // 跳过 'function' 或函数名
            if (i >= toks.Count || toks[i].Kind != K.Word) return null;
            string name = toks[i].Text;
            i++;
            if (hasKw)
            {
                // function name() 或 function name
                if (i < toks.Count && toks[i].Kind == K.Word && toks[i].Text == "(")
                {
                    i++;
                    if (i < toks.Count && toks[i].Text == ")") i++;
                }
            }
            else
            {
                // name() 形式，调用时已确认 name ( )
                i += 2;
            }
            SkipSeparators(toks, ref i);
            // 函数体：{ ... } 或单条命令
            Stmt body;
            if (i < toks.Count && toks[i].Kind == K.Word && toks[i].Text == "{")
            {
                i++;
                body = ParseSeq(toks, ref i, new HashSet<string>(StringComparer.Ordinal) { "}" }, os);
                TryConsumeWord(toks, ref i, "}");
            }
            else
            {
                var single = new SeqStmt();
                if (i < toks.Count)
                {
                    var st = ParseStmt(toks, ref i, os);
                    if (st != null) single.Items.Add(st);
                }
                body = single;
            }
            if (!string.IsNullOrEmpty(name))
                FuncsOf(os)[name] = new FuncStmt { Name = name, Params = new List<string>(), Body = body };
            return new FuncStmt { Name = name, Params = new List<string>(), Body = body };
        }

        private static Stmt ParseCase(List<Tok> toks, ref int i, OS os)
        {
            i++; // 'case'
            string word = "";
            if (i < toks.Count && toks[i].Kind == K.Word) { word = toks[i].Text; i++; }
            SkipSeparators(toks, ref i);
            TryConsumeWord(toks, ref i, "in");
            var cs = new CaseStmt { Word = word };
            SkipSeparators(toks, ref i);
            while (i < toks.Count && !(toks[i].Kind == K.Word && toks[i].Text == "esac"))
            {
                // 模式列表：pat1 | pat2 )
                var pats = new List<string>();
                while (i < toks.Count)
                {
                    if (toks[i].Kind == K.Word && toks[i].Text == ")") { i++; break; }
                    if (toks[i].Kind != K.Word) { i++; continue; }
                    if (toks[i].Text == "esac") break;
                    pats.Add(toks[i].Text);
                    i++;
                }
                if (pats.Count == 0 && !(i < toks.Count && toks[i].Kind == K.Word && toks[i].Text == "esac"))
                {
                    // 无法推进：强制跳过防死循环
                    if (i < toks.Count) i++;
                    continue;
                }
                // 逐句解析 case 体，遇 ";;"（连续两个 Semi）或 esac 停止
                var bodyStmts = new List<Stmt>();
                while (i < toks.Count)
                {
                    // 跳过分隔符，检测 ;; 边界
                    bool dblSemi = false;
                    while (i < toks.Count && toks[i].Kind != K.Word)
                    {
                        if (toks[i].Kind == K.Semi)
                        {
                            // 检查下一个是否也是 Semi
                            if (i + 1 < toks.Count && toks[i + 1].Kind == K.Semi)
                            {
                                dblSemi = true;
                                i += 2;
                                break;
                            }
                        }
                        i++;
                    }
                    if (dblSemi) break;
                    if (i >= toks.Count) break;
                    if (toks[i].Kind == K.Word && toks[i].Text == "esac") break;
                    int before = i;
                    var st = ParseStmt(toks, ref i, os);
                    if (i == before) { i++; continue; }
                    if (st != null) bodyStmts.Add(st);
                }
                var body = new SeqStmt { Items = bodyStmts };
                SkipSeparators(toks, ref i);
                cs.Arms.Add(new KeyValuePair<List<string>, Stmt>(pats, body));
            }
            TryConsumeWord(toks, ref i, "esac");
            return cs;
        }

        private static void SkipSeparators(List<Tok> toks, ref int i)
        {
            while (i < toks.Count && toks[i].Kind != K.Word) i++;
        }

        private static bool TryConsumeWord(List<Tok> toks, ref int i, string word)
        {
            if (i < toks.Count && toks[i].Kind == K.Word && toks[i].Text == word)
            {
                i++;
                return true;
            }
            return false;
        }

        private static Stmt ParseIf(List<Tok> toks, ref int i, OS os)
        {
            i++; // 'if'
            var cond = ParseSeq(toks, ref i, new HashSet<string>(StringComparer.Ordinal) { "then" }, os);
            if (!TryConsumeWord(toks, ref i, "then"))
            {
                // 缺 then：把已解析的条件当普通 pipeline 执行（不回退，避免死循环）
                var fb = new SeqStmt();
                foreach (var st in cond.Items) fb.Items.Add(st);
                return fb;
            }
            var thenB = ParseSeq(toks, ref i, new HashSet<string>(StringComparer.Ordinal) { "else", "fi" }, os);
            Stmt elseB = null;
            if (TryConsumeWord(toks, ref i, "else"))
                elseB = ParseSeq(toks, ref i, new HashSet<string>(StringComparer.Ordinal) { "fi" }, os);
            TryConsumeWord(toks, ref i, "fi");
            return new IfStmt { Cond = cond, Then = thenB, Else = elseB };
        }

        private static Stmt ParseFor(List<Tok> toks, ref int i, OS os)
        {
            i++; // 'for'
            string var = "x";
            if (i < toks.Count && toks[i].Kind == K.Word)
            {
                var = toks[i].Text;
                i++;
            }
            var words = new List<string>();
            bool hasIn = false;
            if (TryConsumeWord(toks, ref i, "in"))
            {
                hasIn = true;
                while (i < toks.Count && toks[i].Kind == K.Word && !IsControlKeyword(toks[i].Text))
                {
                    words.Add(toks[i].Text);
                    i++;
                }
            }
            SkipSeparators(toks, ref i);
            if (!TryConsumeWord(toks, ref i, "do"))
            {
                if (hasIn) return new ForStmt { Var = var, Words = words, Body = new SeqStmt() };
                return new ForStmt { Var = var, Words = null, Body = new SeqStmt() };
            }
            var body = ParseSeq(toks, ref i, new HashSet<string>(StringComparer.Ordinal) { "done" }, os);
            TryConsumeWord(toks, ref i, "done");
            // 有 in 子句 → 词表就是 words（可为空 = 零迭代）；无 in 子句 → null = 遍历位置参数
            return new ForStmt { Var = var, Words = hasIn ? words : null, Body = body };
        }

        private static Stmt ParseWhile(List<Tok> toks, ref int i, OS os)
        {
            i++; // 'while'
            var cond = ParseSeq(toks, ref i, new HashSet<string>(StringComparer.Ordinal) { "do" }, os);
            if (!TryConsumeWord(toks, ref i, "do"))
            {
                // 缺 do：把条件 pipeline 当普通命令执行一次，不进入循环
                var fb = new SeqStmt();
                foreach (var st in cond.Items) fb.Items.Add(st);
                return fb;
            }
            var body = ParseSeq(toks, ref i, new HashSet<string>(StringComparer.Ordinal) { "done" }, os);
            TryConsumeWord(toks, ref i, "done");
            return new WhileStmt { Cond = cond, Body = body };
        }

        private static PipelineStmt ParsePipeline(List<Tok> toks, ref int i)
        {
            var p = new PipelineStmt();
            var st = new Stage();
            bool expectTarget = false;
            while (i < toks.Count)
            {
                var t = toks[i];
                if (t.Kind == K.Word)
                {
                    if (st.Args.Count == 0 && !st.Redirect && !expectTarget && IsControlKeyword(t.Text))
                        break;
                    // 括号/花括号 token 不属于词法参数（函数定义、分组、case 专用）
                    if (t.Text == "(" || t.Text == ")" || t.Text == "{" || t.Text == "}")
                        break;
                    if (expectTarget) { st.Target = t.Text; expectTarget = false; i++; continue; }
                    st.Args.Add(t.Text);
                    i++;
                    continue;
                }
                if (t.Kind == K.Pipe)
                {
                    p.Stages.Add(st);
                    st = new Stage();
                    i++;
                    continue;
                }
                if (t.Kind == K.Amp) { p.Background = true; i++; break; }
                if (expectTarget) { st.Target = ""; expectTarget = false; }
                if (t.Kind == K.Out || t.Kind == K.App)
                {
                    st.Redirect = true; st.Append = t.Kind == K.App;
                    expectTarget = true;
                    i++;
                    continue;
                }
                break; // && || ; or anything else ends this pipeline
            }
            p.Stages.Add(st);
            return p;
        }

        // ── Evaluator ────────────────────────────────────────────────
        private static int ExecStmt(Stmt s, OS os)
        {
            if (s == null) return 0;
            if (s is SeqStmt)
            {
                var items = ((SeqStmt)s).Items;
                int prev = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    bool run = it.Op == ";" || (it.Op == "&&" && prev == 0) || (it.Op == "||" && prev != 0);
                    if (run) prev = ExecStmt(it, os);
                }
                return prev;
            }
            if (s is PipeStmt)
            {
                var ps = ((PipeStmt)s).Pipe;
                if (ps.Background)
                {
                    return JobTable.StartBackground(ps, os);
                }
                return RunPipe(ps.Stages, os);
            }
            if (s is IfStmt)
            {
                var f = (IfStmt)s;
                int c = ExecStmt(f.Cond, os);
                if (c == 0) return f.Then != null ? ExecStmt(f.Then, os) : 0;
                return f.Else != null ? ExecStmt(f.Else, os) : 0;
            }
            if (s is ForStmt)
            {
                var f = (ForStmt)s;
                var words = f.Words;
                // Words == null 表示 `for x` 无 in 子句（遍历位置参数，sh 语义）；
                // Words 是空表表示 `for x in;` → 零次迭代
                if (words == null)
                {
                    var pos = GetPositional(os);
                    words = pos != null ? new List<string>(pos) : new List<string>();
                }
                int last = 0;
                foreach (var w in words)
                {
                    SetSessionEnv(os, f.Var, w);
                    last = ExecStmt(f.Body, os);
                }
                return last;
            }
            if (s is WhileStmt)
            {
                var w = (WhileStmt)s;
                int last = 0;
                int guard = 0;
                while (guard++ < 200000)
                {
                    int c = ExecStmt(w.Cond, os);
                    if (c != 0) break;
                    last = ExecStmt(w.Body, os);
                }
                return last;
            }
            if (s is FuncStmt)
            {
                var f = (FuncStmt)s;
                if (!string.IsNullOrEmpty(f.Name)) return 0; // 定义语句：已入表
                return 0;
            }
            if (s is CaseStmt)
            {
                var cs = (CaseStmt)s;
                string val = ExpandOne(cs.Word, os);
                foreach (var arm in cs.Arms)
                {
                    foreach (var pat in arm.Key)
                    {
                        if (pat == "*" || Fs.GlobMatch(pat, val))
                            return ExecStmt(arm.Value, os);
                    }
                }
                return 0;
            }
            return 0;
        }

        /// <summary>展开单个词（变量替换用，复用 Ctx.Expand）。</summary>
        private static string ExpandOne(string word, OS os)
        {
            if (string.IsNullOrEmpty(word) || word.IndexOf('$') < 0) return word;
            var tmpCtx = new Ctx(os, "", new System.IO.StringWriter(), new System.IO.StringWriter());
            return tmpCtx.Expand(word);
        }

        // ── Pipeline execution ───────────────────────────────────────
        internal static int RunPipePublic(PipelineStmt ps, OS os)
        {
            return RunPipe(ps.Stages, os);
        }

        private static int RunPipe(List<Stage> stages, OS os)
        {
            if (stages.Count == 1 && stages[0].Args.Count > 0 && !stages[0].Redirect)
            {
                // 函数调用：第一个词命中函数表 → 函数体内联执行
                Dictionary<string, FuncStmt> funcs = FuncsOf(os);
                FuncStmt fn = null;
                lock (FuncLock) { funcs.TryGetValue(stages[0].Args[0], out fn); }
                if (fn != null)
                {
                    var args = stages[0].Args.Skip(1).ToList();
                    var prevPos = GetPositional(os);
                    SetPositional(os, args);
                    if (LocalScopes == null) LocalScopes = new List<Dictionary<string, string>>();
                    var scope = new Dictionary<string, string>(StringComparer.Ordinal);
                    LocalScopes.Add(scope);
                    try
                    {
                        // 形参绑定：f a b → $1=a $2=b（作为局部变量叠加在 positional 上）
                        return ExecStmt(fn.Body, os);
                    }
                    catch (ReturnSignal sig)
                    {
                        return sig.Code;
                    }
                    finally
                    {
                        LocalScopes.RemoveAt(LocalScopes.Count - 1);
                        SetPositional(os, prevPos);
                    }
                }
            }
            string input = "";
            int code = 0;
            for (int i = 0; i < stages.Count; i++)
            {
                var st = stages[i];
                bool last = i == stages.Count - 1;
                if (st.Args.Count == 0)
                {
                    if (st.Redirect && last) code = WriteRedirect(os, st, "");
                    continue;
                }
                var so = new StringWriter(); so.NewLine = "\n";
                var se = new StringWriter(); se.NewLine = "\n";
                var argv = st.Args.ToArray();
                ApplyAliases(os, ref argv);
                SetDisplay(os, argv);
                Func<Ctx, string[], int> fn;
                if (Commands.Map.TryGetValue(argv[0], out fn))
                {
                    if (!PermissionOk(os, argv[0])) { se.WriteLine(argv[0] + ": Permission denied"); code = 1; }
                    else
                    {
                        // here-doc 内容：首个命令且无管道输入时作为 stdin
                        string stdinData = input;
                        if (i == 0 && stdinData.Length == 0 && PendingHereDoc != null)
                        {
                            stdinData = PendingHereDoc;
                            PendingHereDoc = null;
                        }
                        var ctx = new Ctx(os, stdinData, so, se);
                        var args = argv.Skip(1).ToArray();
                        try { code = fn(ctx, args); }
                        catch (Exception e) { se.WriteLine(argv[0] + ": " + e.Message); code = 1; }
                    }
                }
                else if (stages.Count > 1 && IsInteractive(argv[0]))
                {
                    se.WriteLine(argv[0] + ": interactive command not allowed in a pipeline");
                    code = 1;
                }
                else code = Delegate(os, argv, so, se);

                var errText = se.ToString();
                if (errText.Length > 0) Emit(os, errText);
                var outText = so.ToString();
                if (last)
                {
                    if (st.Redirect) code = WriteRedirect(os, st, outText);
                    else Emit(os, outText);
                }
                else
                {
                    // 非末段带重定向：写入文件但输出仍继续流入下一段（GNU 管道实际会截断，
                    // 这里选择"写文件 + 继续传"更实用；不静默丢弃）
                    if (st.Redirect) WriteRedirect(os, st, outText);
                    input = outText;
                }
            }
            return code;
        }

        private static void ApplyAliases(OS os, ref string[] argv)
        {
            if (argv.Length == 0) return;
            var map = GetAliases(os);
            if (map == null) return;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int guard = 0;
            while (guard++ < 16)
            {
                if (argv.Length == 0) return;
                if (!seen.Add(argv[0])) return; // 自引用/循环 alias（alias l=l）→ 停止展开
                string expansion;
                if (!map.TryGetValue(argv[0], out expansion)) break;
                var words = expansion.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0)
                {
                    // alias e=（空值）→ 移除命令名，剩余参数保留
                    var rest = new string[argv.Length - 1];
                    Array.Copy(argv, 1, rest, 0, rest.Length);
                    argv = rest;
                    break;
                }
                var newArgs = new string[words.Length + argv.Length - 1];
                Array.Copy(words, newArgs, words.Length);
                Array.Copy(argv, 1, newArgs, words.Length, argv.Length - 1);
                argv = newArgs;
            }
        }

        internal static int Delegate(OS os, string[] argv, TextWriter so, TextWriter se)
        {
            int code = 0;
            var t = os.terminal;
            Capture cap = t != null ? new Capture(t) : null;
            if (cap != null) CaptureHooks.Push(cap);
            try
            {
                ProgramRunner.ExecuteProgram(os, argv);
                if (argv.Length > 0 && argv[0].Equals("analyze", StringComparison.OrdinalIgnoreCase) && Sink != null)
                {
                    try { os.delayer.RunAllDelayedActions(); }
                    catch { }
                }
            }
            catch (Exception e) { se.WriteLine(argv[0] + ": " + e.Message); code = 1; }
            finally { if (cap != null) CaptureHooks.Pop(); }
            if (cap != null)
            {
                so.Write(cap.Text);
                if (code == 0) code = Heuristic(cap.Text);
            }
            return code;
        }

        private static readonly string[] ErrorKeys =
        {
            "No Command ", "Execution failed", "Usage:", "File Not Found",
            "Insufficient Privileges", "Invalid Path", "Not Enough Arguments",
            "Invalid PID", "Could Not Find", "Refused Connection", "Target Port is Closed"
        };

        private static int Heuristic(string output)
        {
            if (string.IsNullOrEmpty(output)) return 0;
            foreach (var k in ErrorKeys) if (output.IndexOf(k, StringComparison.Ordinal) >= 0) return 1;
            return 0;
        }

        private static bool IsInteractive(string cmd)
        {
            switch (cmd.ToLowerInvariant())
            {
                case "login": case "getstring": case "reboot": case "exitdemo": case "resetdemo":
                    return true;
                default: return false;
            }
        }

        private static readonly HashSet<string> DisplayCmds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ls", "dir", "cd", "cat", "more", "less", "probe", "nmap",
            "connect", "disconnect", "dc", "crash", "login", "connectiondenied"
        };

        internal static void SetDisplay(OS os, string[] argv)
        {
            if (!DisplayCmds.Contains(argv[0])) return;
            try
            {
                os.display.command = argv[0];
                os.display.commandArgs = argv;
                os.display.typeChanged();
            }
            catch { }
        }

        /// <summary>Test seam: when set, final output is diverted here instead of the terminal.</summary>
        internal static Action<OS, string> Sink;

        internal static void Emit(OS os, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            var lines = text.Split('\n');
            int count = lines.Length;
            if (count > 0 && lines[count - 1].Length == 0) count--;
            if (count > 5000) count = 5000;
            for (int i = 0; i < count; i++)
            {
                if (Sink != null) { Sink(os, lines[i]); continue; }
                if (lines[i].Length == 0)
                {
                    if (os.terminal != null) os.terminal.writeLine("");
                }
                else os.write(lines[i]);
            }
        }

        private static int WriteRedirect(OS os, Stage st, string data)
        {
            if (string.IsNullOrEmpty(st.Target))
            {
                os.write("syntax error near unexpected token `newline'");
                return 2;
            }
            var dir = Fs.ResolveDir(os, st.Target);
            if (dir == null) { os.write("cannot create " + st.Target + ": No such file or directory"); return 1; }
            string name = Fs.BaseName(st.Target);
            if (name.Length == 0) { os.write("cannot create " + st.Target + ": Is a directory"); return 1; }
            if (!Fs.CanWrite(os)) { os.write("cannot create " + st.Target + ": Permission denied"); Dmesg.LogDeny(os, "write", st.Target); return 1; }
            var comp = os.connectedComp ?? os.thisComputer;
            string who = comp.currentUser.name ?? "admin";
            var existing = dir.searchForFile(name);
            if (existing != null)
            {
                // 目标已存在：检查文件 w 位
                if (!PermStore.Can(comp, existing, who, 2))
                {
                    os.write("bash: " + st.Target + ": Permission denied");
                    Dmesg.LogDeny(os, "write", st.Target);
                    return 1;
                }
            }
            else
            {
                // 新建：检查父目录 w 位
                if (!PermStore.CanDir(comp, dir, who, 2))
                {
                    os.write("bash: " + st.Target + ": Permission denied");
                    Dmesg.LogDeny(os, "write", st.Target);
                    return 1;
                }
            }
            if (!data.EndsWith("\n")) data += "\n";
            if (existing != null && st.Append) existing.data += data;
            else if (existing != null) existing.data = data;
            else
            {
                var nf = new FileEntry(data, name);
                dir.files.Add(nf);
                PermStore.Writable(comp, nf).Mode = PermStore.ApplyUmask(0644, os);
            }
            return 0;
        }

        internal static bool PermissionOk(OS os, string cmd)
        {
            int lv = Commands.Level(cmd);
            if (lv == 0) return true;
            if (lv == 3) return Fs.CanWrite(os);
            try { return os.hasConnectionPermission(lv == 1); }
            catch { return true; }
        }

        internal static int ExecArgv(OS os, string[] argv, TextWriter so, TextWriter se)
        {
            if (argv.Length == 0) return 0;
            Func<Ctx, string[], int> fn;
            if (Commands.Map.TryGetValue(argv[0], out fn))
            {
                if (!PermissionOk(os, argv[0])) { se.WriteLine(argv[0] + ": Permission denied"); return 1; }
                var ctx = new Ctx(os, "", so, se);
                try { return fn(ctx, argv.Skip(1).ToArray()); }
                catch (Exception e) { se.WriteLine(argv[0] + ": " + e.Message); return 1; }
            }
            return Delegate(os, argv, so, se);
        }
    }
}
