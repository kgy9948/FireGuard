# 시험 삼아 바꾸기 · 되돌아갈 지점 · 밖에서 바뀐 규칙 · 점검 · 길 묻기 · 잠시 차단을 진짜 FireGuard.exe 로 끝까지 (가짜 방화벽 NETNOW_SIM, 창은 보이지 않는 데스크톱)
#   python tests/wall.py <FireGuard.exe 가 있는 폴더>      진짜 방화벽 규칙 · 작업 스케줄러 · 레지스트리는 건드리지 않는다.
import ctypes as C, datetime as D, json, os, shutil, subprocess, sys, tempfile, time
from ctypes import wintypes as W
bad = 0
def ok(c, what, extra=''):
    global bad; bad += not c; print(('PASS ' if c else 'FAIL ') + what + ('' if c else '  ' + str(extra)[:600]))
root = tempfile.mkdtemp(prefix='fireguard-wall-'); app = os.path.join(root, 'app'); sim = os.path.join(root, 'sim'); os.makedirs(os.path.join(sim, 'ports'))
shutil.copytree(sys.argv[1], app, ignore=shutil.ignore_patterns('data')); open(os.path.join(app, 'portable.txt'), 'w').close(); os.makedirs(os.path.join(app, 'data')); exe = os.path.join(app, 'FireGuard.exe')
P = lambda f: os.path.join(sim, f)
def put(f, o): json.dump(o, open(P(f), 'w', encoding='utf-8'), ensure_ascii=False)
def get(f): return json.load(open(P(f), encoding='utf-8')) if os.path.exists(P(f)) else None
def rules(): return sorted((r['name'], r['enabled'], r['action'], r['localPorts'], r['program']) for r in get('firewall.json')['rules'])
R = lambda name, act, d, prog, port='', grp='', on=True: dict(name=name, action=act, direction=d, program=prog, protocol=6 if port else 256, localPorts=port, group=grp, enabled=on, profiles=7, description='')
far, web = r'C:\Test\FarHand\FarHand.exe', r'C:\Test\Web\web.exe'; chat = lambda v: os.path.join(root, 'Chat', 'app-' + v, 'Chat.exe')
def touch(p): os.makedirs(os.path.dirname(p), exist_ok=True); open(p, 'w').close()
touch(chat('1.0.9')); put('pc.json', dict(lan='192.168.0.10', profile=2, gateway='192.168.0.1'))
put('firewall.json', dict(app='FireGuard', format=1, rules=[R('FarHand', 'allow', 'in', far, '48300'), R('Web', 'allow', 'in', web, '8080'), R('FireGuard: block Chat.exe (out)', 'block', 'out', chat('1.0.9'), grp='FireGuard')])); zero = rules()
L = lambda exe_, pid, lport, state='ESTABLISHED', remote='0.0.0.0', rport=0: dict(exe=exe_, pid=pid, lport=lport, state=state, remote=remote, rport=rport, local='0.0.0.0' if state == 'LISTEN' else '192.168.0.10')
put('conns.json', [L(far, 10, 48300, 'LISTEN'), L(far, 10, 48300, remote='192.168.0.30', rport=50001), L(web, 11, 8080, 'LISTEN')])
env = dict(os.environ, NETNOW_SIM=sim)
def cli(*a, js=True):
    r = subprocess.run([exe, *map(str, a)] + (['--json'] if js else []), env=env, capture_output=True, creationflags=0x08000000, timeout=60); out = r.stdout.decode('utf-8', 'replace').strip()
    try: return r.returncode, json.loads(out) if js and out else out, r.stderr.decode('utf-8', 'replace')
    except ValueError: return r.returncode, out, r.stderr.decode('utf-8', 'replace')
