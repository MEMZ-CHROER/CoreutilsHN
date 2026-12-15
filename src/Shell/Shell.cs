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
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '$') { sb.Append(s[i]); continue; }
                if (i + 1 < s.Length && s[i + 1] == '{')
                {
                    int end = s.IndexOf('}', i + 2);
                    if (end < 0) { sb.Append(s[i]); continue; }
                    string name = s.Substring(i + 2, end - i - 2);
                    string v; sb.Append(Env.TryGetValue(name, out v) ? v : "");
                    i = end;
                }
                else
                {
                    int j = i + 1;
                    while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                    if (j == i + 1) { sb.Append('$'); continue; }
                    string name = s.Substring(i + 1, j - i - 1);
                    string v; sb.Append(Env.TryGetValue(name, out v) ? v : "");
                    i = j - 1;
                }
            }
            return sb.ToString();
        }
    }

    internal static class Shell
    {
        private enum K { Word, Pipe, And, Or, Semi, Out, App }
        private struct Tok { internal K Kind; internal string Text; }
        private sealed class Stage { internal List<string> Args = new List<string>(); internal bool Redirect; internal bool Append; internal string Target; }
        private sealed class Group { internal string Op; internal List<Stage> Stages; }

        // ── Command substitution $(...) ───────────────────────────────
        //
        // Pre-processing: finds all $( ... ) in the raw line, executes
        // the inner command via this same shell engine (recursively,
        // so nested $(...) works), and substitutes the result.
        //
        // The substitution result:
        //   - trailing newlines are stripped
        //   - if the result contains no whitespace: it is wrapped in
        //     double-quotes so it becomes a single argv token
        //   - if the result contains whitespace: it is inserted as-is
        //     (it will be re-lexed and split into multiple tokens)
        //
        // The `analyze` command is asynchronous (Firewall.writeAnalyzePass
        // posts a delayer animation coroutine, not a synchronous write),
        // so when `analyze` appears inside $(...) we patch its output
        // synchronously by calling writeAnalyzePass and then draining
        // the delayer via RunAllDelayedActions() to get the text.

        /// <summary>
        /// Expand all $( ...) command substitutions in <paramref name="line"/>.
        /// Recursion-safe: calls itself for nested $(...).
        /// </summary>
        internal static string ExpandSubstitutions(string line, OS os)
        {
            // Scan for unquoted $( ... ) pairs (handle nested parens).
            // We walk the string and track:
            //   inSingle / inDouble – quote state
            //   parenDepth        – nesting depth of ( )
            // When we see '$' followed by '(' we record the start position
            // and find the matching ')' (accounting for nesting and quotes).
            var sb = new StringBuilder();
            int i = 0;
            while (i < line.Length)
            {
                // Check for $( sequence
                if (line[i] == '$' && i + 1 < line.Length && line[i + 1] == '(')
                {
                    // Find matching close paren
                    int depth = 1, j = i + 2;
                    bool inS = false, inD = false;
                    while (j < line.Length && depth > 0)
                    {
                        char c = line[j];
                        if (!inS && !inD)
                        {
                            if (c == '\'') inS = true;
                            else if (c == '"') inD = true;
                            else if (c == '(') depth++;
                            else if (c == ')') depth--;
                        }
                        else if (inS && c == '\'') inS = false;
                        else if (inD && c == '"') inD = false;
                        j++;
                    }
                    if (depth == 0)
                    {
                        // inner = line[i+2 .. j-1]
                        string inner = line.Substring(i + 2, j - i - 3);
                        string result = RunSubstitution(inner, os);
                        // Format result: strip trailing newlines
                        result = result.TrimEnd('\n', '\r');
                        if (result.IndexOf(' ') >= 0 || result.IndexOf('\t') >= 0 || result.IndexOf('\n') >= 0)
                        {
                            // multi-word or multi-line: wrap in double-quotes
                            // so it becomes a single argv token
                            sb.Append('"').Append(result.Replace("\"", "\\\"")).Append('"');
                        }
                        else
                        {
                            // single token: quote it
                            sb.Append('"').Append(result.Replace("\"", "\\\"")).Append('"');
                        }
                        i = j;
                        continue;
                    }
                    // Unmatched $( — emit literal
                    sb.Append(line[i]);
                    i++;
                    continue;
                }

                sb.Append(line[i]);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>
        /// Execute a single inner command string as a substitution.
        /// Returns the captured stdout (newlines stripped on the caller side).
        /// </summary>
        private static string RunSubstitution(string inner, OS os)
        {
            // Recursively expand any nested $(...)
            inner = ExpandSubstitutions(inner, os);
            // Tokenize
            var toks = Lex(inner);
            if (toks.Count == 0) return "";
            // Group parse
            var groups = Parse(toks);
            // Run all groups (last group's stdout is the result)
            int prevCode = 0;
            var origSink = Sink;
            var buf = new StringBuilder();
            Sink = delegate(OS o, string s) { buf.Append(s).Append('\n'); };
            try
            {
                foreach (var g in groups)
                {
                    bool run = g.Op == ";" || (g.Op == "&&" && prevCode == 0) || (g.Op == "||" && prevCode != 0);
                    if (run)
                        prevCode = RunPipe(g.Stages, os);
                }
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
            // Any $( sequence makes this a shell line
            if (line.IndexOf("$(", StringComparison.Ordinal) >= 0) return true;
            // Any non-word token (pipe, &&, ;, >) → shell line
            foreach (var t in toks) if (t.Kind != K.Word) return true;
            // First word is a registered coreutils command → shell line
            return toks[0].Kind == K.Word && Commands.Map.ContainsKey(toks[0].Text);
        }

        internal static void Run(string line, OS os)
        {
            try { os.validCommand = true; } catch { }
            // Expand command substitutions before lexing
            line = ExpandSubstitutions(line, os);
            var groups = Parse(Lex(line));
            int prev = 0; string op = ";";
            foreach (var g in groups)
            {
                bool run = op == ";" || (op == "&&" && prev == 0) || (op == "||" && prev != 0);
                if (run) prev = RunPipe(g.Stages, os);
                op = g.Op;
            }
        }

        private static List<Tok> Lex(string s)
        {
            var list = new List<Tok>();
            var sb = new StringBuilder();
            bool any = false;
            Action flush = delegate { if (any) { list.Add(new Tok { Kind = K.Word, Text = sb.ToString() }); sb.Length = 0; any = false; } };
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' || c == '\t') { flush(); continue; }
                if (c == '\'' || c == '"')
                {
                    char q = c; any = true; i++;
                    while (i < s.Length && s[i] != q) { sb.Append(s[i]); i++; }
                    continue;
                }
                if (c == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1]); i++; any = true; continue; }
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
                    else list.Add(new Tok { Kind = K.Semi });
                    continue;
                }
                if (c == ';') { flush(); list.Add(new Tok { Kind = K.Semi }); continue; }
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
            return list;
        }

        private static List<Group> Parse(List<Tok> toks)
        {
            var result = new List<Group>();
            var stages = new List<Stage> { new Stage() };
            string pending = ";";
            bool expectTarget = false;
            foreach (var t in toks)
            {
                if (t.Kind == K.Word)
                {
                    var st = stages[stages.Count - 1];
                    if (expectTarget) { st.Target = t.Text; expectTarget = false; }
                    else st.Args.Add(t.Text);
                    continue;
                }
                if (expectTarget) { stages[stages.Count - 1].Target = ""; expectTarget = false; }
                switch (t.Kind)
                {
                    case K.Pipe: stages.Add(new Stage()); break;
                    case K.Out:
                    case K.App:
                        {
                            var st = stages[stages.Count - 1];
                            st.Redirect = true; st.Append = t.Kind == K.App; expectTarget = true;
                            break;
                        }
                    default:
                        result.Add(new Group { Op = pending, Stages = stages });
                        pending = t.Kind == K.And ? "&&" : (t.Kind == K.Or ? "||" : ";");
                        stages = new List<Stage> { new Stage() };
                        break;
                }
            }
            result.Add(new Group { Op = pending, Stages = stages });
            return result;
        }

        private static int RunPipe(List<Stage> stages, OS os)
        {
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
                SetDisplay(os, argv);
                Func<Ctx, string[], int> fn;
                if (Commands.Map.TryGetValue(argv[0], out fn))
                {
                    if (!PermissionOk(os, argv[0])) { se.WriteLine(argv[0] + ": Permission denied"); code = 1; }
                    else
                    {
                        var ctx = new Ctx(os, input, so, se);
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
                else input = outText;
            }
            return code;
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
                // `analyze` uses delayer.PostAnimation (async). When inside a
                // substitution (Sink != null) we drain the delayer so the
                // animated output is captured synchronously.
                if (argv.Length > 0 && argv[0].Equals("analyze", StringComparison.OrdinalIgnoreCase) && Sink != null)
                {
                    try
                    {
                        // RunAllDelayedActions sets Time=MaxValue and flushes
                        // all pending animations immediately.
                        os.delayer.RunAllDelayedActions();
                    }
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

        // Only commands the game's DisplayModule understands may touch the display.
        // For everything else we leave os.display completely unchanged (like ProgramRunner
        // does for its non-display commands) instead of blanking or flashing "File Not Found".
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
            var dir = Fs.ResolveDir(os, st.Target);
            if (dir == null) { os.write("cannot create " + st.Target + ": No such file or directory"); return 1; }
            string name = Fs.BaseName(st.Target);
            if (name.Length == 0) { os.write("cannot create " + st.Target + ": Is a directory"); return 1; }
            if (!Fs.CanWrite(os)) { os.write("cannot create " + st.Target + ": Permission denied"); return 1; }
            if (!data.EndsWith("\n")) data += "\n";
            var existing = dir.searchForFile(name);
            if (existing != null && st.Append) existing.data += data;
            else if (existing != null) existing.data = data;
            else dir.files.Add(new FileEntry(data, name));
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
