// 시험 삼아 바꾸기: 정한 시간 안에 '그대로 둠'이라고 하지 않으면 저절로 처음대로.
//   되돌리는 일을 FireGuard 에만 맡기지 않는다. 바꾸기 전에 Windows 작업(SYSTEM 이 netsh 로 이 묶음만 되돌림)을 먼저 걸어 둔다.
//   → 바꾼 탓에 원격 접속이 끊기고 FireGuard 까지 꺼져도, 시각이 되거나 PC 를 다시 시작하면 길이 다시 열린다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NowKit;

namespace NetNow
{
    /// <summary>한 묶음을 되돌리는 netsh 명령. 다른 규칙까지 건드리게 되거나 정확히 적을 수 없으면 만들지 않음 (Whole = false)</summary>
    public static class NetshBack
    {
        static bool Same(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);
        /// <summary>규칙 이름: 이름 전체를 뜻하는 all 과, 이름=값 모양을 헷갈리게 하는 = 는 쓰지 않음</summary>
        internal static bool Name(string s) => TempAllow.Plain(s) && !s.Trim().Equals("all", StringComparison.OrdinalIgnoreCase) && s.IndexOf('=') < 0 && s == s.Trim();
        static string D(Dir d) => d == Dir.In ? "in" : "out";

        /// <summary>규칙을 가리키는 말. bad 에 맞는 다른 규칙까지 잡히면 null</summary>
        static string Pick(FwRule r, List<FwRule> others, Func<FwRule, bool> bad)
        {
            if (!Name(r.Name)) return null; string t = $"name=\"{r.Name}\" dir={D(r.Direction)}";
            var hit = others.Where(x => Same(x.Name.Trim(), r.Name) && x.Direction == r.Direction && bad(x)).ToList(); if (hit.Count == 0) return t;
            string app = Fw.Expand(r.App); if (app != "" && TempAllow.Plain(app)) { t += $" program=\"{app}\""; hit = hit.Where(x => Same(x.AppFull, app)).ToList(); if (hit.Count == 0) return t; }
            if (r.Protocol == 6 || r.Protocol == 17) { t += " protocol=" + (r.Protocol == 6 ? "tcp" : "udp"); hit = hit.Where(x => x.Protocol == r.Protocol).ToList(); if (hit.Count == 0) return t; }
            return null;
        }
        static string Ports(string s) { if (string.IsNullOrWhiteSpace(s) || s.Trim() == "*") return "any"; s = s.Replace(" ", ""); return Regex.IsMatch(s, @"^\d{1,5}(-\d{1,5})?(,\d{1,5}(-\d{1,5})?)*\z") ? s : Same(s, "RPC") || Same(s, "RPC-EPMap") ? s : null; }
        static string Addrs(string s) { if (string.IsNullOrWhiteSpace(s) || s.Trim() == "*") return "any"; s = s.Replace(" ", ""); return s.Split(',').All(x => Regex.IsMatch(x, @"^(?i:localsubnet|dns|dhcp|wins|defaultgateway|[0-9a-f.:]+(/[0-9.]+)?|[0-9a-f.:]+-[0-9a-f.:]+)\z")) ? s : null; }
        static string Prof(int p) { p &= 7; return p == 7 || p == 0 ? "any" : string.Join(",", new[] { (p & 1) != 0 ? "domain" : null, (p & 2) != 0 ? "private" : null, (p & 4) != 0 ? "public" : null }.Where(x => x != null)); }
        static string Proto(int p) => p == 6 ? "tcp" : p == 17 ? "udp" : p == 256 ? "any" : p.ToString();
        static string Conds(FwRule r)
        {
            string lp = Ports(r.LocalPorts), rp = Ports(r.RemotePorts), la = Addrs(r.LocalAddresses), ra = Addrs(r.RemoteAddresses); if (lp == null || rp == null || la == null || ra == null) return null;
            return $"protocol={Proto(r.Protocol)}" + (r.Protocol == 6 || r.Protocol == 17 ? $" localport={lp} remoteport={rp}" : "") + $" localip={la} remoteip={ra} profile={Prof(r.Profiles)}";
        }

