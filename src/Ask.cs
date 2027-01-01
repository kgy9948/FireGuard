// 길 묻기: "이 프로그램에 밖에서 들어올 수 있나?" 를 지금 방화벽으로 따져, 되는지 · 어느 규칙이 정하는지 말해 준다.
//   실제로 연결해 보지 않고 계산한다 (바꾸기 전 갇힘 확인과 같은 계산).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using NowKit;

namespace NetNow
{
    public sealed class Verdict { public bool Pass; public FwRule Rule; public string Why = ""; public int Profile; public bool Hidden; }
    public sealed class AskRow { public string Who = "", Key = ""; public IPAddress Ip; public int Port; public List<Verdict> By = new List<Verdict>(); }
    public sealed class Answer { public string Exe = "", Name = ""; public Dir Dir; public bool Udp; public List<int> Ports = new List<int>(); public bool Listening; public List<AskRow> Rows = new List<AskRow>(); public List<string> Notes = new List<string>(); public int Now; }

    public static class Ask
    {
        static readonly IPAddress Net = IPAddress.Parse("203.0.113.7"), Mesh = IPAddress.Parse("100.100.100.9");

        /// <summary>한 연결이 이 프로필에서 어떻게 되는지와 그렇게 정하는 규칙 (차단 → 허용 → 기본 동작)</summary>
        public static Verdict One(FwProfile p, List<FwRule> rules, Flow q, NetInfo net)
        {
            var v = new Verdict { Profile = p.Type }; string Nm(FwRule r) => Odd.Clean(r.Name);
            if (!p.Enabled) { v.Pass = true; v.Why = I18n.T("방화벽이 꺼져 있어 모두 지나감"); return v; }
            if (q.Dir == Dir.In && p.BlockAllInbound) { v.Why = I18n.T("'들어오는 연결 모두 차단'이 켜져 있음"); return v; }
            FwRule ok = null; foreach (var r in rules) if (Guard.Match(r, q, p.Type, net)) { if (!r.Allow) { v.Rule = r; v.Why = I18n.F("차단 규칙 '{0}'", Nm(r)); return v; } ok = ok ?? r; }
            if (ok != null) { v.Pass = true; v.Rule = ok; v.Why = I18n.F("허용 규칙 '{0}'", Nm(ok)); return v; }
            v.Pass = !(q.Dir == Dir.In ? p.InboundBlock : p.OutboundBlock); v.Why = v.Pass ? I18n.T("맞는 규칙이 없어 기본대로 허용") : I18n.T("맞는 규칙이 없어 기본대로 차단"); return v;
        }

