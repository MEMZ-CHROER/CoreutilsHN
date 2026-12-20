using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hacknet;

namespace Coreutils
{
    /// <summary>
    /// 网络扩展：arp / arping / ip / ipcalc / telnet / tftp / whois / ping6 / traceroute6。
    /// 拓扑语义与 NetCommands 一致（links 连通分量 = LAN，其余 netMap 节点 = 互联网）。
    /// </summary>
    internal static class NetExtraCommands
    {
        private static readonly Random Rng = new Random();

        internal static void Register()
        {
            Commands.Add("arp", Arp);
            Commands.Add("arping", Arping);
            Commands.Add("ip", Ip);
            Commands.Add("ipcalc", Ipcalc);
            Commands.Add("telnet", Telnet);
            Commands.Add("tftp", Tftp);
            Commands.Add("whois", Whois);
            Commands.Add("ping6", Ping6);
            Commands.Add("traceroute6", Traceroute6);
        }

        private static Computer Node(OS os, string host)
        {
            if (string.IsNullOrEmpty(host)) return os.connectedComp ?? os.thisComputer;
            if (host == "localhost" || host == "127.0.0.1") return os.thisComputer;
            var cc = Programs.getComputer(os, host);
            if (cc != null) return cc;
            if (host == os.thisComputer.ip) return os.thisComputer;
            return null;
        }

        // ── arp / arping ─────────────────────────────────────────
        private static int Arp(Ctx c, string[] a)
        {
            var os = c.Os;
            var comp = os.connectedComp ?? os.thisComputer;
            if (a.Length > 0 && (a[0] == "-d" || a[0] == "--delete"))
            {
                c.Out.WriteLine("arp: cache flushed (simulated)");
                return 0;
            }
            if (a.Length > 0 && (a[0] == "-a" || a[0] == "--all") || a.Length == 0)
            {
                c.Out.WriteLine("Address          HWtype  HWaddress           Flags Mask            Iface");
                var seen = new HashSet<string>();
                // LAN 邻居（links 可达）+ 当前连接
                var nodes = os.netMap.nodes;
                int me = nodes.IndexOf(comp);
                if (me >= 0)
                {
                    foreach (var ln in nodes[me].links)
                    {
                        if (ln < 0 || ln >= nodes.Count || nodes[ln] == null) continue;
                        var nb = nodes[ln];
                        if (!seen.Add(nb.ip)) continue;
                        c.Out.WriteLine(nb.ip.PadRight(16) + "ether   " + Mac(nb.ip) + "   " + "CM".PadRight(14) + "eth0");
                    }
                }
                if (!seen.Contains(comp.ip))
                    c.Out.WriteLine(comp.ip.PadRight(16) + "ether   " + Mac(comp.ip) + "   " + "C".PadRight(14) + "eth0");
                return 0;
            }
            c.Err.WriteLine("Usage: arp [-a] [-d]");
            return 1;
        }

        /// <summary>由 IP 稳定生成假 MAC。</summary>
        private static string Mac(string ip)
        {
            int seed = 7;
            if (ip != null) foreach (var ch in ip) seed = seed * 31 + ch;
            var r = new Random(seed);
            var parts = new string[6];
            parts[0] = "hn";
            for (int i = 1; i < 6; i++) parts[i] = r.Next(256).ToString("x2");
            return string.Join(":", parts);
        }

        private static int Arping(Ctx c, string[] a)
        {
            int count = 3;
            string iface = "eth0";
            string host = null;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-c" && i + 1 < a.Length) { int.TryParse(a[++i], out count); continue; }
                if (x == "-I" && i + 1 < a.Length) { iface = a[++i]; continue; }
                if (x.Length > 0 && x[0] == '-') continue;
                host = x;
            }
            if (host == null) { c.Err.WriteLine("Usage: arping [-c count] [-I iface] HOST"); return 2; }
            var os = c.Os;
            var node = Node(os, host);
            if (node == null) { c.Err.WriteLine("arping: unknown host " + host); return 2; }
            var me = os.connectedComp ?? os.thisComputer;
            bool lan = ReferenceEquals(node, me) || NetCommandsVisible(os, me, node);
            if (!lan)
            {
                c.Err.WriteLine("arping: " + host + " is not on the local network (ARP is link-layer)");
                return 1;
            }
            c.Out.WriteLine("ARPING " + node.ip + " from " + me.ip + " " + iface);
            for (int i = 0; i < count; i++)
            {
                double ms = 0.05 + Rng.NextDouble() * 0.4;
                c.Out.WriteLine("Unicast reply from " + node.ip + " [" + Mac(node.ip) + "]  " + ms.ToString("0.000") + "ms");
            }
            c.Out.WriteLine("");
            c.Out.WriteLine("--- " + node.ip + " statistics ---");
            c.Out.WriteLine(count + " packets transmitted, " + count + " received, 0% unanswered");
            return 0;
        }

