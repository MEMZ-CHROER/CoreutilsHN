using System;
using System.Collections.Generic;
using System.Text;
using Hacknet;

namespace Coreutils
{
    internal static class NetInfoCommands
    {
        internal static void Register()
        {
            Commands.Add("traceroute", Traceroute);
            Commands.Add("tracepath", Traceroute);
            Commands.Add("netstat", Netstat);
            Commands.Add("ss", Netstat);
            Commands.Add("nslookup", Nslookup);
            Commands.Add("host", Nslookup);
            Commands.Add("ifconfig", Ifconfig);
            Commands.Add("route", Route);
        }

        private static int Traceroute(Ctx c, string[] a)
        {
            string target = null;
            int maxHops = 30;
            for (int i = 0; i < a.Length; i++)
            {
                string x = a[i];
                if (x == "-q" || x.StartsWith("-q")) continue;
                if (x == "-m" && i + 1 < a.Length) { int mh; if (int.TryParse(a[++i], out mh)) { maxHops = mh; } continue; }
                if (x == "-w" || x == "-n") continue;
                if (x.StartsWith("-") && x.Length > 1) continue;
                target = x;
            }
            if (target == null)
            {
                c.Err.WriteLine("Usage: traceroute [-m HOPS] TARGET");
                return 1;
            }
            var os = c.Os;
            Computer comp = null;
            for (int i = 0; i < os.netMap.nodes.Count; i++)
            {
                var node = os.netMap.nodes[i];
                if (node.ip == target || node.name == target || node.idName == target)
                {
                    comp = node;
                    break;
                }
            }
            if (comp == null)
            {
                c.Err.WriteLine("traceroute: " + target + ": host not found");
                return 1;
            }
            // 沿 links 从 thisComputer 找到目标
            var nodes = os.netMap.nodes;
            int startIdx = nodes.IndexOf(os.thisComputer);
            int targetIdx = nodes.IndexOf(comp);
            if (startIdx < 0 || targetIdx < 0)
            {
                c.Err.WriteLine("traceroute: " + target + ": no route to host");
                return 1;
            }
            var visited = new List<int>();
            var queue = new Queue<int>();
            var parent = new Dictionary<int, int>();
            queue.Enqueue(startIdx);
            visited.Add(startIdx);
            int found = -1;
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                if (cur == targetIdx) { found = cur; break; }
                for (int i = 0; i < nodes[cur].links.Count; i++)
                {
                    int n = nodes[cur].links[i];
                    if (n < 0 || n >= nodes.Count) continue;
                    if (!visited.Contains(n))
                    {
                        parent[n] = cur;
                        visited.Add(n);
                        queue.Enqueue(n);
                    }
                }
            }
            if (found < 0)
            {
                c.Err.WriteLine("traceroute: " + target + ": no route to host");
                return 1;
            }
            var path = new List<int>();
            int p = found;
            while (p != startIdx)
            {
                path.Add(p);
                int par;
                if (parent.TryGetValue(p, out par)) p = par;
                else break;
            }
            path.Reverse();
            c.Out.WriteLine("traceroute to " + target + " (path of " + (path.Count + 1) + " hops)");
            var rnd = new Random();
            for (int hop = 0; hop <= path.Count; hop++)
            {
                int idx;
                if (hop < path.Count) idx = path[hop];
                else idx = targetIdx;
                var node = nodes[idx];
                float delay = 5f + (float)rnd.Next(1, 40);
                if (idx == startIdx) delay = 0f;
                if (hop == path.Count) delay = delay + 10f;
                var sb = new StringBuilder();
                sb.Append(string.Format("{0,3}  ", hop + 1));
                sb.Append(string.Format("{0,-20} ", (node.name ?? "???").Substring(0, Math.Min(20, (node.name ?? "???").Length))));
                for (int i = 0; i < 3; i++)
                {
                    float d = delay + (float)rnd.Next(0, 3);
                    sb.Append(string.Format("{0,5} ms", d.ToString("F0")));
                    if (i < 2) sb.Append("  ");
                }
                c.Out.WriteLine(sb.ToString());
            }
            return 0;
        }

        private static int Netstat(Ctx c, string[] a)
        {
            bool list = false, tcp = false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-t") tcp = true;
                if (a[i] == "-a") list = true;
            }
            var os = c.Os;
            var comp = os.connectedComp ?? os.thisComputer;
            c.Out.WriteLine("Active Internet connections (only servers)");
            c.Out.WriteLine("State  Local Address     Port       Foreign Address   Port");
            foreach (var port in comp.ports)
            {
                int portNum = port;
                string svc;
                PortExploits.services.TryGetValue(portNum, out svc);
                if (svc == null) svc = "unknown";
                c.Out.WriteLine("LISTEN   0.0.0.0        " + portNum.ToString("0000").PadRight(8) + svc.PadRight(20) + "0.0.0.0        0");
            }
            return 0;
        }

        private static int Nslookup(Ctx c, string[] a)
        {
            if (a.Length == 0)
            {
                c.Err.WriteLine("Usage: nslookup HOSTNAME");
                return 1;
            }
            string query = a[0];
            var os = c.Os;
            for (int i = 0; i < os.netMap.nodes.Count; i++)
            {
                var node = os.netMap.nodes[i];
                if (node.name == query || node.idName == query || node.ip == query)
                {
                    c.Out.WriteLine("Name: " + (node.name ?? "???"));
                    c.Out.WriteLine("Address: " + node.ip);
                    return 0;
                }
            }
            c.Err.WriteLine("nslookup: " + query + ": host not found");
            return 1;
        }

        private static int Ifconfig(Ctx c, string[] a)
        {
            var os = c.Os;
            var comp = os.thisComputer;
            c.Out.WriteLine("eth0      " + comp.ip + "  netmask " + "255.255.255.0");
            c.Out.WriteLine("        " + (comp.name ?? "local").ToUpperInvariant() + "  " + comp.securityLevel + "/5");
            return 0;
        }

        private static int Route(Ctx c, string[] a)
        {
            var os = c.Os;
            var comp = os.thisComputer;
            c.Out.WriteLine("Destination     Gateway         Flags  Iface");
            c.Out.WriteLine("0.0.0.0         " + comp.ip + "   U      eth0");
            for (int i = 0; i < comp.links.Count; i++)
            {
                int li = comp.links[i];
                if (li < 0 || li >= os.netMap.nodes.Count) continue;
                var node = os.netMap.nodes[li];
                c.Out.WriteLine(node.ip + "         " + comp.ip + "  U      eth0");
            }
            return 0;
        }
    }
}
