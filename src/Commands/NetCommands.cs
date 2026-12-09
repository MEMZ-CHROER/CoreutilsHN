using System;
using System.Collections.Generic;
using System.Linq;
using Hacknet;

namespace Coreutils
{
    internal static class NetCommands
    {
        internal static void Register()
        {
            Commands.Add("ping", Ping);
            Commands.Add("nc", Nc);
            Commands.Add("netcat", Nc);
            Commands.Add("wget", Wget);
            Commands.Add("ftpget", FtpGet);
            Commands.Add("ftpput", FtpPut);
        }

        private static readonly Random Rng = new Random();

        private static Computer Node(OS os, string host)
        {
            if (string.IsNullOrEmpty(host)) return os.connectedComp ?? os.thisComputer;
            if (host == "localhost" || host == "127.0.0.1" || host == "::1") return os.thisComputer;
            var c = Programs.getComputer(os, host);
            if (c != null) return c;
            if (host == os.thisComputer.ip) return os.thisComputer;
            return null;
        }

        private static bool Lan(OS os, Computer a, Computer b)
        {
            if (a == null || b == null) return false;
            if (ReferenceEquals(a, b)) return true;
            var nodes = os.netMap.nodes;
            int start = nodes.IndexOf(a), goal = nodes.IndexOf(b);
            if (start < 0 || goal < 0) return false;
            var seen = new HashSet<int> { start };
            var q = new Queue<int>();
            q.Enqueue(start);
            while (q.Count > 0)
            {
                int i = q.Dequeue();
                if (i == goal) return true;
                if (i < 0 || i >= nodes.Count) continue;
                foreach (var n in nodes[i].links)
                {
                    if (n >= 0 && n < nodes.Count && seen.Add(n)) q.Enqueue(n);
                }
            }
            return false;
        }

        private static int Ping(Ctx c, string[] a)
        {
            int count = 4;
            string host = null;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-c" && i + 1 < a.Length) { int.TryParse(a[++i], out count); continue; }
                if (a[i].Length > 0 && a[i][0] == '-') continue;
                host = a[i];
            }
            if (host == null) { c.Err.WriteLine("ping: usage: ping [-c count] HOST"); return 2; }
            var node = Node(c.Os, host);
            if (node == null) { c.Err.WriteLine("ping: unknown host " + host); return 2; }
            bool lan = Lan(c.Os, c.Os.connectedComp ?? c.Os.thisComputer, node);
            c.Out.WriteLine("PING " + host + " (" + node.ip + "): 56 data bytes");
            for (int i = 0; i < count; i++)
            {
                double ms = lan ? 0.1 + Rng.NextDouble() * 0.9 : 10 + Rng.NextDouble() * 70;
                c.Out.WriteLine("64 bytes from " + node.ip + ": icmp_seq=" + i + " ttl=" + (lan ? 64 : 54) + " time=" + ms.ToString("0.00") + " ms");
            }
            c.Out.WriteLine("");
            c.Out.WriteLine("--- " + host + " ping statistics ---");
            c.Out.WriteLine(count + " packets transmitted, " + count + " received, 0% packet loss");
            return 0;
        }

        private static string Service(int codePort)
        {
            try { return PortExploits.services[codePort]; }
            catch { return "unknown"; }
        }

        private static bool PortOpen(Computer comp, int displayPort, out int codePort)
        {
            codePort = -1;
            for (int i = 0; i < comp.ports.Count; i++)
            {
                int cp = comp.ports[i];
                int dp;
                try { dp = comp.GetDisplayPortNumberFromCodePort(cp); } catch { dp = cp; }
                if (dp == displayPort || cp == displayPort) { codePort = cp; return true; }
            }
            return false;
        }

        private static int Nc(Ctx c, string[] a)
        {
            bool scan = false;
            var args = new List<string>();
            foreach (var x in a)
            {
                if (x == "-z" || x == "-v" || x == "-zv" || x == "-vz") { scan = true; continue; }
                if (x.Length > 0 && x[0] == '-') continue;
                args.Add(x);
            }
            if (args.Count < 2) { c.Err.WriteLine("nc: usage: nc [-z] HOST PORT"); return 1; }
            var node = Node(c.Os, args[0]);
            if (node == null) { c.Err.WriteLine("nc: getaddrinfo for host \"" + args[0] + "\" failed: Name or service not known"); return 1; }
            int port; if (!int.TryParse(args[1], out port)) { c.Err.WriteLine("nc: invalid port"); return 1; }
            int cp;
            bool open = PortOpen(node, port, out cp);
            if (scan) c.Out.WriteLine(args[0] + " " + port + " " + (open ? "open" : "closed"));
            else if (open)
            {
                c.Out.WriteLine("Connection to " + node.ip + " " + port + " port [tcp/" + Service(cp) + "] succeeded!");
                c.Out.WriteLine("Service: " + Service(cp));
            }
            else c.Out.WriteLine("nc: connect to " + node.ip + " port " + port + " (tcp) failed: Connection refused");
            return open ? 0 : 1;
        }

        private static Folder ResolveOn(Computer comp, string path)
        {
            if (string.IsNullOrEmpty(path) || path == "/" || path == ".") return comp.files.root;
            Folder cur = comp.files.root;
            foreach (var part in path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (part == ".") continue;
                var f = cur.searchForFolder(part);
                if (f == null) return null;
                cur = f;
            }
            return cur;
        }