        private static bool NetCommandsVisible(OS os, Computer a, Computer b)
        {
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
                    if (n >= 0 && n < nodes.Count && seen.Add(n)) q.Enqueue(n);
            }
            return false;
        }

        // ── ip addr / link / route ───────────────────────────────
        private static int Ip(Ctx c, string[] a)
        {
            var os = c.Os;
            var comp = os.connectedComp ?? os.thisComputer;
            string obj = a.Length > 0 ? a[0].ToLowerInvariant() : "addr";
            string verb = a.Length > 1 ? a[1].ToLowerInvariant() : "";
            if (obj == "addr" || obj == "a" || obj == "address")
            {
                if (verb == "add" || verb == "del")
                {
                    c.Err.WriteLine("ip: " + verb + " address: Operation not permitted (Hacknet manages addresses)");
                    return 1;
                }
                c.Out.WriteLine("1: lo: <LOOPBACK,UP,LOWER_UP> mtu 65536 state UNKNOWN");
                c.Out.WriteLine("    inet 127.0.0.1/8 scope host lo");
                c.Out.WriteLine("2: eth0: <BROADCAST,MULTICAST,UP,LOWER_UP> mtu 1500 state UP");
                c.Out.WriteLine("    link/ether " + Mac(comp.ip));
                c.Out.WriteLine("    inet " + comp.ip + "/24 scope global eth0");
                // IPv6 映射形式（ping6 用）
                c.Out.WriteLine("    inet6 " + V6(comp.ip) + "/64 scope global");
                return 0;
            }
            if (obj == "link" || obj == "l")
            {
                c.Out.WriteLine("1: lo: <LOOPBACK,UP,LOWER_UP> mtu 65536 state UNKNOWN");
                c.Out.WriteLine("2: eth0: <BROADCAST,MULTICAST,UP,LOWER_UP> mtu 1500 state UP");
                return 0;
            }
            if (obj == "route" || obj == "r")
            {
                c.Out.WriteLine("default via " + comp.ip + " dev eth0  metric 100");
                c.Out.WriteLine(comp.ip + "/24 dev eth0  proto kernel  scope link");
                // 每个 LAN 邻居一条路由
                var nodes = os.netMap.nodes;
                int me = nodes.IndexOf(comp);
                if (me >= 0)
                    foreach (var ln in nodes[me].links)
                        if (ln >= 0 && ln < nodes.Count && nodes[ln] != null)
                            c.Out.WriteLine(nodes[ln].ip + "/32 dev eth0  scope link");
                return 0;
            }
            if (obj == "neigh" || obj == "n")
            {
                return Arp(c, new[] { "-a" });
            }
            c.Err.WriteLine("Usage: ip {addr|link|route|neigh} [COMMAND]");
            return 1;
        }

        /// <summary>IPv4 → 稳定假 IPv6（hn:: 映射段）。</summary>
        internal static string V6(string ip)
        {
            int seed = 91;
            if (ip != null) foreach (var ch in ip) seed = seed * 33 + ch;
            var r = new Random(seed);
            return string.Format("hn::{0:x}:{1:x}:{2:x}:{3:x}",
                r.Next(65536), r.Next(65536), r.Next(65536), r.Next(65536));
        }

        // ── ipcalc ───────────────────────────────────────────────
        private static int Ipcalc(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: ipcalc CIDR  (e.g. 192.168.1.10/24)");
                return 1;
            }
            var spec = a[0];
            var parts = spec.Split('/');
            var oct = parts[0].Split('.');
            if (oct.Length != 4 || parts.Length < 2)
            {
                c.Err.WriteLine("ipcalc: invalid address: " + spec);
                return 1;
            }
            uint addr = 0;
            foreach (var o in oct)
            {
                byte b;
                if (!byte.TryParse(o, out b)) { c.Err.WriteLine("ipcalc: invalid octet: " + o); return 1; }
                addr = (addr << 8) | b;
            }
            int bits;
            if (!int.TryParse(parts[1], out bits) || bits < 0 || bits > 32)
            {
                c.Err.WriteLine("ipcalc: invalid prefix: " + parts[1]);
                return 1;
            }
            uint mask = bits == 0 ? 0u : 0xffffffffu << (32 - bits);
            uint network = addr & mask;
            uint broadcast = network | (~mask & 0xffffffff);
            uint first = network + 1;
            uint last = broadcast - 1;
            long hosts = (1L << (32 - bits)) - 2;
            if (bits >= 31) { first = network; last = broadcast; hosts = bits == 32 ? 1 : 2; }
            c.Out.WriteLine("Address:   " + spec);
            c.Out.WriteLine("Network:   " + U32(network) + "/" + bits);
            c.Out.WriteLine("Netmask:   " + U32(mask) + " = " + bits);
            c.Out.WriteLine("Broadcast: " + U32(broadcast));
            c.Out.WriteLine("Host range: " + U32(first) + " - " + U32(last));
            c.Out.WriteLine("Hosts/Net:  " + hosts);
            // 二进制
            c.Out.WriteLine("Binary net: " + Bin(network) + " / " + new string('1', bits) + new string('0', 32 - bits));
            return 0;
        }

        private static string U32(uint v)
        {
            return ((v >> 24) & 255) + "." + ((v >> 16) & 255) + "." + ((v >> 8) & 255) + "." + (v & 255);
        }

        private static string Bin(uint v)
        {
            var sb = new StringBuilder(35);
            for (int i = 31; i >= 0; i--)
            {
                sb.Append((v >> i) & 1);
                if (i % 8 == 0 && i > 0) sb.Append('.');
            }
            return sb.ToString();
        }

        // ── telnet ───────────────────────────────────────────────
        private static int Telnet(Ctx c, string[] a)
        {
            string host = null;
            int port = 0;
            var rest = new List<string>();
            foreach (var x in a)
            {
                if (x.Length > 0 && x[0] == '-') continue;
                rest.Add(x);
            }
            if (rest.Count > 0) host = rest[0];
            if (rest.Count > 1) int.TryParse(rest[1], out port);
            if (host == null)
            {
                c.Err.WriteLine("Usage: telnet HOST [PORT]");
                return 1;
            }
            var os = c.Os;
            var node = Node(os, host);
            if (node == null)
            {
                c.Err.WriteLine("telnet: could not resolve " + host);
                return 1;
            }
            if (port == 0)
            {
                c.Out.WriteLine("Trying " + node.ip + "...");
                c.Out.WriteLine("telnet: no port specified — Hacknet has no interactive telnet sessions");
                return 1;
            }
            int codePort;
            bool open = false;
            for (int i = 0; i < node.ports.Count; i++)
            {
                int cp = node.ports[i];
                int dp;
                try { dp = node.GetDisplayPortNumberFromCodePort(cp); } catch { dp = cp; }
                if (dp == port || cp == port) { open = true; codePort = cp; break; }
            }
            c.Out.WriteLine("Trying " + node.ip + "...");
            if (!open)
            {
                c.Err.WriteLine("telnet: Unable to connect to remote host: Connection refused");
                return 1;
            }
            string svc = "unknown";
            try { svc = PortExploits.services.ContainsKey(port) ? PortExploits.services[port] : "tcp/" + port; }
            catch { }
            c.Out.WriteLine("Connected to " + node.ip + ".");
            c.Out.WriteLine("Escape character is '^]'.");
            c.Out.WriteLine("");
            c.Out.WriteLine("HN-Telnet-Server 1.0 (" + (node.idName ?? node.ip) + ")");
            c.Out.WriteLine("Service: " + svc);
            c.Out.WriteLine("");
            c.Out.WriteLine("(interactive sessions are not supported — use 'exit' or ^])");
            return 0;
        }

        // ── tftp ─────────────────────────────────────────────────
        private static int Tftp(Ctx c, string[] a)
        {
            // tftp HOST get REMOTE [LOCAL] / tftp HOST put LOCAL [REMOTE]
            var rest = new List<string>();
            foreach (var x in a)
            {
                if (x.Length > 0 && x[0] == '-') continue;
                rest.Add(x);
            }
            if (rest.Count < 3)
            {
                c.Err.WriteLine("Usage: tftp HOST {get REMOTE [LOCAL] | put LOCAL [REMOTE]}");
                return 1;
            }
            string host = rest[0];
            string verb = rest[1].ToLowerInvariant();
            var os = c.Os;
            var node = Node(os, host);
            if (node == null)
            {
                c.Err.WriteLine("tftp: could not resolve " + host);
                return 1;
            }
            // tftp 服务必须在目标 69 端口开放
            bool hasTftp = false;
            foreach (var cp in node.ports)
            {
                int dp;
                try { dp = node.GetDisplayPortNumberFromCodePort(cp); } catch { dp = cp; }
                if (dp == 69 || cp == 69) { hasTftp = true; break; }
            }
            if (!hasTftp)
            {
                c.Err.WriteLine("tftp: Transfer timed out (no tftp service on " + node.ip + ")");
                return 1;
            }
            if (verb == "get")
            {
                string remote = rest[2];
                string local = rest.Count > 3 ? rest[3] : Fs.BaseName(remote);
                Folder rdir;
                var fe = Fs.ResolveFileOn(os, node, remote, out rdir);
                if (fe == null)
                {
                    c.Err.WriteLine("tftp: " + remote + ": File not found");
                    return 1;
                }
                if (!Fs.CanWrite(os))
                {
                    c.Err.WriteLine("tftp: " + local + ": Permission denied (local write)");
                    return 1;
                }
                Folder ldir = Fs.Current(os);
                var exist = ldir.searchForFile(local);
                if (exist != null) exist.data = fe.data;
                else ldir.files.Add(new FileEntry(fe.data, local));
                c.Out.WriteLine("Transfer mode: octet");
                c.Out.WriteLine("Received " + fe.data.Length + " bytes in 0.1 seconds");
                return 0;
            }
            if (verb == "put")
            {
                string local = rest[2];
                string remote = rest.Count > 3 ? rest[3] : Fs.BaseName(local);
                Folder ldir;
                var fe = Fs.ResolveFile(os, local, out ldir);
                if (fe == null)
                {
                    c.Err.WriteLine("tftp: " + local + ": File not found");
                    return 1;
                }
                // 写到对端根目录（tftp 语义：无路径）
                var root = node.files.root;
                var exist = root.searchForFile(remote);
                if (exist != null) exist.data = fe.data;
                else root.files.Add(new FileEntry(fe.data, remote));
                c.Out.WriteLine("Transfer mode: octet");
                c.Out.WriteLine("Sent " + fe.data.Length + " bytes in 0.1 seconds");
                return 0;
            }
            c.Err.WriteLine("tftp: unknown command: " + verb);
            return 1;
        }

        // ── whois ────────────────────────────────────────────────
        private static int Whois(Ctx c, string[] a)
        {
            if (a.Length == 0 || a[0].Length == 0 || a[0][0] == '-')
            {
                c.Err.WriteLine("Usage: whois DOMAIN");
                return 1;
            }
            string domain = a[0].ToLowerInvariant();
            if (domain.StartsWith("http://")) domain = domain.Substring(7);
            if (domain.StartsWith("https://")) domain = domain.Substring(8);
            if (domain.Contains("/")) domain = domain.Substring(0, domain.IndexOf('/'));
            var os = c.Os;
            var node = Node(os, domain);
            if (node == null)
            {
                // 生成合成记录（域名存在性不依赖 netMap）
                var r = new Random(domain.GetHashCode());
                c.Out.WriteLine("Domain Name: " + domain.ToUpperInvariant());
                c.Out.WriteLine("Registry Domain ID: " + r.Next(999999999).ToString("D9"));
                c.Out.WriteLine("Registrar WHOIS Server: whois.hn-registry.net");
                c.Out.WriteLine("Registrar URL: https://hn-registry.net/" + domain);
                c.Out.WriteLine("Updated Date: " + DateTime.UtcNow.AddDays(-r.Next(300)).ToString("yyyy-MM-dd") + "T00:00:00Z");
                c.Out.WriteLine("Creation Date: " + DateTime.UtcNow.AddDays(-(500 + r.Next(2000))).ToString("yyyy-MM-dd") + "T00:00:00Z");
                c.Out.WriteLine("Registry Expiry Date: " + DateTime.UtcNow.AddDays(365 + r.Next(600)).ToString("yyyy-MM-dd") + "T00:00:00Z");
                c.Out.WriteLine("Registrar: HN Registry Services");
                c.Out.WriteLine("Domain Status: clientTransferProhibited");
                c.Out.WriteLine("Name Server: NS1.HN-DNS.NET");
                c.Out.WriteLine("Name Server: NS2.HN-DNS.NET");
                c.Out.WriteLine("DNSSEC: unsigned");
                return 0;
            }
            c.Out.WriteLine("Domain Name: " + domain.ToUpperInvariant());
            c.Out.WriteLine("Registrar: HN Registry Services");
            c.Out.WriteLine("Registrant Organization: " + (node.idName ?? node.name ?? "unknown"));
            c.Out.WriteLine("Registrant IP: " + node.ip);
            c.Out.WriteLine("Name Server: NS1.HN-DNS.NET");
            c.Out.WriteLine("Name Server: NS2.HN-DNS.NET");
            if (node.hasProxy) c.Out.WriteLine("Domain Status: proxyRegistered");
            if (node.firewall != null && !node.firewall.solved) c.Out.WriteLine("Domain Status: firewallProtected");
            return 0;
        }

        // ── ping6 / traceroute6 ──────────────────────────────────
        private static int Ping6(Ctx c, string[] a)
        {
            int count = 4;
            string host = null;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-c" && i + 1 < a.Length) { int.TryParse(a[++i], out count); continue; }
                if (a[i].Length > 0 && a[i][0] == '-') continue;
                host = a[i];
            }
            if (host == null) { c.Err.WriteLine("ping6: usage: ping6 [-c count] HOST"); return 2; }
            var os = c.Os;
            var node = Node(os, host);
            if (node == null) { c.Err.WriteLine("ping6: unknown host " + host); return 2; }
            string v6 = host == "localhost" || host == "127.0.0.1" ? "::1" : V6(node.ip);
            c.Out.WriteLine("PING " + host + " (" + v6 + "): 56 data bytes, ICMP6");
            for (int i = 0; i < count; i++)
            {
                double ms = 0.2 + Rng.NextDouble() * 3.0;
                c.Out.WriteLine("64 bytes from " + v6 + ": icmp6_seq=" + i + " hlim=64 time=" + ms.ToString("0.00") + " ms");
            }
            c.Out.WriteLine("");
            c.Out.WriteLine("--- " + host + " ping6 statistics ---");
            c.Out.WriteLine(count + " packets transmitted, " + count + " received, 0% packet loss");
            return 0;
        }

        private static int Traceroute6(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: traceroute6 HOST");
                return 1;
            }
            var os = c.Os;
            var me = os.connectedComp ?? os.thisComputer;
            var node = Node(os, a[a.Length - 1]);
            if (node == null)
            {
                c.Err.WriteLine("traceroute6: unknown host " + a[a.Length - 1]);
                return 2;
            }
            // 与 traceroute 相同的 BFS 路径，但输出 IPv6 地址
            var path = BfsPath(os, me, node);
            string v6me = "::1";
            c.Out.WriteLine("traceroute6 to " + (node.idName ?? node.ip) + " (" + V6(node.ip) + "), 30 hops max, 60 byte packets");
            if (path.Count <= 1)
            {
                c.Out.WriteLine(" 1  " + (me.idName ?? me.ip) + " (" + v6me + ")  0.100 ms  0.080 ms  0.090 ms");
                return 0;
            }
            for (int i = 0; i < path.Count; i++)
            {
                var hop = path[i];
                string v6 = i == 0 ? v6me : V6(hop.ip);
                double ms = 0.5 + i * (3.0 + Rng.NextDouble() * 4.0);
                c.Out.WriteLine(string.Format(" {0,2}  {1} ({2})  {3} ms  {4} ms  {5} ms",
                    i + 1, hop.idName ?? hop.ip, v6,
                    ms.ToString("0.000"), (ms * 1.06).ToString("0.000"), (ms * 0.95).ToString("0.000")));
            }
            return 0;
        }

        private static List<Computer> BfsPath(OS os, Computer from, Computer to)
        {
            var nodes = os.netMap.nodes;
            var result = new List<Computer>();
            int start = nodes.IndexOf(from), goal = nodes.IndexOf(to);
            if (start < 0 || goal < 0) { result.Add(to); return result; }
            var prev = new Dictionary<int, int>();
            var seen = new HashSet<int> { start };
            var q = new Queue<int>();
            q.Enqueue(start);
            while (q.Count > 0)
            {
                int i = q.Dequeue();
                if (i == goal) break;
                if (i < 0 || i >= nodes.Count) continue;
                foreach (var n in nodes[i].links)
                {
                    if (n < 0 || n >= nodes.Count || !seen.Add(n)) continue;
                    prev[n] = i;
                    q.Enqueue(n);
                }
            }
            if (!seen.Contains(goal)) { result.Add(to); return result; }
            var stack = new List<int>();
            int cur = goal;
            while (cur != start) { stack.Add(cur); cur = prev[cur]; }
            result.Add(from);
            for (int i = stack.Count - 1; i >= 0; i--) result.Add(nodes[stack[i]]);
            return result;
        }
    }
}
