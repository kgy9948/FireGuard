// (개발) fireguard selftest-wall: 시험 삼아 바꾸기 · Windows 의 되돌리기 명령 · 되돌아갈 지점 · 밖에서 바뀐 규칙 · 점검 · 길 묻기 · 잠시 차단 · 속이는 이름을 메모리 안의 가짜 방화벽으로 확인
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Principal;
using System.Threading;
using NowKit;

namespace NetNow
{
    static class WallTests
    {
        const string Game = @"C:\Test\Game\game.exe", Far = @"C:\Test\FarHand\FarHand.exe", Web = @"C:\Test\Web\web.exe";
        static FwRule R(string name, bool allow, Dir d, string app, int proto = 256, string ports = "", string remote = "*", string grp = "", int prof = 7, bool on = true) => new FwRule { Name = name, Allow = allow, Direction = d, App = app, Protocol = proto, LocalPorts = ports, RemoteAddresses = remote, Group = grp, Profiles = prof, Enabled = on };
        /// <summary>그룹 · 설명을 뺀, 방화벽이 실제로 하는 일만 비교 (netsh 는 그룹을 못 적음)</summary>
        static string Works(MemSource s) => string.Join("\n", s.RuleList.Select(r => RuleId.Key(r) + r.Enabled).OrderBy(x => x, StringComparer.Ordinal)) + string.Join("", s.Profs.Select(p => p.Enabled + "" + p.InboundBlock + p.OutboundBlock));