        /// <summary>rules · profs = 바꾸기 전의 것, hidden = 지울 규칙에 목록에 안 보이는 조건이 있는지</summary>
        public static List<string> Commands(ChangeSet set, List<FwRule> rules, List<FwProfile> profs, Func<FwRule, bool> hidden, out bool whole)
        {
            var l = new List<string>(); whole = true; const string A = "advfirewall firewall ";
            foreach (var c in Enumerable.Reverse(set.Items))
            {
                string cmd = null; var live = c.Before == null ? null : RuleId.Find(rules, c.Before); var others = rules.Where(x => !ReferenceEquals(x, live)).ToList();
                switch (c.Kind)
                {
                    case "add": if (Pick(c.After, others, x => true) is string p) cmd = A + "delete rule " + p; break;
                    case "disable": if (Pick(c.Before, others, x => !x.Enabled) is string q) cmd = A + "set rule " + q + " new enable=yes"; break;
                    case "enable": if (Pick(c.Before, others, x => x.Enabled) is string q2) cmd = A + "set rule " + q2 + " new enable=no"; break;
                    case "remove":
                    {
                        var r = c.Before; string app = Fw.Expand(r.App); if (!Name(r.Name) || !string.IsNullOrEmpty(r.Package) || app != "" && !TempAllow.Plain(app) || !string.IsNullOrEmpty(r.Service) && !Regex.IsMatch(r.Service, @"^[\w.\-]{1,80}\z") || hidden(r) || !(Conds(r) is string k)) break;
                        cmd = A + $"add rule name=\"{r.Name}\" dir={D(r.Direction)} action={(r.Allow ? "allow" : "block")}" + (app != "" ? $" program=\"{app}\"" : "") + (string.IsNullOrEmpty(r.Service) ? "" : " service=" + r.Service) + $" enable={(r.Enabled ? "yes" : "no")} " + k; break;
                    }
                    case "update":
                    {
                        FwRule b = c.Before, a = c.After; string bapp = Fw.Expand(b.App), aapp = Fw.Expand(a.App), k = Conds(b);
                        if (k == null || !Name(b.Name) || !Same(b.Service, a.Service) || (bapp == "") != (aapp == "") || bapp != "" && !TempAllow.Plain(bapp) || !(Pick(a, others, x => true) is string w)) break;
                        cmd = A + "set rule " + w + " new" + (b.Name != a.Name ? $" name=\"{b.Name}\"" : "") + (b.Direction != a.Direction ? " dir=" + D(b.Direction) : "") + (Same(bapp, aapp) ? "" : $" program=\"{bapp}\"") + $" action={(b.Allow ? "allow" : "block")} enable={(b.Enabled ? "yes" : "no")} " + k; break;
                    }
                    case "profile": cmd = "advfirewall set " + P(c.Profile) + " state " + (c.Was ? "on" : "off"); break;
                    case "default": { var p0 = profs.FirstOrDefault(x => x.Type == c.Profile); if (p0 != null) cmd = "advfirewall set " + P(c.Profile) + " firewallpolicy " + (p0.BlockAllInbound ? "blockinboundalways" : p0.InboundBlock ? "blockinbound" : "allowinbound") + "," + (p0.OutboundBlock ? "blockoutbound" : "allowoutbound"); break; }
                }
                if (cmd == null || cmd.IndexOfAny(new[] { '%', '|', '<', '>', '\r', '\n' }) >= 0) whole = false; else if (!l.Contains(cmd)) l.Add(cmd);
            }
            return l;
        }
        static string P(int t) => t == 1 ? "domainprofile" : t == 2 ? "privateprofile" : "publicprofile";
    }

    /// <summary>지금 시험 중인 바꾸기 (한 번에 하나)</summary>
    public sealed class Trial { public ChangeSet Set; public DateTime Since, Until; public bool Fused; public string Title => Set.Title; }

    public static class Trials
    {
        const string Safe = "trial"; public const int Sec = 30, MaxSec = 2 * 3600;
        static string FuseId(string id) => "trial " + id;

        /// <summary>관리자만 쓸 수 있는 곳에 묶음을 통째로 적어 둠. 기록 파일은 보통 프로그램도 고칠 수 있어, 묻지 않고 되돌릴 때는 읽지 않음</summary>
        public static Trial Now(INowSource src)
        {
            var o = DataFile.Json(src.GetSafe(Safe)); var set = ChangeSet.FromObj(MiniJson.Get(o, "set")); if (set == null) return null;
            return new Trial { Set = set, Since = TempAllow.T(MiniJson.Str(o, "since")), Until = TempAllow.T(MiniJson.Str(o, "until")), Fused = MiniJson.Bool(o, false, "fused") };
        }
        static void Note(Trial t, INowSource src) => src.SetSafe(Safe, MiniJson.Write(MiniJson.O("since", t.Since.ToString("o"), "until", t.Until.ToString("o"), "fused", t.Fused, "set", t.Set.ToObj())));

