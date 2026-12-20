using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class Fs
    {
        private static readonly char[] Sep = { '/', '\\' };

        internal static Folder Current(OS os) { return Programs.getCurrentFolder(os); }

        internal static bool IsAbs(string p) { return p.Length > 0 && (p[0] == '/' || p[0] == '\\'); }

        internal static string TrimSeps(string p)
        {
            int e = p.Length;
            while (e > 1 && (p[e - 1] == '/' || p[e - 1] == '\\')) e--;
            return e == p.Length ? p : p.Substring(0, e);
        }

        internal static string BaseName(string p)
        {
            p = TrimSeps(p);
            int i = p.LastIndexOfAny(Sep);
            return i < 0 ? p : p.Substring(i + 1);
        }

        internal static string DirName(string p)
        {
            p = TrimSeps(p);
            int i = p.LastIndexOfAny(Sep);
            if (i < 0) return ".";
            if (i == 0) return "/";
            return p.Substring(0, i);
        }

        internal static Folder ParentOf(Folder root, Folder target)
        {
            foreach (var f in root.folders)
            {
                if (ReferenceEquals(f, target)) return root;
                var r = ParentOf(f, target);
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>Resolve a directory path; null when not found.</summary>
        internal static Folder ResolveDir(OS os, string path)
        {
            if (string.IsNullOrEmpty(path) || path == ".") return Current(os);
            var comp = os.connectedComp ?? os.thisComputer;
            Folder cur = IsAbs(path) ? comp.files.root : Current(os);
            foreach (var part in path.Split(Sep, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == ".") continue;
                if (part == "..")
                {
                    var p = ParentOf(comp.files.root, cur);
                    if (p != null) cur = p;
                    continue;
                }
                var f = cur.searchForFolder(part);
                if (f == null) return null;
                cur = f;
            }
            return cur;
        }

        internal static FileEntry ResolveFile(OS os, string path, out Folder dir)
        {
            dir = null;
            if (string.IsNullOrEmpty(path)) return null;
            string name = BaseName(path);
            string d = DirName(path);
            dir = ResolveDir(os, d == "." ? "" : d);
            if (dir == null || name.Length == 0) return null;
            return dir.searchForFile(name);
        }

        /// <summary>Resolve a file on a specific computer (for tftp/wget style remote access).</summary>
        internal static FileEntry ResolveFileOn(OS os, Computer comp, string path, out Folder dir)
        {
            dir = null;
            if (comp == null || string.IsNullOrEmpty(path)) return null;
            string name = BaseName(path);
            string d = DirName(path);
            Folder cur = IsAbs(path) ? comp.files.root : Current(os);
            if (!IsAbs(path))
            {
                // 相对路径仍从当前目录走，但基于对端文件系统
                cur = ResolveDir(os, "") ?? comp.files.root;
            }
            foreach (var part in d.Split(Sep, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == ".") continue;
                if (part == "..")
                {
                    var p = ParentOf(comp.files.root, cur);
                    if (p != null) cur = p;
                    continue;
                }
                var f = cur.searchForFolder(part);
                if (f == null) { dir = null; return null; }
                cur = f;
            }
            dir = cur;
            if (name.Length == 0) return null;
            return cur.searchForFile(name);
        }

        /// <summary>Resolve a directory on a specific computer (no OS needed).</summary>
        internal static Folder ResolveDirOn(Computer comp, string path)
        {
            if (comp == null) return null;
            if (string.IsNullOrEmpty(path) || path == "/" || path == ".") return comp.files.root;
            Folder cur = IsAbs(path) ? comp.files.root : comp.files.root;
            foreach (var part in path.Split(Sep, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == ".") continue;
                if (part == "..")
                {
                    var p = ParentOf(comp.files.root, cur);
                    if (p != null) cur = p;
                    continue;
                }
                var f = cur.searchForFolder(part);
                if (f == null) return null;
                cur = f;
            }
            return cur;
        }

        /// <summary>Absolute path of a folder from the target computer root.</summary>
        internal static string AbsPath(OS os, Folder folder)
        {
            var comp = os.connectedComp ?? os.thisComputer;
            var path = new List<string>();
            if (FindPath(comp.files.root, folder, path)) return "/" + string.Join("/", path);
            return "/" + (folder != null ? folder.name : "");
        }

        private static bool FindPath(Folder cur, Folder target, List<string> acc)
        {
            if (ReferenceEquals(cur, target)) return true;
            foreach (var f in cur.folders)
            {
                acc.Add(f.name);
                if (FindPath(f, target, acc)) return true;
                acc.RemoveAt(acc.Count - 1);
            }
            return false;
        }

        internal static List<int> IndexPath(OS os, Folder folder)
        {
            var comp = os.connectedComp ?? os.thisComputer;
            var acc = new List<int>();
            return FindIndices(comp.files.root, folder, acc) ? acc : null;
        }

        private static bool FindIndices(Folder cur, Folder target, List<int> acc)
        {
            if (ReferenceEquals(cur, target)) return true;
            for (int i = 0; i < cur.folders.Count; i++)
            {
                acc.Add(i);
                if (FindIndices(cur.folders[i], target, acc)) return true;
                acc.RemoveAt(acc.Count - 1);
            }
            return false;
        }

        internal static void UpdatePrompt(OS os)
        {
            if (os.terminal == null) return;
            var sb = new StringBuilder();
            if (os.connectedComp != null) sb.Append(os.connectedComp.ip).Append('/');
            for (int i = 0; i < os.navigationPath.Count; i++)
            {
                var f = Programs.getFolderAtDepth(os, i + 1);
                sb.Append(f.name).Append('/');
            }
            sb.Append("> ");
            os.terminal.prompt = sb.ToString();
        }

        internal static string DisplayPath(OS os)
        {
            var comp = os.connectedComp ?? os.thisComputer;
            var parts = new List<string>();
            Folder cur = comp.files.root;
            for (int i = 0; i < os.navigationPath.Count; i++)
            {
                int idx = os.navigationPath[i];
                if (idx < 0 || idx >= cur.folders.Count) break;
                cur = cur.folders[idx];
                parts.Add(cur.name);
            }
            return parts.Count == 0 ? "/" : "/" + string.Join("/", parts);
        }

        internal static string JoinPath(string dir, string name)
        {
            if (dir == "/" || string.IsNullOrEmpty(dir)) return "/" + name;
            return dir.TrimEnd('/') + "/" + name;
        }

        internal static void Walk(Folder f, string prefix, Action<Folder, string> onDir, Action<FileEntry, string> onFile)
        {
            foreach (var sub in f.folders)
            {
                string p = JoinPath(prefix, sub.name);
                if (onDir != null) onDir(sub, p);
                Walk(sub, p, onDir, onFile);
            }
            foreach (var fe in f.files)
            {
                if (fe.name.StartsWith(".csel-", StringComparison.Ordinal)) continue; // 元数据不计入
                if (onFile != null) onFile(fe, JoinPath(prefix, fe.name));
            }
        }

        /// <summary>Game write permission (admin on remote, anything local).</summary>
        internal static bool CanWrite(OS os)
        {
            var c = os.connectedComp ?? os.thisComputer;
            if (ReferenceEquals(c, os.thisComputer)) return true;
            if (c.adminIP == os.thisComputer.ip) return true;
            var u = c.currentUser;
            return u.name != null && u.type == 0;
        }

        /// <summary>Simple glob: * and ?</summary>
        internal static bool Wild(string pattern, string name, bool ignoreCase)
        {
            if (ignoreCase) { pattern = pattern.ToLowerInvariant(); name = name.ToLowerInvariant(); }
            int p = 0, n = 0, star = -1, mark = 0;
            while (n < name.Length)
            {
                if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == name[n])) { p++; n++; }
                else if (p < pattern.Length && pattern[p] == '*') { star = p++; mark = n; }
                else if (star >= 0) { p = star + 1; n = ++mark; }
                else return false;
            }
            while (p < pattern.Length && pattern[p] == '*') p++;
            return p == pattern.Length;
        }

        /// <summary>Full fnmatch-style glob: *, ?, [abc], [a-z], [^...], [!...]</summary>
        internal static bool GlobMatch(string pattern, string name)
        {
            return GlobMatchImpl(pattern, 0, name, 0);
        }

        private static bool GlobMatchImpl(string pat, int p, string str, int s)
        {
            while (p < pat.Length)
            {
                char c = pat[p];
                if (c == '*')
                {
                    while (p < pat.Length && pat[p] == '*') p++;
                    if (p == pat.Length) return true;
                    for (int i = s; i <= str.Length; i++)
                        if (GlobMatchImpl(pat, p, str, i)) return true;
                    return false;
                }
                if (s >= str.Length) return false;
                char d = str[s];
                if (c == '?') { p++; s++; continue; }
                if (c == '[')
                {
                    // fnmatch：紧跟 [ 的 ] 是普通成员（[]a] 匹配 "]" 或 "a"）
                    int close = -1;
                    int scan = p + 1;
                    if (scan < pat.Length && pat[scan] == ']') scan++;
                    while (scan < pat.Length)
                    {
                        if (pat[scan] == ']') { close = scan; break; }
                        scan++;
                    }
                    if (close < 0)
                    {
                        if (d != '[') return false;
                        p++; s++; continue;
                    }
                    string body = pat.Substring(p + 1, close - p - 1);
                    bool negate = false;
                    if (body.Length > 0 && (body[0] == '^' || body[0] == '!'))
                    {
                        negate = true;
                        body = body.Substring(1);
                    }
                    bool match = false;
                    for (int i = 0; i < body.Length; i++)
                    {
                        if (i + 2 < body.Length && body[i + 1] == '-')
                        {
                            if (d >= body[i] && d <= body[i + 2]) { match = true; break; }
                            i += 2;
                        }
                        else if (d == body[i]) { match = true; break; }
                    }
                    if (match == negate) return false;
                    p = close + 1; s++;
                    continue;
                }
                if (c != d) return false;
                p++; s++;
            }
            return s == str.Length;
        }

        internal static bool HasWild(string s)
        {
            return s.IndexOf('*') >= 0 || s.IndexOf('?') >= 0 || s.IndexOf('[') >= 0;
        }

        /// <summary>Matches any bundled short flag containing ch, e.g. -rf / -Rf / -rv.</summary>
        internal static bool ShortFlag(string[] a, char ch)
        {
            foreach (var x in a)
                if (x.Length > 1 && x[0] == '-' && x[1] != '-' && x.IndexOf(ch) >= 0) return true;
            return false;
        }

        internal static bool LongFlag(string[] a, string name)
        {
            foreach (var x in a) if (x == name) return true;
            return false;
        }

        internal static List<FileEntry> MatchFiles(Folder dir, string pattern)
        {
            var list = new List<FileEntry>();
            if (!HasWild(pattern))
            {
                var f = dir.searchForFile(pattern);
                if (f != null) list.Add(f);
                return list;
            }
            foreach (var f in dir.files) if (GlobMatch(pattern, f.name)) list.Add(f);
            return list;
        }

        internal static List<Folder> MatchFolders(Folder dir, string pattern)
        {
            var list = new List<Folder>();
            if (!HasWild(pattern))
            {
                var f = dir.searchForFolder(pattern);
                if (f != null) list.Add(f);
                return list;
            }
            foreach (var f in dir.folders) if (GlobMatch(pattern, f.name)) list.Add(f);
            return list;
        }

        /// <summary>Match a directory listing against a glob; dirs returned with trailing '/'.
        /// Hidden metadata files (.csel-*) are never matched.</summary>
        internal static List<string> GlobMatches(Folder dir, string pattern)
        {
            var list = new List<string>();
            if (dir == null) return list;
            foreach (var f in dir.folders)
                if (GlobMatch(pattern, f.name)) list.Add(f.name + "/");
            foreach (var f in dir.files)
            {
                if (f.name.StartsWith(".csel-", StringComparison.Ordinal)) continue;
                if (GlobMatch(pattern, f.name)) list.Add(f.name);
            }
            return list;
        }

        /// <summary>Read all input files, or stdin when no file args are given.</summary>
        internal static bool ReadInputs(Ctx c, string cmd, List<string> files, out string data, out int code)
        {
            code = 0;
            if (files.Count == 0) { data = c.Stdin; return true; }
            var sb = new StringBuilder();
            var comp = c.Os.connectedComp ?? c.Os.thisComputer;
            string who = comp.currentUser.name ?? "admin";
            foreach (var p in files)
            {
                Folder dir; var fe = ResolveFile(c.Os, p, out dir);
                if (fe == null || Coreutils.FsHidden.IsHidden(fe))
                {
                    c.Err.WriteLine(cmd + ": " + p + ": No such file or directory");
                    code = 1;
                    data = sb.ToString();
                    return false;
                }
                if (!PermStore.Can(comp, fe, who, 4))
                {
                    c.Err.WriteLine(cmd + ": " + p + ": Permission denied");
                    Dmesg.LogDeny(c.Os, "read", p);
                    code = 1;
                    data = sb.ToString();
                    return false;
                }
                sb.Append(fe.data);
            }
            data = sb.ToString();
            return true;
        }

        internal static string[] SplitLines(string s)
        {
            s = s.Replace("\r\n", "\n").Replace('\r', '\n');
            if (s.Length == 0) return new string[0];
            var parts = s.Split('\n');
            int n = parts.Length;
            if (n > 0 && parts[n - 1].Length == 0) n--;
            var r = new string[n];
            Array.Copy(parts, r, n);
            return r;
        }
    }
}