        /// <summary>exe 가 비어 있으면 port 를 받고 있는 프로그램을 찾음. port 0 = 들어오는 길은 지금 받고 있는 포트, 나가는 길은 443</summary>
        public static Answer Of(string exe, int port, bool udp, Dir dir, IPAddress from, INowSource src, List<FwRule> rules = null, List<FwProfile> profs = null, List<PortEntry> ports = null)
        {
            exe = exe ?? ""; if (exe == "" && port == 0) throw new ArgumentException(I18n.T("프로그램이나 포트를 고르세요")); if (port < 0 || port > 65535) throw new ArgumentException(I18n.T("포트는 1 ~ 65535 입니다"));
            from = AddrMatch.Plain(from); if (from != null && (IPAddress.IsLoopback(from) || from.Equals(IPAddress.Any) || from.Equals(IPAddress.IPv6Any))) throw new ArgumentException(I18n.T("다른 기기의 주소를 적으세요"));
            rules = rules ?? src.Rules(); profs = profs ?? src.Profiles(); var net = src.Net(); var a = new Answer { Exe = exe, Dir = dir, Udp = udp };
            a.Now = (profs.FirstOrDefault(p => p.Current) ?? profs.FirstOrDefault(p => p.Type == net.Profile) ?? profs.First()).Type;
            bool system = false;
            if (dir == Dir.In)
            {
                var l = (ports ?? src.Ports()).Where(e => e.Listening && e.Proto.StartsWith("UDP") == udp && (port == 0 || e.LocalPort == port) && (exe == "" || string.Equals(e.Path, exe, StringComparison.OrdinalIgnoreCase))).ToList();
                var open = l.Where(e => !e.LoopbackOnly).ToList(); a.Listening = open.Count > 0;
                if (exe == "" && open.Count > 0) { var e = open.FirstOrDefault(x => x.Path != "") ?? open[0]; a.Exe = exe = e.Path; a.Name = Odd.Clean(e.Who); system = e.Pid == 4; }
                a.Ports = port > 0 ? new List<int> { port } : (open.Count > 0 ? open : l).Select(e => e.LocalPort).Distinct().OrderBy(x => x).Take(8).ToList();
                if (!a.Listening) a.Notes.Add(l.Count > 0 ? I18n.T("이 프로그램은 이 PC 안에서만 받고 있습니다(127.0.0.1). 방화벽이 열려 있어도 다른 기기는 접속할 수 없습니다.") : port > 0 ? I18n.F("지금 {0} {1} 포트를 받는 프로그램이 없습니다. 켜져 있을 때의 답입니다.", udp ? "UDP" : "TCP", port) : I18n.F("이 프로그램은 지금 {0} 포트를 받고 있지 않습니다. 켜져 있을 때의 답입니다.", udp ? "UDP" : "TCP"));
            }
            else a.Ports = new List<int> { port > 0 ? port : 443 };
            if (a.Ports.Count == 0) a.Ports.Add(0);   // 어느 포트인지 모름: 포트를 가리지 않는 규칙만 맞음
            if (a.Name == "") a.Name = exe != "" ? Odd.Clean(System.IO.Path.GetFileNameWithoutExtension(exe)) : (udp ? "UDP " : "TCP ") + port;
            var who = new List<(string, string, IPAddress)> { ("home", I18n.T("같은 네트워크의 기기"), Guard.Neighbour(net)), ("internet", I18n.T("인터넷"), Net), ("vpn", I18n.T("VPN 기기 (100.64 ~ 100.127)"), Mesh) }; if (from != null) who.Insert(0, ("ip", from.ToString(), from));
            var order = profs.OrderBy(p => p.Type == a.Now ? 0 : p.Type == 2 ? 1 : p.Type == 4 ? 2 : 3).ToList(); var hid = new Dictionary<FwRule, bool>();
            foreach (var (k, n, ip) in who) foreach (int pt in a.Ports)
            {
                var row = new AskRow { Key = k, Who = n, Ip = ip, Port = pt };
                foreach (var p in order)
                {
                    var v = One(p, rules, new Flow { Exe = system ? "" : exe, Udp = udp, Dir = dir, LocalPort = dir == Dir.In ? pt > 0 ? pt : 50000 : 50000, RemotePort = dir == Dir.In ? 50000 : pt, Remote = ip }, net);
                    if (v.Rule != null) { if (!hid.TryGetValue(v.Rule, out bool h)) hid[v.Rule] = h = src.Extras(v.Rule).Keys.Any(x => x != "EdgeTraversalOptions" && x != "EdgeTraversal"); v.Hidden = h; }
                    row.By.Add(v);
                }
                a.Rows.Add(row);
            }
            if (a.Rows.Any(r => r.By.Any(v => v.Hidden))) a.Notes.Add(I18n.T("정하는 규칙에 여기서 따지지 않는 조건(네트워크 종류 · 사용자 등)이 더 있어 답이 다를 수 있습니다."));
            if (dir == Dir.In && a.Rows.Any(r => r.Key == "internet" && r.By[0].Pass)) a.Notes.Add(I18n.T("인터넷에서 들어오려면 공유기에서도 이 포트를 이 PC 로 넘겨야 합니다."));
            a.Notes.Add(I18n.T("방화벽 규칙으로 계산한 답이며, 실제로 연결해 보지는 않았습니다. 회사 정책 · IPsec · 다른 보안 프로그램은 따지지 않습니다."));
            return a;
        }
        /// <summary>지금 네트워크에서의 한 문장</summary>
        public static string Sentence(Answer a)
        {
            bool H(string k) => a.Rows.Where(r => r.Key == k).Any(r => r.By[0].Pass); bool all = a.Rows.All(r => r.By[0].Pass), none = a.Rows.All(r => !r.By[0].Pass); string n = a.Name;
            if (a.Dir == Dir.Out) return all ? I18n.F("{0} 은(는) 지금 밖으로 나갈 수 있습니다.", n) : none ? I18n.F("{0} 은(는) 지금 밖으로 나가지 못합니다.", n) : H("internet") ? I18n.F("{0} 은(는) 지금 인터넷에 나갈 수 있지만, 막힌 곳도 있습니다.", n) : I18n.F("{0} 은(는) 지금 인터넷에 나가지 못하지만, 갈 수 있는 곳도 있습니다.", n);
            if (!none && !a.Listening) return I18n.F("{0} 은(는) 지금 다른 기기의 접속을 받고 있지 않습니다. 받는다면 아래와 같습니다.", n);
            return none ? I18n.F("지금은 다른 기기가 {0} 에 들어올 수 없습니다.", n) : H("internet") ? I18n.F("지금은 인터넷에서도 {0} 에 들어올 수 있습니다.", n) : H("home") ? I18n.F("지금은 같은 네트워크의 기기만 {0} 에 들어올 수 있습니다.", n) : I18n.F("지금은 아래에 '지나감'으로 보이는 곳에서만 {0} 에 들어올 수 있습니다.", n);
        }
    }
}