        /// <summary>FireGuard 가 꺼져 있어도 Windows 가 이 묶음을 정확히 되돌릴 수 있는지</summary>
        public static bool CanFuse(ChangeSet set, INowSource src, List<FwRule> rules = null) { try { rules = rules ?? src.Rules(); NetshBack.Commands(set, rules, src.Profiles(), r => Hidden(r, rules, src), out bool w); return w; } catch { return false; } }
        static bool Hidden(FwRule r, List<FwRule> rules, INowSource src) { var live = RuleId.Find(rules, r); return live == null || src.Extras(live).Count > 0; }

        /// <summary>바꾸고 sec 초 기다림. 1분이 넘는 시험은 Windows 가 되돌릴 수 있는 것만. 바꿀 것이 없으면 false</summary>
        public static bool Start(ChangeSet set, INowSource src, Action run = null, int sec = Sec)
        {
            if (sec < 5 || sec > MaxSec) throw new ArgumentException(I18n.T("시험은 2시간까지 됩니다"));
            if (Now(src) is Trial old) throw new InvalidOperationException(I18n.F("먼저 시험 중인 '{0}' 을(를) 그대로 둘지 되돌릴지 정하세요.", old.Title));
            if (set.Id == "") set.Id = Changes.NewId(); var rules = src.Rules(); var profs = src.Profiles(); Changes.Prune(set, rules, profs); if (set.Items.Count == 0) return false;
            var t = new Trial { Set = set, Since = Clock.Now, Until = Clock.Now.AddSeconds(sec) }; var cmds = NetshBack.Commands(set, rules, profs, r => Hidden(r, rules, src), out t.Fused);
            // 앱이 먼저 되돌릴 틈을 두고 Windows 가 뒤이어
            if (cmds.Count > 0) try { src.FuseSet(FuseId(set.Id), t.Until.AddSeconds(Math.Max(20, Math.Min(60, sec / 10))), cmds, true); } catch (Exception ex) { t.Fused = false; Kit.Log("되돌릴 Windows 작업을 만들지 못함: " + ex.GetBaseException().Message); }
            if (!t.Fused && sec > 60) { Clear(src, set.Id); throw new InvalidOperationException(I18n.T("FireGuard 가 꺼졌을 때 Windows 가 정확히 되돌릴 수 없는 바꾸기라서, 오래 시험할 수 없습니다.")); }
            try
            {
                Note(t, src); if (run != null) run(); else if (!Changes.Commit(set, src)) { Clear(src, set.Id); return false; }
                Note(t, src); return true;   // 지운 규칙의 나머지 조건까지 담아 다시 적음
            }
            catch { Clear(src, set.Id); throw; }
        }
        static void Clear(INowSource src, string id) { src.SetSafe(Safe, null); try { src.FuseClear(FuseId(id)); } catch (Exception ex) { Kit.Log("되돌리기 작업 치우기 실패: " + ex.GetBaseException().Message); } }

        /// <summary>그대로 둠. Windows 작업을 먼저 치우고, 못 치우면 시험을 끝낸 것으로 하지 않음 (나중에 Windows 가 되돌려 버리므로)</summary>
        public static string Keep(INowSource src)
        {
            var t = Now(src); if (t == null) { src.SetSafe(Safe, null); return null; }
            src.FuseClear(FuseId(t.Set.Id)); src.SetSafe(Safe, null); Kit.Log("시험 끝, 그대로 둠: " + t.Title); return t.Title;
        }
        /// <summary>지금 되돌림</summary>
        public static string Undo(INowSource src, string by = "app") { var t = Now(src); if (t == null) return null; Changes.Undo(t.Set, src, by); Clear(src, t.Set.Id); return t.Title; }
        /// <summary>대답을 못 받은 채 시간이 지났거나 그 사이에 PC 를 다시 시작했으면 되돌림 (앱이 꺼졌다가 다시 켜진 때도). 되돌린 제목</summary>
        public static string Sweep(INowSource src, bool now = false)
        {
            var t = Now(src); if (t == null) return null;
            if (!now && Clock.Now < t.Until.AddSeconds(5) && Clock.Now >= t.Since.AddMinutes(-5) && t.Until - t.Since <= TimeSpan.FromSeconds(MaxSec + 60) && Clock.Boot() <= t.Since.AddMinutes(1)) return null;
            return Undo(src, "auto");
        }
    }
}