u, k = C.windll.user32, C.windll.kernel32; u.CreateDesktopW.restype = C.c_void_p; u.CreateDesktopW.argtypes = [W.LPCWSTR, C.c_void_p, C.c_void_p, W.DWORD, W.DWORD, C.c_void_p]; DESK = 'fgwall%d' % os.getpid(); desk = u.CreateDesktopW(DESK, None, None, 0, 0x10000000, None); assert desk
class SI(C.Structure): _fields_ = [('cb', W.DWORD), ('a', W.LPWSTR), ('desk', W.LPWSTR), ('t', W.LPWSTR), ('n', W.DWORD * 7), ('fl', W.DWORD), ('sw', W.WORD), ('c2', W.WORD), ('r2', C.c_void_p), ('h', W.HANDLE * 3)]
class PI(C.Structure): _fields_ = [('hp', W.HANDLE), ('ht', W.HANDLE), ('pid', W.DWORD), ('tid', W.DWORD)]
class Gui:
    def __init__(s): os.environ['NETNOW_SIM'] = sim; si = SI(); si.cb = C.sizeof(SI); si.desk = DESK; s.p = PI(); assert k.CreateProcessW(None, C.create_unicode_buffer('"%s"' % exe), None, None, False, 0, None, app, C.byref(si), C.byref(s.p))
    def kill(s): k.TerminateProcess(s.p.hp, 1); k.WaitForSingleObject(s.p.hp, 5000)
def until(f, sec=30):
    e = time.time() + sec
    while time.time() < e:
        try:
            if f(): return True
        except Exception: pass
        time.sleep(.3)
    return False