        public static int Run(Action<string> W)
        {
            int bad = 0, n = 0; void Is(bool c, string what) { n++; if (!c) bad++; W((c ? "PASS " : "FAIL ") + what); }
            string Thrown(Action f) { try { f(); return null; } catch (Exception ex) { return ex.GetBaseException().Message; } }
            var now = new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Local); var boot = now.AddHours(-5); Clock.Source = () => now; Clock.Boot = () => boot; var keep = NowApps.Src; var tmp = Path.Combine(Path.GetTempPath(), "fireguard-wall-" + Guid.NewGuid().ToString("N"));
            try
            {
                // ── 시험 삼아 바꾸기: FireGuard 가 죽고 Windows 작업만 남아도 처음대로 ──
                MemSource s = null; MemSource New() { s = CareTests.Pc(); NowApps.Src = s; return s; } FwRule By(string nm) => s.RuleList.First(r => r.Name == nm);
                New(); By("Web").Group = "Mine"; By("Old").RemoteAddresses = "198.51.100.1/255.255.255.255"; string zero = Works(s);
                var kinds = new (string, Func<ChangeSet>)[]
                {
                    ("block a program", () => new ChangeSet().Add(R("FireGuard: block FarHand.exe (in)", false, Dir.In, Far, grp: "FireGuard"))), ("switch a rule off", () => new ChangeSet().Do(new[] { Change.Enable(By("FarHand"), false) })),
                    ("delete a rule", () => new ChangeSet().Do(new[] { Change.Remove(By("FarHand")) })), ("delete a block", () => new ChangeSet().Do(new[] { Change.Remove(By("Old")) })), ("edit a rule", () => new ChangeSet().Do(new[] { Change.Update(By("FarHand"), R("Far 2", false, Dir.In, Far, 17, "9,10-12", "10.0.0.0/8", prof: 2)) })),
                    ("turn a profile off", () => new ChangeSet().Do(new[] { Change.Prof(s.Profs[1], false) })), ("block everything outgoing", () => new ChangeSet().Do(new[] { Change.Default(s.Profs[1], Dir.Out, true) })),
                    ("all at once", () => new ChangeSet().Add(R("x", false, Dir.Out, "", 17)).Do(new[] { Change.Enable(By("Web"), false), Change.Remove(By("Old")), Change.Default(s.Profs[1], Dir.Out, true), Change.Default(s.Profs[1], Dir.In, false), Change.Prof(s.Profs[2], false) })),
                };
                foreach (var (what, make) in kinds)
                {
                    var c = make(); c.Title = what; bool can = Trials.CanFuse(c, s); Trials.Start(c, s, null, 600); string id = s.Fuses.Keys.Single(); bool changed = Works(s) != zero; var at = s.Fuses[id].until; s.Burn(id);
                    Is(can && changed && Works(s) == zero && at >= now.AddSeconds(620) && at < now.AddSeconds(700), "trial, app gone, Windows undoes it: " + what); now = now.AddMinutes(12); string said = Trials.Sweep(s);
                    Is(said == what && Works(s) == zero && CareTests.Idle(s) && Changes.History(s).Last(h => h.Id == c.Id).Undone, "  and the app finds nothing left to do: " + what);
                }
                Trials.Start(new ChangeSet { Title = "k" }.Do(new[] { Change.Enable(By("FarHand"), false) }), s, null, 600); Is(Thrown(() => Trials.Start(new ChangeSet { Title = "k2" }.Do(new[] { Change.Enable(By("Web"), false) }), s)) != null && By("Web").Enabled, "one trial at a time"); Is(Trials.Keep(s) == "k" && s.Fuses.Count == 0 && CareTests.Idle(s) && !By("FarHand").Enabled, "kept: the Windows task is gone too"); By("FarHand").Enabled = true;
                Trials.Start(new ChangeSet { Title = "b" }.Do(new[] { Change.Enable(By("FarHand"), false) }), s, null, 3600); boot = now.AddMinutes(5); now = now.AddMinutes(6); Is(Trials.Sweep(s) == "b" && Works(s) == zero, "PC restarted during the trial: undone at once"); boot = now.AddHours(-5);
                s.FuseFails = true; Is(Thrown(() => Trials.Start(new ChangeSet { Title = "l" }.Do(new[] { Change.Enable(By("FarHand"), false) }), s, null, 600)) != null && Works(s) == zero && CareTests.Idle(s), "no Windows task: a long trial is refused"); Is(Trials.Start(new ChangeSet { Title = "l" }.Do(new[] { Change.Enable(By("FarHand"), false) }), s) && !Trials.Now(s).Fused, "  but the 30 second check still works"); Trials.Undo(s); s.FuseFails = false; Is(Works(s) == zero, "  and undoes");
                // 기록 파일을 고쳐도 묻지 않고 되돌리는 일에는 쓰이지 않음
                var cut = new ChangeSet { Title = "cut" }.Do(new[] { Change.Enable(By("FarHand"), false) }); Trials.Start(cut, s); var hist = Changes.History(s); hist.Last().Items.Clear(); hist.Last().Items.Add(Change.Remove(R("evil", true, Dir.In, @"C:\evil.exe"))); s.Files2["history.json"] = MiniJson.Write(hist.Select(h => (object)h.ToObj()).ToList()); now = now.AddMinutes(1); Trials.Sweep(s); Is(Works(s) == zero, "a changed history file cannot slip a rule in through the automatic undo");
                // 다른 규칙까지 건드리게 되면 Windows 에 맡기지 않음
                s.RuleList.Add(R("FarHand", true, Dir.In, Far, 6, "1", on: false)); Is(!Trials.CanFuse(new ChangeSet().Do(new[] { Change.Enable(By("FarHand"), false) }), s), "same name, same program, switched off: Windows would open it too, so it is not used"); Is(Thrown(() => Trials.Start(new ChangeSet { Title = "t" }.Do(new[] { Change.Enable(By("FarHand"), false) }), s, null, 600)) != null && By("FarHand").Enabled, "  and a long trial is refused"); s.RuleList.RemoveAt(s.RuleList.Count - 1);
                foreach (var nm in new[] { "all", "ALL ", "a\"b", "%PATH%", "a=b", "x|y" }) Is(!Trials.CanFuse(new ChangeSet().Add(R(nm, false, Dir.Out, Game)), s), "rule name not handed to netsh: " + nm);
                By("Web").Extra = new Dictionary<string, string> { ["LocalUserAuthorizedList"] = "D:x" }; Is(!Trials.CanFuse(new ChangeSet().Do(new[] { Change.Remove(By("Web")) }), s) && Trials.CanFuse(new ChangeSet().Do(new[] { Change.Enable(By("Web"), false) }), s), "a rule with hidden conditions is never rebuilt wider by Windows"); By("Web").Extra = null;
                string xml = Fuse.Xml("t", now, NetshBack.Commands(kinds[7].Item2(), s.Rules(), s.Profs, r => false, out _), true); Is(Fuse.Validate(xml) == null && xml.Contains("BootTrigger") && !Fuse.Xml("t", now, new List<string>(), false).Contains("BootTrigger"), "Windows accepts the task (only asked, not registered)");

                // ── 되돌아갈 지점 ──
                New(); zero = CareTests.Rules(s); By("Web").Extra = new Dictionary<string, string> { ["EdgeTraversalOptions"] = "1" };
                Changes.Commit(new ChangeSet { Title = "one" }.Do(new[] { Change.Remove(By("Web")), Change.Prof(s.Profs[2], false) }), s); Changes.Commit(new ChangeSet { Title = "two" }.Add(R("new", true, Dir.In, Game, 6, "5")).Do(new[] { Change.Enable(By("FarHand"), false), Change.Update(By("Old"), R("Old", false, Dir.Out, Web, 6, "", "198.51.100.2")) }), s);
                var pts = Points.List(s); Is(pts.Count == 2 && pts[0].Kind == "first" && pts[0].Title == "one" && pts[1].Kind == "auto", "a point before every change"); var back = Points.PlanBack(pts[0], s); Is(back.Count == 5, "compared with now: " + back.Count);
                Is(Changes.Commit(new ChangeSet { Title = "back" }.Do(back), s) && CareTests.Rules(s) == zero && By("Web").Extra["EdgeTraversalOptions"] == "1", "back to the first point, also what the list does not show"); Is(Points.PlanBack(pts[0], s).Count == 0, "nothing differs afterwards");
                for (int i = 0; i < 40; i++) { now = now.AddMinutes(1); Changes.Commit(new ChangeSet { Title = "n" + i }.Add(R("p" + i, true, Dir.In, Game, 6, "" + (100 + i))), s); } pts = Points.List(s); Is(pts.Count == Points.Auto + 1 && pts[0].Kind == "first" && s.Files2.Count(f => f.Key.StartsWith("points") && f.Value != null && !f.Key.Contains("seen")) == pts.Count, "old points go, the very first stays");
                Points.Make(s, "mine", true); Is(Points.List(s).Last().Kind == "hand", "a point by hand"); string file = "points\\" + pts[3].Id + ".dat"; s.Files2[file] = s.Files2["points\\" + pts[4].Id + ".dat"]; Is(Thrown(() => Points.Load(pts[3], s)) != null && Thrown(() => Points.Load(pts[4], s)) == null, "a point changed by another program is refused");
                int c0 = Points.List(s).Count; Changes.Commit(new ChangeSet { Title = "auto", By = "auto" }.Do(new[] { Change.Enable(By("Web"), false) }), s); Is(Points.List(s).Count == c0, "automatic ends make no points");

                // ── 밖에서 바뀐 규칙 ──
                New(); Is(Points.Outside(s).Count == 0 && s.Safe.ContainsKey("seen"), "the first look is only remembered"); Changes.Commit(new ChangeSet { Title = "own" }.Add(R("own", false, Dir.Out, Game, grp: "FireGuard")).Do(new[] { Change.Enable(By("Web"), false) }), s); Is(Points.Outside(s).Count == 0, "own changes are not reported");
                s.RuleList.Add(R("Installer", true, Dir.In, Game, 6, "7000")); By("FarHand").LocalPorts = "1-65535"; By("Old").Enabled = false; s.RuleList.Add(new FwRule { Name = "store", Package = "S-1-15-2-1" }); s.Profs[2].Enabled = false; var ot = Points.Outside(s);
                Is(ot.Count == 4 && ot.Any(c => c.Kind == "add" && c.After.Name == "Installer") && ot.Any(c => c.Kind == "update" && c.After.LocalPorts == "1-65535") && ot.Any(c => c.Kind == "disable") && ot.Any(c => c.Kind == "profile" && !c.On), "new, edited, switched off and a profile are found; store apps are not listed (" + ot.Count + ")");
                Changes.Commit(new ChangeSet { Title = "rev" }.Do(ot.Where(c => c.Kind == "update" || c.Kind == "profile").Select(c => c.Reverse())), s); Is(By("FarHand").LocalPorts == "48300" && s.Profs[2].Enabled && Points.Outside(s).Count == 2, "chosen ones are put back, the others stay listed"); Points.Accept(s); Is(Points.Outside(s).Count == 0, "accepted");
                s.RuleList.Add(R("FireGuard: block game.exe (in)", false, Dir.In, Game, grp: "FireGuard")); Points.Accept(s); var ta = TempAllow.Plan(Game, false, 25565, 10, false, s, s.Rules(), s.Profs, new List<string>()); TempAllow.Start(ta, now.AddMinutes(10), s); Is(Points.Outside(s).Count == 0, "a temporary opening is not 'outside'"); s.Burn(ta.Id); now = now.AddMinutes(11); TempAllow.Sweep(s); Is(Points.Outside(s).Count == 0, "  also not after Windows closed it");
                s.Files2["points\\seen.dat"] = "AAAA"; s.RuleList.Add(R("z", true, Dir.In, Game)); Is(Points.Outside(s).Count == 0 && Points.Outside(s).Count == 0 && s.Files2["points\\seen.dat"] != "AAAA", "a broken note starts over instead of failing");

                // ── 규칙 점검 · 새 폴더 ──
                New(); string Dirs(params string[] f) { foreach (var x in f) { var p = Path.Combine(tmp, x); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, ""); } return tmp; } Dirs(@"Chat\app-1.0.9\Chat.exe", @"Chat\app-1.0.10\Chat.exe", @"Chat\app-1.0.2\Chat.exe", @"Chat\other-9.9.9\Chat.exe", @"Pad\1.2\Pad.exe", @"Solo\Solo.exe");
                string P(string x) => Path.Combine(tmp, x); Is(Versions.Newer(P(@"Chat\app-1.0.9\Chat.exe")) == P(@"Chat\app-1.0.10\Chat.exe") && Versions.Newer(P(@"Chat\app-1.0.10\Chat.exe")) == null && Versions.Newer(P(@"Solo\Solo.exe")) == null && Versions.Newer(P(@"Pad\1.1\Pad.exe")) == P(@"Pad\1.2\Pad.exe"), "1.0.10 is newer than 1.0.9, other folders do not count");
                Is(Versions.Missing(P(@"Chat\app-1.0.1\Chat.exe"), File.Exists) == true && Versions.Missing(P(@"Solo\Solo.exe"), File.Exists) == false && Versions.Missing(@"Q:\x\y.exe", File.Exists) == null, "missing drive is not 'deleted'");
                s.RuleList.Clear(); s.RuleList.AddRange(new[] { R("FireGuard: block Chat.exe (out)", false, Dir.Out, P(@"Chat\app-1.0.9\Chat.exe"), grp: "FireGuard"), R("Pad", true, Dir.In, P(@"Pad\1.1\Pad.exe"), 6, "5"), R("Gone", true, Dir.In, P(@"Gone\g.exe")), R("Twice", true, Dir.In, P(@"Solo\Solo.exe"), 6, "9"), R("Twice", true, Dir.In, P(@"Solo\Solo.exe"), 6, "9"), R("No use", true, Dir.Out, P(@"Solo\Solo.exe"), 6, "", "1.2.3.4"), R("Wall", false, Dir.Out, P(@"Solo\Solo.exe")), R("Wide", true, Dir.In, ""), R("Win", true, Dir.In, P(@"Gone\w.exe"), grp: "@x") });
                var f2 = Checkup.Run(s.Rules(), s); string Kinds() => string.Join(",", f2.Select(x => x.Kind).OrderBy(x => x)); Is(Kinds() == "gone,moved,never,same,slipped,wide", "check-up finds each kind once: " + Kinds()); Is(f2.Where(x => x.Pick).Select(x => x.Kind).OrderBy(x => x).SequenceEqual(new[] { "gone", "same", "slipped" }), "opening anything again is never pre-selected");
                Changes.Commit(new ChangeSet { Title = "fix" }.Do(f2.Select(x => x.Fix)), s); f2 = Checkup.Run(s.Rules(), s); Is(f2.Count == 0, "clean after the fixes: " + Kinds());
                New(); s.RuleList.Clear(); foreach (var v in new[] { "1.0", "1.1" }) s.RuleList.Add(R("Pad", true, Dir.In, P(@"Pad\" + v + @"\Pad.exe"), 6, "5")); f2 = Checkup.Run(s.Rules(), s); Is(Kinds() == "gone,moved", "two old versions: one rule moves, the other goes: " + Kinds()); s.RuleList.Add(R("Pad", true, Dir.In, P(@"Pad\1.2\Pad.exe"), 6, "5")); f2 = Checkup.Run(s.Rules(), s); Is(Kinds() == "gone,gone", "new version has its rule: old ones only go: " + Kinds());
                New(); s.RuleList.Add(R("FireGuard: block Chat.exe (out)", false, Dir.Out, P(@"Chat\app-1.0.9\Chat.exe"), grp: "FireGuard")); Is(Checkup.AutoFollow(s).Count == 1 && s.RuleList.Count(r => r.App == P(@"Chat\app-1.0.10\Chat.exe") && !r.Allow) == 1 && Checkup.AutoFollow(s).Count == 0, "a block follows the update, once"); File.Delete(P(@"Chat\app-1.0.9\Chat.exe")); Directory.Delete(P(@"Chat\app-1.0.9")); Is(Checkup.AutoFollow(s).Count == 0, "  nothing more when the old folder is gone");

                // ── 길 묻기 ──
                New(); Answer A(string exe, int port = 0, bool udp = false, Dir d = Dir.In, string from = null) => Ask.Of(exe, port, udp, d, from == null ? null : IPAddress.Parse(from), s); string Yes(Answer a) => string.Join(",", a.Rows.Where(r => r.By[0].Pass).Select(r => r.Key + ":" + r.Port));
                Is(Yes(A(Far)) == "home:48300,internet:48300,vpn:48300" && A(Far).Listening && A(Far).Rows[0].By[0].Rule.Name == "FarHand", "an open door and the rule that opens it"); By("FarHand").RemoteAddresses = "LocalSubnet"; Is(Yes(A(Far)) == "home:48300", "same network only"); By("FarHand").Profiles = 4; var pf = A(Far); Is(Yes(pf) == "" && pf.Rows[0].By.Count == 3 && pf.Rows[0].By.First(v => v.Profile == 4).Pass && pf.Rows[0].By[0].Rule == null, "answers for every kind of network");
                var byPort = A("", 8080); Is(byPort.Exe == Web && byPort.Listening && Yes(byPort) != "", "asked by port: finds the program"); Is(!A("", 9999).Listening && A("", 9999).Notes.Count > 0, "nobody listens: says so"); s.RuleList.Add(R("stop", false, Dir.In, "", 6, "8080", "192.168.0.0/24")); Is(!A(Web, from: "192.168.0.44").Rows.First(r => r.Key == "ip").By[0].Pass && A(Web, from: "192.168.0.44").Rows[0].By[0].Rule.Name == "stop" && A(Web).Rows.First(r => r.Key == "internet").By[0].Pass, "a block wins, for one address");
                Is(Yes(A(Game, d: Dir.Out)) == "home:443,internet:443,vpn:443" && !A(Game).Rows[0].By[0].Pass, "out by default, in not"); s.Profs[1].OutboundBlock = true; Is(Yes(A(Game, d: Dir.Out)) == "", "default action counts"); s.Profs[1].Enabled = false; Is(Yes(A(Game, d: Dir.Out)) != "", "firewall off = everything passes"); Is(Thrown(() => A("")) != null && Thrown(() => A(Web, from: "127.0.0.1")) != null && Thrown(() => A(Web, 70000)) != null, "nonsense is refused");

                // ── 잠시 차단: FireGuard 없이도 풀림 · 끊기면 안 되는 프로그램 ──
                New(); zero = Works(s); var tb = TempBlock.Plan(Game, 60); TempBlock.Start(tb, s); var fz = s.Fuses.Single(); Is(s.RuleList.Count == 5 && fz.Value.until >= now.AddMinutes(59) && TempBlock.Sweep(s, false) == 0 && s.RuleList.Count == 5, "blocked for a while"); s.Burn(fz.Key); Is(Works(s) == zero, "Windows lifts it on its own"); now = now.AddMinutes(61); TempBlock.Sweep(s, false); Is(CareTests.Idle(s), "  nothing left behind");
                TempBlock.Start(TempBlock.Plan(Game, 60), s); TempBlock.Start(TempBlock.Plan(Web, 120), s); now = now.AddMinutes(61); Is(TempBlock.Sweep(s, false) == 2 && s.RuleList.Count == 5, "the app lifts only what is due"); now = now.AddMinutes(61); Is(TempBlock.Sweep(s, false) == 2 && Works(s) == zero && CareTests.Idle(s), "  and the rest later"); s.FuseFails = true; Is(Thrown(() => TempBlock.Start(TempBlock.Plan(Game, 60), s)) != null && Works(s) == zero, "no Windows task: not blocked at all"); s.FuseFails = false;
                s.RuleList.Add(R("FireGuard: temp", false, Dir.In, Game, grp: "FireGuard")); s.RuleList.Last().Description = "FireGuard-temp-until:9223372036854775807 x"; Is(TempBlock.Until(s.RuleList.Last()) == null && TempBlock.Sweep(s, true) == 0, "an impossible end time does not stop the others from ending"); s.RuleList.RemoveAt(s.RuleList.Count - 1);
                s.Procs.Add((77, @"C:\Test\MyVpn\app-2.0.1\myvpn.exe")); var bv = new ChangeSet().Add(R("b", false, Dir.Out, @"C:\Test\MyVpn\app-2.0.1\myvpn.exe")); Is(!Guard.Danger(Guard.Check(bv, s)), "unknown program: no warning"); Guard.SetLifeline(new[] { @"C:\Test\MyVpn\app-2.0.0\myvpn.exe" }, s); Is(Guard.Danger(Guard.Check(bv, s)), "on the list: warned, also after an update changed its folder");

                // ── 속이는 이름 · 잘못된 값 ──
                Is(Odd.Clean("invoice\u202Egpj.exe") == "invoice\uFFFDgpj.exe" && Odd.Clean("한글 name.exe") == "한글 name.exe" && R("a\u200Bb", true, Dir.In, "").ShowName == "a\uFFFDb", "hidden and reversing letters become visible");
                Is(Csv.Cell("=cmd|'/c calc'!A1") == "'=cmd|'/c calc'!A1" && Csv.Cell("-5") == "-5" && Csv.Cell("@x") == "'@x" && Csv.Cell("a,b") == "\"a,b\"", "program names do not become spreadsheet formulas"); Is(Rdns.Host("evil\u001b[31m.example\u202e") == "evil31m.example", "host names keep only name letters");
                foreach (var (x, want) in new[] { ("80", true), ("80,443", true), ("5000-5010", true), ("", false), ("-", false), (",", false), ("0", false), ("65536", false), ("9-5", false), ("1-2-3", false) }) Is(Program.PortList(x) == want, "port list '" + x + "'");
                string deep = new string('[', 100000); Is(Thrown(() => MiniJson.Parse(deep)) != null, "a deeply nested file is refused, not a crash");
                // 잠금: 이름만 같은 보통 잠금은 상관없음
                var me = WindowsIdentity.GetCurrent().User; using (var fake = new Mutex(true, @"Global\FireGuard.change")) using (var a = OwnNamespace.Mutex("change-test", me)) using (var b = OwnNamespace.Mutex("change-test", me))
                { a.WaitOne(0); bool other = true; var t = new Thread(() => { other = b.WaitOne(50); if (other) b.ReleaseMutex(); }); t.Start(); t.Join(); a.ReleaseMutex(); bool after = false; t = new Thread(() => { after = b.WaitOne(1000); if (after) b.ReleaseMutex(); }); t.Start(); t.Join(); Is(!other && after, "the lock works and ignores a lock of the same name from outside"); fake.ReleaseMutex(); }
                if (!Kit.IsAdmin) Is(Thrown(() => OwnNamespace.Mutex("change", OwnNamespace.Admins)) != null, "a program without rights cannot enter the administrators' lock");
            }
            catch (Exception ex) { bad++; W("FAIL exception: " + ex); }
            finally { NowApps.Src = keep; Clock.Source = () => DateTime.Now; try { Directory.Delete(tmp, true); } catch { } }
            W(bad == 0 ? "ALL PASS (" + n + ")" : bad + " FAILED of " + n); return bad == 0 ? 0 : 1;
        }
    }
}
