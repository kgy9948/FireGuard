// 길 묻기 화면 · 규칙 지킴이 카드 (밖에서 바뀐 규칙 · 규칙 점검 · 되돌아갈 지점 · 끊기면 안 되는 프로그램) · 시험 중인 바꾸기
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace NetNow
{
    public sealed partial class MainForm
    {
        static string ProfName(int t) => Fw.ProfileName(t);
        static string Base(string path) { try { return Odd.Clean(Path.GetFileNameWithoutExtension(path)); } catch { return Odd.Clean(path); } }

        // ═══════════ 길 묻기 ═══════════
        static (string exe, int port, bool udp, int dir)? _askFirst;      // 다른 화면에서 '길 묻기'로 넘어올 때
        void AskAbout(string exe, int port, bool udp, Dir d) { _askFirst = (exe, port, udp, d == Dir.In ? 0 : 1); ShowPage("ask"); }

        Control BuildAsk()
        {
            var ps = Profiles_(); int cur = ps.FirstOrDefault(p => p.Current)?.Type ?? 2; var order = ps.OrderBy(p => p.Type == cur ? 0 : p.Type == 2 ? 1 : p.Type == 4 ? 2 : 3).ToList();
            var list = new TList { Sortable = false }; list.Col("누가", 220).Col("포트", 56); foreach (var p in order.Take(1)) list.Col(I18n.F("{0} (지금)", p.Name), 110);
            list.Col("무엇이 정하나 (지금 네트워크)", 290); foreach (var p in order.Skip(1)) list.Col(p.Name, 100);
            var page = ListPage("길 묻기", "이 프로그램에 다른 기기가 들어올 수 있는지 · 나갈 수 있는지, 어느 규칙이 그렇게 정하는지 답합니다.", list, out var tools, out var status);
            var dir = new TSegment(I18n.T("들어오는"), I18n.T("나가는")); var prog = new TCombo(250, I18n.T("읽는 중…")); var port = new TInput(76); port.Box.MaxLength = 5; var udp = new TCheck("UDP"); var ip = new TInput(150); ip.Box.MaxLength = 45;
            port.Box.AccessibleName = I18n.T("포트"); ip.Box.AccessibleName = I18n.T("상대 주소"); prog.AccessibleName = I18n.T("프로그램");
            var see = Btn("정하는 규칙 보기"); var brief = Btn("잠깐만 허용"); var block = Btn("이 프로그램 차단");
            Label Cap(string s) { var l = L.Text(s, true); l.Margin = new Padding(T.Dpi(4), T.Dpi(8), T.Dpi(6), 0); return l; }
            tools.Controls.AddRange(new Control[] { dir, prog, L.Row(Cap("포트"), port, udp), L.Row(Cap("상대 주소"), ip), see, brief, block });
            var say = new Label { AutoSize = true, UseMnemonic = false, Font = T.Cur.Bold, ForeColor = T.Cur.Text, BackColor = T.Cur.Window, Margin = new Padding(0, 0, 0, T.Dpi(4)) }; var more = L.Text("", true, 1000); more.Margin = new Padding(0, 0, 0, T.Dpi(10));
            var head = (FlowLayoutPanel)tools.Parent; head.Controls.Add(say); head.Controls.Add(more); void Wide() { int w = Math.Max(200, page.ClientSize.Width - page.Padding.Horizontal); say.MaximumSize = more.MaximumSize = new Size(w, 0); } page.Resize += (s, e) => Wide(); Wide();
            List<FwRule> rules = null; List<PortEntry> ports = null; var exes = new List<string>(); Answer ans = null; bool fill = false;
            void Names()
            {
                fill = true; string keep = prog.SelectedIndex > 0 && prog.SelectedIndex < exes.Count ? exes[prog.SelectedIndex] : null; prog.Items.Clear(); prog.Items.Add(I18n.T("포트만으로 묻기")); foreach (var e in exes.Skip(1)) prog.Items.Add(Base(e)); prog.Items.Add(I18n.T("찾아보기…"));
                prog.SelectedIndex = keep == null ? Math.Min(1, exes.Count - 1) : Math.Max(0, exes.IndexOf(keep)); prog.Invalidate(); fill = false;
            }
            string Said(Verdict v) => v.Pass ? "○ " + I18n.T("지나감") : "✕ " + I18n.T("막힘");
            void Go()
            {
                if (fill || rules == null) return; list.SetRows(new TRow[0]); ans = null; more.Text = ""; see.Enabled = brief.Enabled = block.Enabled = false; status.Text = "";
                string exe = prog.SelectedIndex > 0 && prog.SelectedIndex < exes.Count ? exes[prog.SelectedIndex] : ""; int pt = 0; IPAddress from = null;
                if (port.Text.Trim() != "" && (!int.TryParse(port.Text.Trim(), out pt) || pt < 1 || pt > 65535)) { say.Text = I18n.T("포트는 1 ~ 65535 입니다"); return; }
                if (ip.Text.Trim() != "" && !IPAddress.TryParse(ip.Text.Trim(), out from)) { say.Text = I18n.T("상대 주소는 192.168.0.20 처럼 적으세요"); return; }
                if (exe == "" && pt == 0) { say.Text = I18n.T("프로그램을 고르거나 포트를 적으면 바로 답합니다."); return; }
                try { ans = Ask.Of(exe, pt, udp.Checked, dir.SelectedIndex == 0 ? Dir.In : Dir.Out, from, Src, rules, ps, ports); } catch (Exception ex) { say.Text = ex.GetBaseException().Message; return; }
                say.Text = Ask.Sentence(ans); say.ForeColor = T.Cur.Text; more.Text = string.Join("\n", ans.Notes);
                list.SetRows(ans.Rows.Select(r => new TRow(r, new[] { r.Who, r.Port > 0 ? r.Port.ToString() : "—" }.Concat(new[] { Said(r.By[0]), r.By[0].Why }).Concat(r.By.Skip(1).Select(Said)).ToArray()) { Fore = r.By[0].Pass ? (Color?)null : T.Cur.Warn }));
                see.Enabled = ans.Rows.Any(r => r.By[0].Rule != null); brief.Enabled = ans.Dir == Dir.In && ans.Exe != ""; block.Enabled = ans.Exe != "";
                status.Text = ans.Exe == "" ? "" : Odd.Clean(ans.Exe);
            }
            async void Load()
            {
                try
                {
                    var r = await Task.Run(() => (Rules(), _demo ? _dPorts : Src.Ports())); if (list.IsDisposed) return; rules = r.Item1; ports = r.Item2;
                    exes = new[] { "" }.Concat(ports.Where(e => e.Listening && !e.LoopbackOnly && e.Path != "" && !NowApps.Inside(e.Path, Environment.GetFolderPath(Environment.SpecialFolder.Windows))).Select(e => e.Path).Concat(Outgoing()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Base, StringComparer.CurrentCultureIgnoreCase)).ToList();
                    var f = _askFirst; _askFirst = null; if (_demo && f == null) f = (_dPorts[0].Path, 0, false, 0); if (f?.exe is string fx && fx != "" && !exes.Contains(fx, StringComparer.OrdinalIgnoreCase)) exes.Insert(1, fx); Names();
                    if (f != null) { fill = true; prog.SelectedIndex = f.Value.exe == "" ? 0 : Math.Max(0, exes.FindIndex(x => x.Equals(f.Value.exe, StringComparison.OrdinalIgnoreCase))); port.Text = f.Value.port > 0 ? f.Value.port.ToString() : ""; udp.Checked = f.Value.udp; dir.SelectedIndex = f.Value.dir; fill = false; }
                    Go();
                }
                catch (Exception ex) { if (!list.IsDisposed) say.Text = ex.GetBaseException().Message; }
            }
            int last = 0;
            prog.SelectedIndexChanged += (s, e) =>
            {
                if (fill) return;
                if (prog.SelectedIndex == prog.Items.Count - 1 && exes.Count > 0) { using (var d = new OpenFileDialog { Filter = "exe|*.exe" }) { if (d.ShowDialog(this) == DialogResult.OK) { if (!exes.Contains(d.FileName, StringComparer.OrdinalIgnoreCase)) exes.Insert(1, d.FileName); Names(); fill = true; prog.SelectedIndex = exes.FindIndex(x => x.Equals(d.FileName, StringComparison.OrdinalIgnoreCase)); fill = false; } else { fill = true; prog.SelectedIndex = last; fill = false; } } }
                last = prog.SelectedIndex; Go();
            };
            dir.SelectedIndexChanged += (s, e) => Go(); udp.CheckedChanged += (s, e) => Go(); port.Box.TextChanged += (s, e) => Go(); ip.Box.TextChanged += (s, e) => Go();
            FwRule Rule() => (list.SelectedRows.FirstOrDefault()?.Tag as AskRow ?? ans?.Rows.FirstOrDefault(r => r.By[0].Rule != null))?.By[0].Rule;
            void See() { var r = Rule(); if (r == null) { Dialogs.Info(this, "맞는 규칙이 없어 프로필의 기본 동작이 정합니다. 기본 동작은 '상태' 화면에서 바꿉니다."); return; } _ruleFilterApp = r.Name; ShowPage("rules"); }
            see.Click += (s, e) => See(); list.RowActivated += r => See();
            brief.Click += (s, e) => { if (ans != null && TempAllowDialog(new PortEntry { Proto = ans.Udp ? "UDP" : "TCP", State = ans.Udp ? "" : "LISTEN", LocalIp = IPAddress.Any, LocalPort = ans.Ports[0], Pid = 9999, Path = ans.Exe, Process = ans.Name })) Load(); };
            block.Click += (s, e) => { if (ans != null && BlockProgram(ans.Name, ans.Exe)) Load(); };
            say.Text = I18n.T("읽는 중…"); Load(); return page;
        }

        // ═══════════ 상태 화면: 시험 중 · 규칙 지킴이 ═══════════
        static int _outside = -1, _slipped = -1; static bool _told;
        void TrialRow(TCard c)
        {
            var t = _demo ? _demoTrial : Trials.Now(Src); if (t == null) return; int min = Math.Max(0, (int)Math.Ceiling((t.Until - Clock.Now).TotalMinutes));
            var keep = Btn("그대로 둠", BtnKind.Primary); keep.Click += (s, e) => { if (Try(() => Trials.Keep(Src), "그대로 둠")) RefreshPage(); }; var back = Btn("지금 되돌리기"); back.Click += (s, e) => { if (Try(() => Trials.Undo(Src), "되돌리기")) RefreshPage(); };
            Row(c, "시험 중", L.Row(L.Color_(t.Title, T.Cur.Warn), L.Text(I18n.F("{0}분 뒤 되돌림", min), true), keep, back));
            if (t.Fused) Full(c, Sub("그 전에 '그대로 둠'을 누르지 않으면 되돌립니다. FireGuard 가 꺼져 있거나 PC 를 다시 시작해도 Windows 가 되돌립니다."));
        }
        void BlockRows(TCard c)
        {
            List<FwRule> act; try { if (!_demo && Src.GetSafe("blocks") == "") return; act = TempBlock.Active(Rules()); } catch { return; }
            foreach (var g in act.GroupBy(r => r.AppFull, StringComparer.OrdinalIgnoreCase))
            {
                var x = g.ToList(); var free = Btn("지금 풀기"); free.Click += (s, e) => { if (Change(TempBlock.Lift(x), "", null, "풀기")) RefreshPage(); };
                Row(c, "잠시 막은 것", L.Row(L.Color_(Base(g.Key), T.Cur.Warn), L.Text(I18n.F("{0} 에 풀림", g.Max(r => TempBlock.Until(r))?.ToString("t")), true), free));
            }
        }

        void BuildWall(FlowLayoutPanel f)
        {
            var src = Src; var c = new TCard("규칙 지킴이", "내가 모르는 사이에 바뀐 것을 찾고, 언제든 예전 모습으로 돌아갑니다."); var t = T.Cur;
            var o = Btn("살펴보기"); o.Click += async (s, e) => { if (!NeedAdmin()) return; o.Enabled = false; await OutsideDialog(); if (!o.IsDisposed) o.Enabled = true; };
            int n = _demo ? 3 : _outside; Row(c, "밖에서 바뀐 규칙", L.Row(o, n > 0 ? L.Color_(I18n.F("다른 프로그램이나 Windows 가 바꾼 것 {0}개", n), t.Warn) : L.Text(n == 0 ? "마지막으로 본 뒤 바뀐 것이 없습니다." : "설치 프로그램처럼 FireGuard 밖에서 바꾼 규칙을 찾습니다.", true)));
            var k = Btn("점검하기"); k.Click += async (s, e) => { k.Enabled = false; await CheckupDialog(); if (!k.IsDisposed) k.Enabled = true; };
            int sl = _demo ? 1 : _slipped; Row(c, "규칙 점검", L.Row(k, sl > 0 ? L.Color_(I18n.F("막아 둔 프로그램 {0}개가 새 폴더로 옮겨 가 막히지 않습니다", sl), t.Warn) : L.Text("듣지 않거나 겹치거나 너무 넓은 규칙을 찾습니다.", true)));
            var l = Points.List(src); var p = Btn("지점 보기"); p.Click += (s, e) => PointsDialog(); Row(c, "되돌아갈 지점", L.Row(p, L.Text(l.Count == 0 ? I18n.T("규칙을 바꾸기 전마다 저절로 남습니다.") : I18n.F("{0}개 · 마지막 {1}", l.Count, l.Last().Time.ToString("g")), true)));
            var life = Btn("고르기"); life.Click += (s, e) => { if (LifelineDialog()) RefreshPage(); }; int m = Guard.Lifeline(src).Count;
            Row(c, "원격 접속 지키기", L.Row(life, L.Text(m > 0 ? I18n.F("직접 고른 것 {0}개 · 막기 전에 경고하고, 확인하지 않으면 되돌립니다.", m) : I18n.T("원격 접속에 쓰는 프로그램을 적어 두면, 실수로 끊기 전에 경고합니다."), true)));
            var fol = new TCheck("차단이 새 폴더를 따라가기") { Checked = Kit.GetBool(Checkup.FollowKey, false) }; fol.CheckedChanged += (s, e) => { if (!_demo) Kit.Set(Checkup.FollowKey, fol.Checked); };
            Row(c, "업데이트한 프로그램", fol); Full(c, Sub("FireGuard 로 막은 프로그램이 업데이트로 app-1.0.9 → app-1.0.10 처럼 폴더를 바꾸면 새 자리도 막습니다. 30분마다 살펴봅니다."));
            f.Controls.Add(c);
        }
        bool NeedAdmin() { if (CanEdit) return true; Dialogs.Error(this, "관리자 권한이 필요합니다. FireGuard 를 관리자 권한으로 다시 실행하세요."); return false; }

        /// <summary>30분마다 (규칙을 모두 읽음): 밖에서 바뀐 것 · 옮겨 간 차단. 알림 띠는 새로 생겼을 때 한 번만</summary>
        static List<string> WallDeep(INowSource src)
        {
            var say = new List<string>();
            if (Kit.GetBool(Checkup.FollowKey, false)) { var d = Checkup.AutoFollow(src); if (d.Count > 0) say.Add(I18n.F("차단이 새 폴더를 따라갔습니다: {0}", string.Join(", ", d.Select(Odd.Clean)))); }
            int sl = Checkup.Slipped(src.Rules(), src, true).Count; if (sl > 0 && sl > _slipped) say.Add(I18n.F("막아 둔 프로그램 {0}개가 새 폴더로 옮겨 가 막히지 않습니다.", sl)); _slipped = sl;
            int n = Points.Outside(src).Count; if (n > 0 && n > _outside) { say.Add(I18n.F("FireGuard 밖에서 바뀐 규칙이 {0}개 있습니다.", n)); _told = true; } _outside = n; return say;
        }

        /// <summary>고르는 목록 창. 고른 것 (취소하면 null)</summary>
        List<TRow> PickRows(string title, string desc, string yes, string[] cols, int[] widths, List<TRow> rows, string other, out bool second, IWin32Window owner = null)
        {
            TList l = null; var btn = other == null ? new[] { I18n.T(yes), I18n.T("닫기") } : new[] { I18n.T(yes), I18n.T(other), I18n.T("닫기") };
            int r = Dialogs.Custom(owner ?? this, title, desc, btn, b =>
            {
                l = new TList { Checkable = true, Size = new Size(T.Dpi(856), T.Dpi(320)) }; for (int i = 0; i < cols.Length; i++) l.Col(cols[i], widths[i]); l.SetRowHeight(26); l.SetRows(rows); b.Body.Controls.Add(l);
                var all = new TCheck("모두 고르기"); all.CheckedChanged += (s, e) => l.CheckAll(all.Checked); var full = Plain("", T.Cur.SubText); full.MaximumSize = new Size(T.Dpi(856), 0); full.MinimumSize = new Size(0, T.Fh(34)); b.Body.Controls.Add(all); b.Body.Controls.Add(full);
                l.SelectedIndexChanged += (s, e) => { var x = l.SelectedRows.FirstOrDefault(); full.Text = x == null ? "" : string.Join("  ·  ", x.Cells.Where(y => !string.IsNullOrEmpty(y))); };
                b.CanClose = res => { if (res != 0 || l.CheckedRows.Any()) return true; Dialogs.Info(b, "목록에서 하나 이상 고르세요."); return false; };
            }, 900);
            second = other != null && r == 1; return r == 0 ? l.CheckedRows.ToList() : null;
        }
        static string Did(Change c) => c.Kind == "add" ? I18n.T("생김") : c.Kind == "remove" ? I18n.T("없어짐") : c.Kind == "enable" ? I18n.T("켜짐") : c.Kind == "disable" ? I18n.T("꺼짐") : I18n.T("바뀜");
        static TRow DidRow(Change c, string what, bool on)
        {
            var r = c.After ?? c.Before; if (r == null) return new TRow(c, what, c.Line(), "", "", "") { Checked = on };
            return new TRow(c, what, r.ShowName, (r.Direction == Dir.In ? I18n.T("들어오는") : I18n.T("나가는")) + " · " + (r.Allow ? I18n.T("허용") : I18n.T("차단")), r.AppText, c.Kind == "update" ? c.Line() : r.Protocol == 256 ? I18n.T("모든 포트") : r.Protocol == 6 || r.Protocol == 17 ? r.ProtocolText + " " + r.PortsText : r.ProtocolText) { Checked = on };
        }

        async Task OutsideDialog()
        {
            List<Change> l; try { l = _demo ? _demoOutside : await Task.Run(() => Points.Outside(Src)); } catch (Exception ex) { Dialogs.Error(this, ex.GetBaseException().Message); return; } if (IsDisposed) return;
            if (!_demo) _outside = l.Count; if (l.Count == 0) { Dialogs.Info(this, I18n.T("마지막으로 본 뒤 FireGuard 밖에서 바뀐 규칙이 없습니다.") + "\n\n" + I18n.F("기준: {0}", Points.SeenAt(Src).ToString("g"))); if (!_demo) RefreshPage(); return; }
            var rows = l.OrderBy(c => Points.ByWindows(c) ? 1 : 0).Select(c => DidRow(c, Did(c), false)).ToList(); var at = _demo ? Clock.Now.AddDays(-3) : Points.SeenAt(Src);
            var pick = PickRows(I18n.T("밖에서 바뀐 규칙"), I18n.F("{0} 뒤로 설치 프로그램 · Windows · 다른 도구가 바꾼 것입니다. 누가 바꿨는지는 Windows 가 알려 주지 않습니다.", at.ToString("g")), "고른 것 처음대로", new[] { "어떻게", "규칙", "방향 · 동작", "프로그램", "포트" }, new[] { 70, 260, 124, 150, 196 }, rows, "모두 알겠음", out bool ok);
            if (ok) { if (Try(() => Points.Accept(Src), "모두 알겠음")) { if (!_demo) _outside = 0; RefreshPage(); } return; }
            if (pick == null) return; var set = new ChangeSet { Title = I18n.T("밖에서 바뀐 규칙을 처음대로") }.Do(pick.Select(r => ((Change)r.Tag).Reverse())); if (Change(set, "", null, "처음대로", true)) { if (!_demo) _outside = Math.Max(0, _outside - pick.Count); RefreshPage(); }
        }

        async Task CheckupDialog()
        {
            List<Finding> l; try { l = _demo ? _demoFound : await Task.Run(() => Checkup.Run(Src.Rules(), Src)); } catch (Exception ex) { Dialogs.Error(this, ex.GetBaseException().Message); return; } if (IsDisposed) return;
            if (!_demo) _slipped = l.Count(x => x.Kind == "slipped" && x.Rule.Mine); if (l.Count == 0) { Dialogs.Info(this, "고칠 규칙이 없습니다. 듣지 않거나 · 겹치거나 · 너무 넓은 규칙을 찾지 못했습니다."); return; }
            var pick = PickRows(I18n.T("규칙 점검"), I18n.F("살펴볼 규칙 {0}개를 찾았습니다. 확실한 것만 골라 두었습니다. 바꾸기 전에 한 번 더 보여 주고, 나중에 되돌릴 수 있습니다.", l.Count), "고른 것 고치기", new[] { "무엇이", "규칙", "까닭", "고치는 법" }, new[] { 150, 200, 320, 130 },
                l.Select(x => new TRow(x, x.Title, x.Rule.ShowName, x.Text, x.FixText) { Checked = x.Pick, Fore = x.Level >= 2 ? T.Cur.Warn : (Color?)null }).ToList(), null, out _);
            if (pick != null && Change(new ChangeSet { Title = I18n.F("규칙 점검: {0}개 고치기", pick.Count) }.Do(pick.Select(r => ((Finding)r.Tag).Fix)), "", null, "고치기")) { if (!_demo) _slipped = -1; RefreshPage(); }
        }

        void PointsDialog()
        {
            var src = Src; WayBack go = null; bool redo;
            do
            {
                redo = false; var l = Points.List(src); l.Reverse(); go = null;
                int r = Dialogs.Custom(this, "되돌아갈 지점", I18n.F("규칙을 바꾸기 전의 모습입니다. 저절로 남긴 것은 최근 {0}개, 직접 남긴 것은 {1}개까지 두고, 맨 처음 모습은 지우지 않습니다.", Points.Auto, Points.Hand), new[] { I18n.T("지금과 비교"), I18n.T("지금 모습 남기기"), I18n.T("닫기") }, b =>
                {
                    var t = new TList { Size = new Size(T.Dpi(716), T.Dpi(300)) }; t.Col("언제", 166).Col("무엇을 바꾸기 전", 314).Col("규칙", 70, 1).Col("", 120); t.SetRowHeight(26);
                    t.SetRows(l.Select(p => new TRow(p, p.Time.ToString("g"), p.Title, p.Rules.ToString(), p.Kind == "first" ? I18n.T("맨 처음") : p.Kind == "hand" ? I18n.T("직접 남김") : "").K(-p.Time.Ticks, p.Title, p.Rules, p.Kind))); b.Body.Controls.Add(t); if (l.Count > 0) t.SelectedIndices.Add(0);
                    b.Body.Controls.Add(Sub("규칙과 프로필만 담깁니다. 다른 프로그램이 지점 파일을 고치면 알아채고 쓰지 않습니다."));
                    b.CanClose = res => { if (res != 0) return true; go = t.SelectedRows.FirstOrDefault()?.Tag as WayBack; if (go == null) Dialogs.Info(b, l.Count == 0 ? "아직 남긴 지점이 없습니다." : "목록에서 지점을 고르세요."); return go != null; };
                }, 760);
                if (r == 1 && NeedAdmin()) { string name = Dialogs.Input(this, "지금 규칙과 프로필을 지점으로 남깁니다. 알아보기 쉬운 이름을 적으세요.", I18n.F("{0} 의 모습", Clock.Now.ToString("g")), "지금 모습 남기기"); if (!string.IsNullOrWhiteSpace(name)) Try(() => Points.Make(src, name.Trim(), true), "지금 모습 남기기"); redo = true; }
            } while (redo);
            if (go != null) CompareDialog(go); else RefreshPage();
        }
        void CompareDialog(WayBack p)
        {
            List<Change> l; try { UseWaitCursor = true; l = Points.PlanBack(p, Src); } catch (Exception ex) { Dialogs.Error(this, ex.GetBaseException().Message); return; } finally { UseWaitCursor = false; }
            if (l.Count == 0) { Dialogs.Info(this, "지금 규칙이 그때와 똑같습니다."); return; }
            string Will(Change c) => c.Kind == "add" ? I18n.T("다시 만들기") : c.Kind == "remove" ? I18n.T("지우기") : c.Kind == "enable" ? I18n.T("켜기") : c.Kind == "disable" ? I18n.T("끄기") : I18n.T("고치기");
            var pick = PickRows(I18n.F("{0} 의 모습으로", p.Time.ToString("g")), I18n.F("그때와 다른 것 {0}개입니다. 고른 것만 그때대로 돌립니다. Windows 가 스스로 만들고 지우는 규칙은 표시를 꺼 두었습니다.", l.Count), "고른 것 돌리기", new[] { "할 일", "규칙", "방향 · 동작", "프로그램", "포트" }, new[] { 106, 240, 124, 150, 180 },
                l.OrderBy(c => Points.ByWindows(c) ? 1 : 0).Select(c => DidRow(c, Will(c), !Points.ByWindows(c))).ToList(), null, out _);
            if (pick != null && Change(new ChangeSet { Title = I18n.F("지점으로 돌아가기: {0}", p.Time.ToString("g")) }.Do(pick.Select(r => (Change)r.Tag)), "", null, "돌리기", true)) RefreshPage();
        }

        /// <summary>끊기면 안 되는 프로그램 고르기. 저장했으면 true</summary>
        bool LifelineDialog()
        {
            var mine = Guard.Lifeline(Src); var run = (_demo ? new List<string> { @"C:\Program Files\FarHand\FarHand.exe", @"C:\Program Files\Tailscale\tailscaled.exe" } : Src.Processes().Select(p => p.exe).Where(Guard.Listed)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var apps = mine.Concat((_demo ? new List<string> { @"D:\Tools\home-vpn\home-vpn.exe" } : Outgoing()).Where(x => !Guard.IsRemote(x))).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); TList l = null; if (_demo) mine = apps.Take(1).ToList();
            int r = Dialogs.Custom(this, "끊기면 안 되는 프로그램", "이 PC 를 밖에서 쓸 때 거치는 프로그램을 고르세요. 이것을 끊을 만한 일은 먼저 경고하고, 바꾼 뒤 확인하지 않으면 되돌립니다.", new[] { I18n.T("저장"), I18n.T("취소") }, b =>
            {
                b.Body.Controls.Add(Plain(run.Count > 0 ? I18n.F("스스로 알아본 것: {0}", string.Join(", ", run.Select(Base))) : I18n.T("널리 쓰는 원격 접속 프로그램은 고르지 않아도 알아봅니다."), T.Cur.SubText));
                l = new TList { Checkable = true, Size = new Size(T.Dpi(676), T.Dpi(240)) }; l.Col("프로그램", 180).Col("경로", 450); l.SetRowHeight(26); void Fill(HashSet<string> on) => l.SetRows(apps.Select(x => new TRow(x, Base(x), Odd.Clean(x)) { Checked = on.Contains(x) })); Fill(new HashSet<string>(mine, StringComparer.OrdinalIgnoreCase)); b.Body.Controls.Add(l);
                var add = Btn("프로그램 더하기"); add.Margin = new Padding(0, T.Dpi(8), 0, 0); add.Click += (o, e) => { using (var d = new OpenFileDialog { Filter = "exe|*.exe" }) if (d.ShowDialog(b) == DialogResult.OK) { var on = new HashSet<string>(l.CheckedRows.Select(x => (string)x.Tag), StringComparer.OrdinalIgnoreCase) { d.FileName }; if (!apps.Contains(d.FileName, StringComparer.OrdinalIgnoreCase)) apps.Insert(0, d.FileName); Fill(on); } }; b.Body.Controls.Add(add);
            }, 720);
            if (r != 0) return false; if (!_demo) Guard.SetLifeline(l.CheckedRows.Select(x => (string)x.Tag), Src); return true;
        }

        // ═══════════ 시연 (예시 값) ═══════════
        static Trial _demoTrial; static List<Change> _demoOutside; static List<Finding> _demoFound;
        static void DemoWall()
        {
            FwRule R(string n, Dir d, bool al, string app, int proto, string port, string rem = "*", int prof = 7, string grp = "") => new FwRule { Name = n, Direction = d, Allow = al, App = app, Protocol = proto, LocalPorts = port, RemoteAddresses = rem, Profiles = prof, Group = grp };
            var web = R("SyncPier", Dir.In, true, @"C:\Program Files\SyncPier\SyncPier.exe", 6, "8080", prof: 6); string dis = @"C:\Users\user\AppData\Local\Discord\";
            _demoTrial = new Trial { Set = new ChangeSet { Title = I18n.F("규칙 {0}개 끄기", 1) }, Since = Clock.Now.AddMinutes(-6), Until = Clock.Now.AddMinutes(24), Fused = true };
            _demoOutside = new List<Change> { NetNow.Change.Add(R("Photo Helper Service", Dir.In, true, @"D:\Tools\photo-helper\photo-helper.exe", 256, "")), NetNow.Change.Enable(R(I18n.T("원격 지원(TCP-In)"), Dir.In, true, @"%SystemRoot%\system32\msra.exe", 6, "", grp: "@FirewallAPI.dll,-33002"), true), NetNow.Change.Update(web, R("SyncPier", Dir.In, true, web.App, 6, "8080,8090", prof: 6)) };
            var old = R("FireGuard: block Discord.exe (out)", Dir.Out, false, dis + @"app-1.0.9\Discord.exe", 256, "", grp: "FireGuard"); var gone = R("Old Game", Dir.In, true, @"D:\Games\old\old.exe", 17, "7777"); var two = R("Steam", Dir.In, true, @"C:\Program Files (x86)\Steam\steam.exe", 17, "27036"); var wide = R("test", Dir.In, true, "", 256, "");
            Finding F(string t, FwRule r, string x, string fix, int lv, bool p, Change c) => new Finding { Title = I18n.T(t), Rule = r, Text = x, FixText = I18n.T(fix), Level = lv, Pick = p, Fix = c };
            _demoFound = new List<Finding> { F("차단이 듣지 않음", old, I18n.F("업데이트로 새 폴더에 옮겨 가서 막히지 않습니다: {0}", dis + @"app-1.0.10\Discord.exe"), "새 자리도 막기", 2, true, NetNow.Change.Add(old)), F("너무 넓음", wide, I18n.T("모든 프로그램의 모든 포트에 누구나 접속할 수 있습니다."), "끄기", 2, false, NetNow.Change.Enable(wide, false)),
                F("프로그램이 없음", gone, gone.App, "지우기", 1, true, NetNow.Change.Remove(gone)), F("똑같은 규칙이 또 있음", two, I18n.F("같은 규칙 {0}개 가운데 하나만 있으면 됩니다.", 2), "지우기", 0, true, NetNow.Change.Remove(two)) };
            var real = Clock.Source; var now = Clock.Now; var s = (MemSource)Src; try
            {
                int i = 0; foreach (var (d, title, hand) in new[] { (-20.0, I18n.T("방화벽 켜기"), false), (-9.0, I18n.F("{0} 차단", "game"), false), (-4.5, I18n.T("프린터가 되던 때"), true), (-1.2, I18n.F("규칙 {0}개 지우기", 3), false), (-0.1, I18n.F("{0} {1} 포트 허용", "TCP", 25565), false) })
                { Clock.Source = () => now.AddDays(d); s.RuleList.Add(R("demo " + i, Dir.In, true, @"D:\Games\g" + i++ + ".exe", 6, "500" + i)); Points.Make(s, title, hand); }
                s.RuleList.RemoveAll(r => r.Name.StartsWith("demo ") && r.Name != "demo 1" && r.Name != "demo 4");
            }
            catch (Exception ex) { Kit.Log("demo: " + ex); } finally { Clock.Source = real; }
        }
        IEnumerable<KeyValuePair<string, Action>> WallDialogs()
        {
            KeyValuePair<string, Action> K(string n, Action a) => new KeyValuePair<string, Action>(n, a);
            yield return K("outside", () => { var _ = OutsideDialog(); }); yield return K("checkup", () => { var _ = CheckupDialog(); }); yield return K("points", PointsDialog); yield return K("compare", () => CompareDialog(Points.List(Src)[2])); yield return K("lifeline", () => LifelineDialog());
        }
    }
}
