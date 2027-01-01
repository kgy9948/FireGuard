// 규칙 점검: 이제 듣지 않거나 · 겹치거나 · 너무 넓은 규칙 찾기. 판 번호가 든 폴더로 옮겨 간 프로그램은 새 자리까지 찾아 준다.
//   (Discord 처럼 app-1.0.9 → app-1.0.10 으로 바뀌는 앱은 업데이트하면 막아 둔 규칙이 조용히 듣지 않게 된다)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NowKit;

namespace NetNow
{
    public sealed class Finding { public string Kind = "", Title = "", Text = "", FixText = ""; public FwRule Rule; public Change Fix; public int Level; public bool Pick; }

    /// <summary>판 번호가 든 폴더 (…\app-1.0.9\x.exe) 에서 더 새로운 같은 프로그램 찾기</summary>
    public static class Versions
    {
        static readonly Regex Num = new Regex(@"(?<![\d.])v?\d+(\.\d+)+(?![\d.])", RegexOptions.IgnoreCase);
        static int[] Parts(string s) { var m = Num.Match(s); return m.Success ? m.Value.TrimStart('v', 'V').Split('.').Select(x => int.TryParse(x, out int n) ? n : int.MaxValue).ToArray() : null; }
        static int Cmp(int[] a, int[] b) { for (int i = 0; i < Math.Max(a.Length, b.Length); i++) { int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0; if (x != y) return x.CompareTo(y); } return 0; }
        /// <summary>더 새 판 폴더에 있는 같은 이름의 프로그램 (없으면 null). 맨 안쪽의 판 번호 폴더부터 봄</summary>
        public static string Newer(string exe, Func<string, bool> there = null)
        {
            there = there ?? File.Exists; string[] p; try { p = (exe ?? "").Split('\\'); } catch { return null; } if (p.Length < 3 || exe.StartsWith(@"\\")) return null;
            for (int i = p.Length - 2; i >= 1; i--)
            {
                var v = Parts(p[i]); if (v == null) continue; string up = string.Join("\\", p.Take(i)) + "\\", rest = "\\" + string.Join("\\", p.Skip(i + 1)), like = Num.Replace(p[i], "*", 1); string best = null; var top = v;
                try { foreach (var d in Directory.EnumerateDirectories(up)) { string n = Path.GetFileName(d); var w = Parts(n); if (w == null || Cmp(w, top) <= 0 || !Num.Replace(n, "*", 1).Equals(like, StringComparison.OrdinalIgnoreCase) || !there(up + n + rest)) continue; best = up + n + rest; top = w; } } catch { }
                return best;
            }
            return null;
        }
        /// <summary>파일이 정말 없는지. 볼 수 없는 폴더 (권한) · 빠진 드라이브는 모르는 것으로 (null)</summary>
        public static bool? Missing(string exe, Func<string, bool> there)
        {
            try
            {
                if (there(exe)) return false; if (exe.Length < 4 || exe[1] != ':' || !new DriveInfo(exe.Substring(0, 1)).IsReady) return null;
                string d = Path.GetDirectoryName(exe), child = exe; while (d != null && !Directory.Exists(d)) { child = d; d = Path.GetDirectoryName(d); }
                if (d == null) return null; string n = Path.GetFileName(child); return Directory.EnumerateFileSystemEntries(d).All(x => !Path.GetFileName(x).Equals(n, StringComparison.OrdinalIgnoreCase)) ? true : (bool?)null;
            }
            catch { return null; }
        }
    }