def late(key, f): s = get('safe.json'); x = json.loads(s[key]); f(x); s[key] = json.dumps(x); put('safe.json', s)
def settings(**kw): f = os.path.join(app, 'data', 'settings.json'); d = json.load(open(f, encoding='utf-8')) if os.path.exists(f) else {}; d.update(kw); json.dump(d, open(f, 'w'))
settings(**{'setup.done': True, 'boot.off': True}); g = None
try:
    # 시험 삼아 바꾸기
    c, o, e = cli('disable', 'FarHand'); ok(c == 3 and '--trial' in e and rules() == zero, 'cutting off remote access is refused and --trial is offered', (c, e))
    c, o, e = cli('disable', 'FarHand', '--trial', '10m'); t = cli('trial')[1]; f = get('fuses.json'); ok(c == 0 and rules() != zero and t['on'] and t['windowsWillUndo'] and len(f) == 1 and 'new enable=yes' in list(f.values())[0]['netsh'][0], 'on trial, Windows holds the way back', (c, o, e, t, f))
    c, o, e = cli('disable', 'Web', '--trial', '10m'); ok(c == 1 and ('Web', True, 'allow', '8080', web) in rules(), 'a second trial has to wait', (c, o, e))
    cli('trial', 'undo', js=False); ok(rules() == zero and get('fuses.json') == {} and not cli('trial')[1]['on'], 'undone by hand')
    cli('disable', 'FarHand', '--trial', '10m'); cli('trial', 'keep', js=False); ok(rules() != zero and get('fuses.json') == {}, 'kept'); cli('enable', 'FarHand'); ok(rules() == zero, 'back to the start')
    cli('disable', 'FarHand', '--trial', '10m'); late('trial', lambda x: x.update(until=(D.datetime.now() - D.timedelta(minutes=1)).astimezone().isoformat()))
    h = get('history.json'); h[-1]['items'] = [dict(kind='remove', before=R('evil', 'allow', 'in', r'C:\evil.exe'))]; put('history.json', h)
    g = Gui(); ok(until(lambda: rules() == zero and get('fuses.json') == {}), 'time over while the app was gone: undone at the next start, and a changed history file adds nothing', rules()); g.kill(); g = None
    ok(cli('disable', 'Web', '--trial', '9h')[0] == 2, 'nonsense times are refused')
    # 포트 글자
    for x in ('', '-', '0', '70000', '9-5'): ok(cli('allow', x, '--force', js=False)[0] == 2 and rules() == zero, 'allow "%s" opens nothing' % x)
    # 지점
    first = cli('points')[1]; ok(len(first) >= 1 and first[0]['kind'] == 'first', 'points were kept', first); cli('points', 'make', 'calm', js=False); cli('block', web, '--out'); cli('delete', 'Web', '--force'); ok(len(rules()) == 3 and rules() != zero, 'changed a lot', rules())
    pid = [p for p in cli('points')[1] if p['title'] == 'calm'][0]['id']; c, o, e = cli('points', 'diff', pid); ok(len(o) == 2, 'compare', (c, o, e)); c, o, e = cli('points', 'restore', pid); ok(c == 0 and rules() == zero, 'restored', (c, o, e, rules()))
    f = P(os.path.join('points', pid + '.dat')); shutil.copyfile(P(os.path.join('points', first[0]['id'] + '.dat')), f); open(f, 'a').write('AA'); ok(cli('points', 'restore', pid)[0] == 1 and rules() == zero, 'a changed point file is refused')
    # 밖에서 바뀐 규칙
    cli('outside', 'accept'); fw = get('firewall.json'); fw['rules'].append(R('Installer', 'allow', 'in', web, '7000')); [r for r in fw['rules'] if r['name'] == 'Web'][0]['enabled'] = False; put('firewall.json', fw); o = cli('outside')[1]; ok(sorted(x['kind'] for x in o) == ['add', 'disable'], 'changes by others are found', o)
    cli('block', web, '--out'); cli('delete', 'FireGuard: block web.exe (out)'); ok(len(cli('outside')[1]) == 2, 'own changes are not mixed in', cli('outside')[1]); cli('delete', 'Installer'); cli('enable', 'Web'); cli('outside', 'accept'); ok(cli('outside')[1] == [] and rules() == zero, 'clean again', rules())
    # 점검 · 새 폴더 따라가기 (창이 도는 동안)
    touch(chat('1.0.10')); o = cli('check')[1]; ok([x['kind'] for x in o if 'Chat' in x['rule']] == ['slipped'], 'an updated program slipped out of its block', o)
    settings(**{'block.follow': True}); g = Gui(); ok(until(lambda: any(r[4] == chat('1.0.10') and r[2] == 'block' for r in rules()) and 'pending' not in get('safe.json')), 'the block follows by itself', rules()); g.kill(); g = None; ok(not [x for x in cli('check')[1] if x['kind'] == 'slipped'], 'check-up is happy')
    # 길 묻기
    o = cli('ask', far)[1]; ok(o['listening'] and all(r['pass'] and r['rule'] == 'FarHand' for r in o['rows']), 'ask: who can reach it', o); o = cli('ask', '9999')[1]; ok(not o['listening'] and not any(r['pass'] for r in o['rows']), 'ask by port'); o = cli('ask', chat('1.0.10'), '--out', '--from', '203.0.113.50')[1]; ok(not any(r['pass'] for r in o['rows']) and o['rows'][0]['address'] == '203.0.113.50', 'ask: outgoing, one address', o); ok(cli('ask', '')[0] == 2 and cli('ask', web, '--from', 'x')[0] == 2, 'ask: nonsense')
    # 끊기면 안 되는 프로그램 · 잠시 차단
    now = rules(); ok(cli('disable', 'Web')[0] == 0, 'Web is not special'); cli('enable', 'Web'); cli('lifeline', 'add', web); c, o, e = cli('disable', 'Web'); ok(c == 3 and rules() == now, 'on the list: refused', (c, o, e)); cli('lifeline', 'remove', 'web.exe'); ok(cli('lifeline')[1] == [] and cli('disable', 'Web')[0] == 0, 'off the list again'); cli('enable', 'Web')
    c, o, e = cli('temp', 'block', web, '--for', '1h'); f = list(get('fuses.json').values()); ok(c == 0 and len(rules()) == len(now) + 2 and len(f) == 1 and len(f[0]['netsh']) == 2, 'blocked for an hour, Windows will lift it', (c, o, e, f))
    s = get('safe.json'); s['blocks'] = (D.datetime.now() - D.timedelta(hours=2)).astimezone().isoformat(); put('safe.json', s); fw = get('firewall.json')
    for r in fw['rules']: r['description'] = 'FireGuard-temp-until:1 x' if 'temp block' in r['name'] else r['description']
    put('firewall.json', fw); g = Gui(); ok(until(lambda: rules() == now), 'time over: lifted by the app as well', rules()); g.kill(); g = None
finally:
    if g: g.kill()
    u.CloseDesktop(C.c_void_p(desk)); shutil.rmtree(root, ignore_errors=True)
print('ALL PASS' if not bad else f'{bad} FAILED'); sys.exit(bad > 0)