        private static string RemoteBaseName(string path)
        {
            int i = path.LastIndexOfAny(new[] { '/', '\\' });
            return i < 0 ? path : path.Substring(i + 1);
        }

        private static string RemoteDirName(string path)
        {
            int i = path.LastIndexOfAny(new[] { '/', '\\' });
            if (i < 0) return "/";
            return i == 0 ? "/" : path.Substring(0, i);
        }

        private static bool ParseHostPath(string s, out string host, out string path)
        {
            host = null; path = null;
            int sep = s.IndexOf(':');
            if (sep > 0 && s.IndexOf(':') == s.LastIndexOf(':'))
            {
                host = s.Substring(0, sep);
                path = s.Substring(sep + 1);
                return true;
            }
            return false;
        }

        private static int Download(Ctx c, string host, string path, string label, string saveAs = null)
        {
            var node = Node(c.Os, host);
            if (node == null) { c.Err.WriteLine(label + ": " + host + ": Name or service not known"); return 1; }
            path = string.IsNullOrEmpty(path) ? "/" : path;
            string name = RemoteBaseName(path);
            if (name.Length == 0) { c.Err.WriteLine(label + ": " + path + ": Is a directory"); return 1; }
            var dir = ResolveOn(node, RemoteDirName(path));
            var fe = dir != null ? dir.searchForFile(name) : null;
            if (fe == null) { c.Err.WriteLine(label + ": " + path + ": No such file"); return 1; }
            string saved = string.IsNullOrEmpty(saveAs) ? name : RemoteBaseName(saveAs);
            c.Out.WriteLine("-- connecting to " + node.ip + " --");
            c.Out.WriteLine("Length: " + fe.data.Length + " bytes");
            var local = Fs.Current(c.Os);
            var exist = local.searchForFile(saved);
            if (exist != null) exist.data = fe.data;
            else local.files.Add(new FileEntry(fe.data, saved));
            c.Out.WriteLine("Saving to: '" + saved + "'");
            c.Out.WriteLine("'" + saved + "' saved [" + fe.data.Length + "/" + fe.data.Length + "]");
            return 0;
        }

        private static int Wget(Ctx c, string[] a)
        {
            string outName = null;
            var args = new List<string>();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-O" && i + 1 < a.Length) { outName = a[++i]; continue; }
                if (a[i].Length > 0 && a[i][0] == '-') continue;
                args.Add(a[i]);
            }
            if (args.Count == 0) { c.Err.WriteLine("wget: missing URL"); return 1; }
            string host, path;
            if (ParseHostPath(args[0], out host, out path)) return Download(c, host, path, "wget", outName);
            if (args.Count >= 2) return Download(c, args[0], args[1], "wget", outName);
            c.Err.WriteLine("wget: usage: wget HOST:PATH");
            return 1;
        }

        private static int FtpGet(Ctx c, string[] a)
        {
            var args = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (args.Count == 0) { c.Err.WriteLine("ftpget: usage: ftpget HOST [PATH]"); return 1; }
            string host, path;
            if (ParseHostPath(args[0], out host, out path)) return Download(c, host, path, "ftpget");
            return Download(c, args[0], args.Count > 1 ? args[1] : "/", "ftpget");
        }

        private static int FtpPut(Ctx c, string[] a)
        {
            var args = a.Where(x => x.Length > 0 && x[0] != '-').ToList();
            if (args.Count < 2) { c.Err.WriteLine("ftpput: usage: ftpput HOST[,PATH] LOCALFILE  or  ftpput HOST LOCALFILE REMOTEPATH"); return 1; }
            string host, remotePath, localPath;
            if (ParseHostPath(args[0], out host, out remotePath)) localPath = args[1];
            else { host = args[0]; localPath = args[1]; remotePath = args.Count > 2 ? args[2] : "/" + Fs.BaseName(localPath); }
            var node = Node(c.Os, host);
            if (node == null) { c.Err.WriteLine("ftpput: " + host + ": Name or service not known"); return 1; }
            FileEntry fe; Folder ld;
            if (ReferenceEquals(c.Target, c.Os.thisComputer))
                fe = Fs.ResolveFile(c.Os, localPath, out ld);
            else
            {
                var ldir = ResolveOn(c.Os.thisComputer, RemoteDirName(localPath));
                fe = ldir != null ? ldir.searchForFile(RemoteBaseName(localPath)) : null;
            }
            if (fe == null) { c.Err.WriteLine("ftpput: " + localPath + ": No such file"); return 1; }
            string rname = RemoteBaseName(remotePath);
            if (rname.Length == 0) rname = fe.name;
            var rdir = ResolveOn(node, RemoteDirName(remotePath));
            if (rdir == null) { c.Err.WriteLine("ftpput: " + remotePath + ": No such directory"); return 1; }
            var exist = rdir.searchForFile(rname);
            if (exist != null) exist.data = fe.data;
            else rdir.files.Add(new FileEntry(fe.data, rname));
            c.Out.WriteLine("-- connecting to " + node.ip + " --");
            c.Out.WriteLine("Uploading: " + fe.name + " -> " + rname);
            c.Out.WriteLine("'" + rname + "' uploaded [" + fe.data.Length + " bytes]");
            return 0;
        }
    }
}