    public static class Checkup
    {
        static bool Any(string s) => string.IsNullOrWhiteSpace(s) || s.Trim() == "*" || s.Trim().Equals("any", StringComparison.OrdinalIgnoreCase);
        static int Prof(FwRule r) => (r.Profiles & 7) == 0 ? 7 : r.Profiles & 7;
        static string Norm(string s) => string.Join(",", (s ?? "").Split(',').Select(x => x.Trim().ToLowerInvariant()).OrderBy(x => x, StringComparer.Ordinal));
        /// <summary>big 이 맞는 모든 경우에 small 도 들어 있는지 (보이는 조건만. 보이지 않는 조건은 부르는 쪽이 봄)</summary>
        internal static bool Covers(FwRule big, FwRule small) => big.Direction == small.Direction && (Prof(small) & ~Prof(big)) == 0 && string.IsNullOrEmpty(big.Package) && string.IsNullOrEmpty(small.Package)
            && (big.Protocol == 256 || big.Protocol == small.Protocol && (Any(big.LocalPorts) || Norm(big.LocalPorts) == Norm(small.LocalPorts)) && (Any(big.RemotePorts) || Norm(big.RemotePorts) == Norm(small.RemotePorts)))
            && (string.IsNullOrEmpty(big.App) || big.AppFull.Equals(small.AppFull, StringComparison.OrdinalIgnoreCase)) && (string.IsNullOrEmpty(big.Service) || big.Service.Equals(small.Service, StringComparison.OrdinalIgnoreCase))
            && (Any(big.RemoteAddresses) || RuleId.Addr(big.RemoteAddresses) == RuleId.Addr(small.RemoteAddresses)) && (Any(big.LocalAddresses) || RuleId.Addr(big.LocalAddresses) == RuleId.Addr(small.LocalAddresses));
        static bool File_(FwRule r) => !string.IsNullOrEmpty(r.App) && !r.App.Equals("System", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(r.Package);
        /// <summary>규칙을 새 자리로 옮긴 것 (자동으로 붙인 이름에 든 판 번호는 없으므로 이름은 그대로)</summary>
        static FwRule To(FwRule r, string exe) { var n = r.Clone(); n.Com = null; n.App = exe; return n; }
        static string Maker(string exe) { try { return Odd.Clean(FileVersionInfo.GetVersionInfo(exe).CompanyName ?? "").Trim(); } catch { return ""; } }

        /// <summary>새 판 폴더로 옮겨 가서 막아 둔 것이 듣지 않는 차단 규칙</summary>
        public static List<(FwRule rule, string to, bool gone)> Slipped(List<FwRule> rules, INowSource src, bool mineOnly)
        {
            var l = new List<(FwRule, string, bool)>();
            foreach (var r in rules.Where(r => r.Enabled && !r.Allow && File_(r) && (!mineOnly || r.Mine) && !Points.Passing(r)))
            {
                string to = Versions.Newer(r.AppFull, src.Exists); if (to == null) continue; var n = To(r, to);
                if (rules.Any(x => x.Enabled && !x.Allow && Covers(x, n))) continue; l.Add((r, to, Versions.Missing(r.AppFull, src.Exists) == true));
            }
            return l;
        }
        /// <summary>옛 자리가 없어졌으면 규칙을 옮기고, 아직 있으면 새 자리의 규칙을 하나 더 만듦</summary>
        static Change Follow(FwRule r, string to, bool gone) => gone ? Change.Update(r, To(r, to)) : Change.Add(To(r, to));

        public static List<Finding> Run(List<FwRule> rules, INowSource src)
        {
            var l = new List<Finding>(); var skip = new HashSet<FwRule>(); bool Win(FwRule r) => r.Group.StartsWith("@") || !string.IsNullOrEmpty(r.Package);
            // 1) 막아 둔 프로그램이 새 폴더로 옮겨 감
            foreach (var (r, to, gone) in Slipped(rules, src, false)) { skip.Add(r); l.Add(new Finding { Kind = "slipped", Level = 2, Pick = true, Rule = r, Title = I18n.T("차단이 듣지 않음"), Text = I18n.F("업데이트로 새 폴더에 옮겨 가서 막히지 않습니다: {0}", to), FixText = I18n.T("새 자리도 막기"), Fix = Follow(r, to, gone) }); }
            // 2) 프로그램 파일이 없음 (판마다 규칙이 쌓이는 앱: 새 자리에 이미 규칙이 있으면 옛것은 지우기만)
            var heading = new HashSet<string>();
            foreach (var r in rules.Where(r => File_(r) && !Win(r) && !skip.Contains(r) && !Points.Passing(r)))
            {
                if (Versions.Missing(r.AppFull, src.Exists) != true) continue; skip.Add(r); string to = r.Allow && r.Enabled ? Versions.Newer(r.AppFull, src.Exists) : null;
                if (to != null && !heading.Add(RuleId.Key(To(r, to)))) to = null; if (to != null && rules.Any(x => x.Enabled && x.Allow && !string.IsNullOrEmpty(x.App) && Covers(x, To(r, to)))) to = null;
                if (to != null) { string by = Maker(to); l.Add(new Finding { Kind = "moved", Level = 1, Rule = r, Title = I18n.T("허용이 듣지 않음"), Text = I18n.F("프로그램이 새 폴더로 옮겨 갔습니다: {0}", to) + " " + (by == "" ? I18n.T("(만든이 적혀 있지 않음)") : I18n.F("(파일에 적힌 만든이: {0})", by)), FixText = I18n.T("새 자리로 옮기기"), Fix = Follow(r, to, true) }); }
                else l.Add(new Finding { Kind = "gone", Level = 1, Pick = true, Rule = r, Title = I18n.T("프로그램이 없음"), Text = r.AppFull, FixText = I18n.T("지우기"), Fix = Change.Remove(r) });
            }
            // 3) 똑같은 규칙이 여럿
            foreach (var g in rules.Where(r => !Win(r) && !skip.Contains(r) && !Points.Passing(r)).GroupBy(r => RuleId.Key(r) + r.Enabled).Where(g => g.Count() > 1))
                foreach (var r in g.Skip(1)) { skip.Add(r); l.Add(new Finding { Kind = "same", Level = 0, Pick = true, Rule = r, Title = I18n.T("똑같은 규칙이 또 있음"), Text = I18n.F("같은 규칙 {0}개 가운데 하나만 있으면 됩니다.", g.Count()), FixText = I18n.T("지우기"), Fix = Change.Remove(r) }); }
            // 4) 차단 규칙에 가려 한 번도 듣지 않는 허용
            var blocks = rules.Where(r => r.Enabled && !r.Allow && !Points.Passing(r)).ToList();
            foreach (var r in rules.Where(r => r.Enabled && r.Allow && !Win(r) && !skip.Contains(r) && !Points.Passing(r)))
                if (blocks.FirstOrDefault(b => Covers(b, r) && src.Extras(b).Count == 0) is FwRule b0) { skip.Add(r); l.Add(new Finding { Kind = "never", Level = 1, Rule = r, Title = I18n.T("허용해도 막힘"), Text = I18n.F("차단 규칙 '{0}' 이(가) 늘 이깁니다.", Odd.Clean(b0.Name)), FixText = I18n.T("허용 규칙 끄기"), Fix = Change.Enable(r, false) }); }
            // 5) 모든 프로그램 · 모든 포트를 누구에게나
            foreach (var r in rules.Where(r => r.Enabled && r.Allow && r.Direction == Dir.In && !Win(r) && !skip.Contains(r) && string.IsNullOrEmpty(r.App) && string.IsNullOrEmpty(r.Service) && r.Protocol != 1 && r.Protocol != 58 && (r.Protocol == 256 || (r.Protocol == 6 || r.Protocol == 17) && Any(r.LocalPorts)) && Any(r.RemoteAddresses) && Any(r.LocalAddresses) && Any(r.RemotePorts) && !Points.Passing(r)))
                if (src.Extras(r).Count == 0) l.Add(new Finding { Kind = "wide", Level = 2, Rule = r, Title = I18n.T("너무 넓음"), Text = I18n.T("모든 프로그램의 모든 포트에 누구나 접속할 수 있습니다."), FixText = I18n.T("끄기"), Fix = Change.Enable(r, false) });
            return l.OrderByDescending(x => x.Level).ToList();
        }

        /// <summary>설정 '차단이 새 폴더를 따라가기': 더 닫기만 하는 일이라 묻지 않고 함. 원격 접속이 끊길 만하면 하지 않음. 따라간 프로그램 이름</summary>
        public const string FollowKey = "block.follow";
        public static List<string> AutoFollow(INowSource src)
        {
            var done = new List<string>(); var rules = src.Rules(); var l = Slipped(rules, src, true); if (l.Count == 0) return done;
            foreach (var g in l.GroupBy(x => x.to, StringComparer.OrdinalIgnoreCase))
            {
                var set = new ChangeSet { By = "auto", Title = I18n.F("차단이 새 폴더를 따라감: {0}", Odd.Clean(Path.GetFileName(g.Key))) }.Do(g.Select(x => Follow(x.rule, x.to, x.gone)));
                if (Guard.Danger(Guard.Check(set, src))) { Kit.Log("차단 따라가기 건너뜀 (원격 접속): " + g.Key); continue; }
                if (Changes.Commit(set, src)) done.Add(Path.GetFileName(g.Key));
            }
            return done;
        }
    }

    /// <summary>화면 · 명령줄 · CSV 에 보일 이름: 글 방향을 뒤집거나 보이지 않는 글자를 눈에 띄게 (exe.gnp 처럼 속이는 파일 이름)</summary>
    public static class Odd
    {
        static bool Bad(char c) => c < ' ' || c >= '\u007f' && c <= '\u009f' || c >= '\u200b' && c <= '\u200f' || c >= '\u2028' && c <= '\u202e' || c >= '\u2060' && c <= '\u2069' || c == '\ufeff' || c == '\u061c';
        public static string Clean(string s) { if (string.IsNullOrEmpty(s)) return s ?? ""; for (int i = 0; i < s.Length; i++) if (Bad(s[i])) { var b = s.ToCharArray(); for (; i < b.Length; i++) if (Bad(b[i])) b[i] = '\ufffd'; return new string(b); } return s; }
    }
}
