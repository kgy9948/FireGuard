// 되돌아갈 지점: FireGuard 가 방화벽을 바꾸기 전마다 규칙 · 프로필을 통째로 남겨 두고, 지금과 비교해 고른 것만 그때대로 돌림.
// 밖에서 바뀐 규칙: 설치 프로그램 · Windows · 다른 도구가 만들거나 고친 규칙을 마지막으로 본 모습과 비교해 찾음.
//   파일은 데이터 폴더에 두지만 지문(SHA-256)은 관리자만 쓸 수 있는 곳에 둔다. 다른 프로그램이 고친 지점은 쓰지 않는다.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NowKit;

namespace NetNow
{
    public sealed class WayBack { public string Id = "", Title = "", Kind = "", Hash = "", Print = ""; public DateTime Time; public int Rules; }   // Kind: first · auto · hand
    public sealed class Snap { public List<FwRule> Rules = new List<FwRule>(); public List<FwProfile> Profs = new List<FwProfile>(); }

    public static class Points
    {
        const string Safe = "points", Seen = "seen"; public const int Auto = 15, Hand = 10;
        static string FileOf(string id) => Path.Combine("points", id + ".dat");

        /// <summary>FireGuard 가 잠깐 걸어 둔 규칙은 어느 쪽 비교에서도 뺌 (스스로 사라질 것이므로)</summary>
        internal static bool Passing(FwRule r) { string d = r.Description ?? ""; return r.Name.StartsWith("FireGuard-delete-", StringComparison.Ordinal) || r.Mine && (d.StartsWith(TempAllow.Tag, StringComparison.Ordinal) || d.StartsWith(Situations.Tag, StringComparison.Ordinal) || TempBlock.Until(r) != null); }
        static string Sha(string s) { using (var h = SHA256.Create()) return string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(s)).Select(b => b.ToString("x2"))); }
        /// <summary>규칙 · 프로필의 지문. 순서나 적는 법이 달라도 내용이 같으면 같음</summary>
        internal static string Print(Snap s) => Sha(string.Join("\n", s.Rules.Where(r => !Passing(r)).Select(r => RuleId.Key(r) + (r.Enabled ? "|1" : "|0")).OrderBy(x => x, StringComparer.Ordinal)) + "\n" + string.Join("", s.Profs.OrderBy(p => p.Type).Select(p => p.Type + "" + p.Enabled + p.InboundBlock + p.OutboundBlock)));

        static string Pack(Snap s)
        {
            string j = MiniJson.Write(MiniJson.O("rules", s.Rules.Select(r => (object)RuleIo.ToObj(r)).ToList(), "profiles", s.Profs.Select(p => (object)MiniJson.O("type", (double)p.Type, "on", p.Enabled, "in", p.InboundBlock, "out", p.OutboundBlock)).ToList()));
            using (var m = new MemoryStream()) { using (var z = new GZipStream(m, CompressionLevel.Optimal, true)) { var b = Encoding.UTF8.GetBytes(j); z.Write(b, 0, b.Length); } return Convert.ToBase64String(m.ToArray()); }
        }
        static Snap Unpack(string text)
        {
            object o; using (var z = new GZipStream(new MemoryStream(Convert.FromBase64String(text)), CompressionMode.Decompress)) using (var r = new StreamReader(z, Encoding.UTF8)) o = MiniJson.Parse(r.ReadToEnd());
            return new Snap
            {
                Rules = (MiniJson.Arr(MiniJson.Get(o, "rules")) ?? new List<object>()).Select(RuleIo.FromObj).Where(r => r != null).ToList(),
                Profs = (MiniJson.Arr(MiniJson.Get(o, "profiles")) ?? new List<object>()).Select(p => new FwProfile { Type = (int)MiniJson.Num(p, 0, "type"), Enabled = MiniJson.Bool(p, true, "on"), InboundBlock = MiniJson.Bool(p, true, "in"), OutboundBlock = MiniJson.Bool(p, false, "out") }).Where(p => Fw.ProfileTypes.Contains(p.Type)).ToList(),
            };
        }
        /// <summary>지금 모습 (보이지 않는 조건까지)</summary>
        static Snap Take(INowSource src, List<FwRule> rules = null, List<FwProfile> profs = null)
        {
            var s = new Snap { Profs = profs ?? src.Profiles() };
            foreach (var r in rules ?? src.Rules()) { if (Passing(r)) continue; var c = r.Clone(); c.Extra = src.Extras(r); c.Com = null; s.Rules.Add(c); }
            return s;
        }

        // ── 지점 ──
        public static List<WayBack> List(INowSource src) => (MiniJson.Arr(DataFile.Json(src.GetSafe(Safe))) ?? new List<object>()).Select(o => new WayBack { Id = MiniJson.Str(o, "id") ?? "", Title = MiniJson.Str(o, "title") ?? "", Kind = MiniJson.Str(o, "kind") ?? "", Hash = MiniJson.Str(o, "hash") ?? "", Print = MiniJson.Str(o, "print") ?? "", Time = TempAllow.T(MiniJson.Str(o, "time")), Rules = (int)MiniJson.Num(o, 0, "rules") })
            .Where(p => p.Id != "" && p.Id.All(char.IsLetterOrDigit)).ToList();
        static void Store(List<WayBack> l, INowSource src) => src.SetSafe(Safe, l.Count == 0 ? null : MiniJson.Write(l.Select(p => (object)MiniJson.O("id", p.Id, "title", p.Title, "kind", p.Kind, "hash", p.Hash, "print", p.Print, "time", p.Time.ToString("o"), "rules", (double)p.Rules)).ToList()));

        /// <summary>지점 남기기. 바로 앞 지점과 내용이 같으면 저절로 남기는 것은 건너뜀 (그때는 null)</summary>
        public static WayBack Make(INowSource src, string title, bool hand, List<FwRule> rules = null, List<FwProfile> profs = null)
        {
            var l = List(src); var quick = new Snap { Rules = rules ?? src.Rules(), Profs = profs ?? src.Profiles() }; string print = Print(quick);
            if (!hand && l.Count > 0 && l.Last().Print == print) return null;
            var s = Take(src, quick.Rules, quick.Profs); string text = Pack(s);
            var p = new WayBack { Id = Changes.NewId(), Title = title.Length > 80 ? title.Substring(0, 80) : title, Kind = l.All(x => x.Kind != "first") ? "first" : hand ? "hand" : "auto", Hash = Sha(text), Print = print, Time = Clock.Now, Rules = s.Rules.Count };
            src.Save(FileOf(p.Id), text); l.Add(p);
            foreach (var old in l.Where(x => x.Kind == "auto").Reverse().Skip(Auto).Concat(l.Where(x => x.Kind == "hand").Reverse().Skip(Hand)).ToList()) { l.Remove(old); src.Save(FileOf(old.Id), null); }
            Store(l, src); return p;
        }
        /// <summary>바꾸기 직전에 (Changes.Commit 이 부름). 못 남겨도 바꾸기는 막지 않음: 되돌리는 일까지 막히면 안 되므로</summary>
        internal static void Before(ChangeSet set, List<FwRule> rules, INowSource src)
        {
            if (set.By == "auto") return;
            try { Make(src, set.Title, false, rules); } catch (Exception ex) { Kit.Log("되돌아갈 지점을 남기지 못함: " + ex.GetBaseException().Message); }
        }
        public static void Delete(string id, INowSource src) { var l = List(src); if (l.RemoveAll(p => p.Id == id) == 0) return; Store(l, src); src.Save(FileOf(id), null); }
        public static void DeleteAll(INowSource src) { foreach (var p in List(src)) src.Save(FileOf(p.Id), null); src.SetSafe(Safe, null); src.Save(FileOf(Seen), null); src.SetSafe(Seen, null); }
        public static Snap Load(WayBack p, INowSource src) => Open(p.Id, p.Hash, src);
        static Snap Open(string id, string hash, INowSource src)
        {
            string t = src.Load(FileOf(id)); if (t == null) throw new FileNotFoundException(I18n.T("이 지점의 파일이 없습니다."));
            if (Sha(t) != hash) throw new InvalidDataException(I18n.T("FireGuard 가 적은 뒤에 파일이 바뀌어 이 지점은 쓰지 않습니다."));
            return Unpack(t);
        }

        // ── 비교 ──
        /// <summary>from 을 to 로 만드는 일들. 같은 규칙이 여럿이면 수까지 맞춤</summary>
        public static List<Change> Diff(Snap from, Snap to)
        {
            var l = new List<Change>(); List<FwRule> Live(Snap s) => s.Rules.Where(r => !Passing(r)).ToList();
            var a = Live(from).GroupBy(RuleId.Key).ToDictionary(g => g.Key, g => g.ToList()); var gone = new List<FwRule>(); var fresh = new List<FwRule>();
            foreach (var g in Live(to).GroupBy(RuleId.Key))
            {
                var want = g.OrderByDescending(r => r.Enabled).ToList(); if (!a.TryGetValue(g.Key, out var have)) { fresh.AddRange(want); continue; } a.Remove(g.Key);
                have = have.OrderByDescending(r => r.Enabled).ToList(); int n = Math.Min(want.Count, have.Count);
                for (int i = 0; i < n; i++) if (want[i].Enabled != have[i].Enabled) l.Add(Change.Enable(have[i], want[i].Enabled));
                gone.AddRange(have.Skip(n)); fresh.AddRange(want.Skip(n));
            }
            gone.AddRange(a.Values.SelectMany(x => x));
            // 이름 · 방향이 같은 하나가 사라지고 하나가 생겼으면 고친 것
            string N(FwRule r) => r.Name + "|" + r.Direction + "|" + r.Package; var fn = fresh.GroupBy(N).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
            foreach (var g in gone.GroupBy(N).Where(g => g.Count() == 1).ToList()) if (g.First().Package == "" && fn.TryGetValue(g.Key, out var now)) { l.Add(Change.Update(g.First(), now)); gone.Remove(g.First()); fresh.Remove(now); }
            l.AddRange(gone.Select(Change.Remove)); l.AddRange(fresh.Select(Change.Add));
            foreach (var p in to.Profs) if (from.Profs.FirstOrDefault(x => x.Type == p.Type) is FwProfile q)
                { if (p.Enabled != q.Enabled) l.Add(Change.Prof(q, p.Enabled)); if (p.InboundBlock != q.InboundBlock) l.Add(Change.Default(q, Dir.In, p.InboundBlock)); if (p.OutboundBlock != q.OutboundBlock) l.Add(Change.Default(q, Dir.Out, p.OutboundBlock)); }
            return l;
        }
        static FwRule Of(Change c) => c.After ?? c.Before;
        /// <summary>스토어 앱 규칙: 앱을 깔고 지울 때 Windows 가 스스로 만들고 지움</summary>
        public static bool ByWindows(Change c) => Of(c) is FwRule r && (!string.IsNullOrEmpty(r.Package) || r.Group.StartsWith("@") && c.Kind != "enable" && c.Kind != "disable");

        public static List<Change> PlanBack(WayBack p, INowSource src) => Diff(new Snap { Rules = src.Rules(), Profs = src.Profiles() }, Load(p, src));

        // ── 밖에서 바뀐 규칙 ──
        static void See(Snap s, INowSource src) { string text = Pack(s); src.Save(FileOf(Seen), text); src.SetSafe(Seen, Sha(text) + "|" + Print(s) + "|" + Clock.Now.ToString("o")); }
        public static DateTime SeenAt(INowSource src) { var v = src.GetSafe(Seen).Split('|'); return v.Length == 3 ? TempAllow.T(v[2]) : DateTime.MinValue; }
        /// <summary>마지막으로 본 뒤 FireGuard 밖에서 바뀐 것 (처음이면 지금을 기준으로 삼고 빈 목록). 스토어 앱 규칙은 뺌</summary>
        public static List<Change> Outside(INowSource src)
        {
            var v = src.GetSafe(Seen).Split('|'); var now = new Snap { Rules = src.Rules(), Profs = src.Profiles() };
            if (v.Length == 3 && v[1] == Print(now)) return new List<Change>();
            Snap old = null; if (v.Length == 3) try { old = Open(Seen, v[0], src); } catch (Exception ex) { Kit.Log("마지막으로 본 규칙을 읽지 못해 지금을 기준으로 삼음: " + ex.Message); }
            if (old == null) { if (src.CanEdit) See(Take(src, now.Rules, now.Profs), src); return new List<Change>(); }
            return Diff(old, now).Where(c => string.IsNullOrEmpty(Of(c)?.Package)).ToList();
        }
        /// <summary>'모두 알겠음': 지금 모습을 기준으로</summary>
        public static void Accept(INowSource src) => See(Take(src), src);
        /// <summary>FireGuard 스스로 바꾼 것은 기준에도 그대로 넣음 (다른 것이 바꾼 것은 남아서 계속 보임)</summary>
        internal static void Own(IEnumerable<Change> done, INowSource src)
        {
            try
            {
                var v = src.GetSafe(Seen).Split('|'); if (v.Length != 3) return; var old = Open(Seen, v[0], src); var items = done.Where(c => c.After == null || !Passing(c.After)).ToList(); if (items.Count == 0) return;
                var (r, p) = Guard.After(new ChangeSet().Do(items), old.Rules, old.Profs); var s = new Snap { Rules = r.Select(x => { var c = x.Clone(); c.Com = null; return c; }).ToList(), Profs = p };
                if (Print(s) != v[1]) { string text = Pack(s); src.Save(FileOf(Seen), text); src.SetSafe(Seen, Sha(text) + "|" + Print(s) + "|" + v[2]); }
            }
            catch (Exception ex) { Kit.Log("본 규칙 적기 실패: " + ex.GetBaseException().Message); }
        }
    }
}
