import sys, os, time, json, threading, subprocess, shutil, html, winreg, traceback
from http.server import ThreadingHTTPServer, BaseHTTPRequestHandler
from pathlib import Path
import psutil
ROOT=Path.cwd(); SHOTS=ROOT/'shots'; SHOTS.mkdir(exist_ok=True); MEDIA=ROOT/'media'; MEDIA.mkdir(exist_ok=True)
APP=ROOT/'out/app/Yoink.exe'; PROBE=ROOT/'out/probe/probe.exe'; YT=ROOT/'tools/yt-dlp.exe'; FF=ROOT/'tools/ffmpeg.exe'
OUT=ROOT/'dl'; OUT.mkdir(exist_ok=True); B='http://127.0.0.1:8123'
TITLES={'plain':'Plain title','win':'What is this? Part 1: "Quoted" | Finale','cjk':'日本語の動画 🎬','accent':'Café déjà vu','long':'A very long title '*12,'emoji':'🎬🎉'*80,'cancel':'Slow one','webp':'WebP thumb','orig':'Webm source'}
class H(BaseHTTPRequestHandler):
    def log_message(self,*a): pass
    def do_HEAD(self): self.go(False)
    def do_GET(self): self.go(True)
    def go(self,body):
        p=self.path.split('?')[0].strip('/').split('/')
        try:
            if p[0] in('p','slowp') and p[1] in TITLES:
                if p[0]=='slowp': time.sleep(6)
                k=p[1]; v='slow.mp4' if k=='cancel' else 'v.mp4'; t='t.webp' if k=='webp' else 't.jpg'; v='v.webm' if k=='orig' else v
                d=f'<html><head><meta charset="utf-8"><title>{html.escape(TITLES[k])}</title><meta property="og:title" content="{html.escape(TITLES[k])}"><meta property="og:image" content="{B}/{t}"><meta property="og:video" content="{B}/{v}"></head></html>'.encode()
                return self.send(d,'text/html; charset=utf-8',body)
            f=MEDIA/('v.mp4' if p[0]=='slow.mp4' else p[0])
            if f.is_file(): return self.send(f.read_bytes(),{'.webm':'video/webm','.mp4':'video/mp4','.jpg':'image/jpeg','.webp':'image/webp'}[f.suffix],body,p[0]=='slow.mp4')
            self.send_error(404)
        except (ConnectionError,OSError): pass
    def send(self,d,ct,body,slow=False):
        self.send_response(200); self.send_header('Content-Type',ct); self.send_header('Content-Length',str(len(d))); self.end_headers()
        if not body: return
        if not slow: self.wfile.write(d); return
        for i in range(0,len(d),16384): self.wfile.write(d[i:i+16384]); time.sleep(.2)
def media():
    r=lambda *a: subprocess.run([str(FF),'-loglevel','error','-y',*a],check=True)
    r('-f','lavfi','-i','testsrc2=d=8:s=1280x720:r=30','-f','lavfi','-i','sine=d=8','-c:v','libx264','-preset','ultrafast','-c:a','aac',str(MEDIA/'v.mp4'))
    r('-f','lavfi','-i','testsrc2=d=1:s=1280x720','-frames:v','1',str(MEDIA/'t.jpg')); r('-i',str(MEDIA/'t.jpg'),str(MEDIA/'t.webp'))
    r('-f','lavfi','-i','testsrc2=d=2:s=320x240','-c:v','libvpx',str(MEDIA/'v.webm'))
    print('media bytes',(MEDIA/'v.mp4').stat().st_size)
    threading.Thread(target=ThreadingHTTPServer(('127.0.0.1',8123),H).serve_forever,daemon=True).start()
def sect(s): print(f'\n===== {s}')
def step(name,fn):
    sect(name)
    try: fn()
    except Exception: traceback.print_exc()
def run(*a,**k):
    r=subprocess.run([str(x) for x in a],capture_output=True,timeout=90,**k); return r
SET=Path(os.environ['APPDATA'])/'Yoink/settings.json'
def settings(**k): SET.parent.mkdir(exist_ok=True); SET.write_text(json.dumps(dict({'DownloadDirectoryPath':str(OUT),'CustomYtDlpPath':str(YT),'CustomFFmpegPath':str(FF)},**k)))
def theme(dark):
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER,r'Software\Microsoft\Windows\CurrentVersion\Themes\Personalize') as k: winreg.SetValueEx(k,'AppsUseLightTheme',0,winreg.REG_DWORD,0 if dark else 1)
class UI:
    def __init__(s):
        from pywinauto import Application
        s.p=subprocess.Popen([str(APP)]); s.app=Application(backend='uia').connect(process=s.p.pid,timeout=30)
        s.w=s.app.window(title='Yoink!'); s.w.wait('visible',30); s.w.set_focus(); time.sleep(2)
    def shot(s,n,w=None):
        from PIL import ImageGrab
        w=w or s.w; r=w.rectangle(); ImageGrab.grab(bbox=(r.left,r.top,r.right,r.bottom)).save(SHOTS/f'{n}.png'); print('shot',n)
    def url(s,u): s.w.child_window(control_type='Edit').set_edit_text(u)
    def edit(s): return s.w.child_window(control_type='Edit')
    def texts(s): return [t.window_text() for t in s.w.descendants(control_type='Text')]
    def names(s): return [(b.element_info.control_type,b.window_text()) for b in s.w.descendants() if b.element_info.control_type in('Button','ComboBox','Edit','ListItem','CheckBox')]
    def btn(s,n): return s.w.child_window(title=n,control_type='Button',found_index=0)
    def wait(s,pred,t=40):
        e=time.time()+t
        while time.time()<e:
            x=s.texts()
            if pred(x): return x
            time.sleep(.2)
        print('  TIMEOUT; texts:',s.texts()); return None
    def enter(s): s.edit().set_focus(); s.edit().type_keys('{ENTER}')
    def get(s,u,done=lambda x:any('.mp4' in t for t in x)): s.url(u); time.sleep(.3); s.enter(); return s.wait(done,60)
    def kill(s):
        for q in ytp(): q.kill()
        s.p.kill(); s.p.wait(); time.sleep(1)
def ytp(): return [q for q in psutil.process_iter(['name']) if q.info['name'] and q.info['name'].lower().startswith('yt-dlp')]
def cpu(p,sec=8):
    q=psutil.Process(p.pid); a=sum(q.cpu_times()[:2]); time.sleep(sec); return (sum(q.cpu_times()[:2])-a)/sec*100

def core():
    media()
    def titles():
        for k in ('plain','accent','win','cjk'):
            d=OUT/k; print(k,'title =',TITLES[k]); print(run(PROBE,'dl',YT,FF,d,'Mp4',f'{B}/p/{k}').stdout.decode('utf8','replace').rstrip()); print('  on disk:',[f.name for f in d.glob('*')])
    step('Unicode / punctuation titles',titles)
    def enc():
        for x in ([],['--encoding','utf-8']):
            r=run(YT,'--no-warnings','-s','--print','filename','-o','%(title)s.%(ext)s',f'{B}/p/win',env=dict(os.environ,PYTHONUTF8='1',PYTHONUNBUFFERED='1')); 
            if x: r=run(YT,*x,'--no-warnings','-s','--print','filename','-o','%(title)s.%(ext)s',f'{B}/p/win')
            print(x or 'app env (PYTHONUTF8=1)',r.stdout,r.stderr[-300:])
    step('yt-dlp.exe raw output bytes: PYTHONUTF8 vs --encoding utf-8',enc)
    def longp():
        k=winreg.CreateKey(winreg.HKEY_LOCAL_MACHINE,r'SYSTEM\CurrentControlSet\Control\FileSystem'); print('LongPathsEnabled was',winreg.QueryValueEx(k,'LongPathsEnabled')[0])
        winreg.SetValueEx(k,'LongPathsEnabled',0,winreg.REG_DWORD,0)
        for sub,t in (('L','long'),('L','emoji'),('Videos/My YouTube Downloads/Season One Collection','long'),('Videos/My YouTube Downloads/Season One Collection','emoji')):
            d=OUT/t/sub; print('folder length',len(str(d))); print(run(PROBE,'dl',YT,FF,d,'Mp4',f'{B}/p/{t}').stdout.decode('utf8','replace').rstrip()); print('  on disk:',[(len(str(f)),f.name[-30:]) for f in d.glob('*')])
        winreg.SetValueEx(k,'LongPathsEnabled',0,winreg.REG_DWORD,1)
    step('Long titles on default Windows (LongPathsEnabled=0)',longp)
    def cmdshim():
        c=ROOT/'shim'; c.mkdir(); (c/'yt-dlp.cmd').write_text('@echo hi'); print(run(PROBE,'locate',c/'yt-dlp.cmd').stdout.decode()[:200])
    step('.cmd custom path must be refused',cmdshim)
    step('Original + webm',lambda:print(run(PROBE,'dl',YT,FF,OUT/'orig','Original',f'{B}/p/orig').stdout.decode('utf8','replace'),[f.name for f in (OUT/'orig').glob('*')]))
    def known():
        d=ROOT/'MovedDownloads'; d.mkdir()
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER,r'Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders',0,winreg.KEY_SET_VALUE) as k: winreg.SetValueEx(k,'{374DE290-123F-4565-9164-39C4925E467B}',0,winreg.REG_EXPAND_SZ,str(d))
        print(run(PROBE,'downloads').stdout.decode())
    step('Relocated Downloads folder',known)
    def yt():
        return
        for x in ([],['--js-runtimes','node']):
            r=run(YT,*x,'-s','--no-playlist','--print','%(title)s | %(height)s | formats=%(formats.:.format_id)s','https://www.youtube.com/watch?v=jNQXAC9IVRw'); print(x or 'as the app calls it',r.returncode,r.stdout.decode('utf8','replace')[:300],r.stderr.decode('utf8','replace')[:900])
    step('YouTube with node only',yt)

def visual():
    media(); settings(); u=UI()
    step('empty',lambda:(u.shot('01-empty-light'),print(u.names())))
    def prev(): u.url(f'{B}/p/win'); u.wait(lambda x:any('Part 1' in t for t in x)); time.sleep(1); u.shot('02-preview')
    step('preview',prev)
    def dl(): u.enter(); print(u.wait(lambda x:any('.mp4' in t for t in x),60)); time.sleep(1); u.shot('03-completed')
    step('download with ? : " | title',dl)
    def openf():
        t0={q.pid for q in psutil.process_iter()}; u.btn('Open Video').invoke(); time.sleep(4)
        from pywinauto import Desktop
        print('windows after Open Video:',[(w.window_text(),w.class_name()) for w in Desktop(backend='win32').windows() if w.window_text()]); u.w.set_focus()
    step('open video (non-ASCII filename)',openf)
    def err(): u.url(f'{B}/missing/page/that/does/not/exist'); time.sleep(.3); u.enter(); x=u.wait(lambda x:any('404' in t for t in x),60); print(x); time.sleep(.5); u.shot('04-failed')
    step('failed row',err)
    def webp(): u.url(f'{B}/p/webp'); u.wait(lambda x:any('WebP' in t for t in x)); time.sleep(1.5); u.shot('05-webp-preview')
    step('webp thumb',webp)
    def slow():
        u.url(f'{B}/p/cancel'); time.sleep(.3); u.enter(); time.sleep(1); u.shot('06-preparing'); print(u.wait(lambda x:any('ETA' in t for t in x),60)); u.shot('07-downloading'); print('node flag passed:',[c for q in ytp() for c in q.cmdline() if c.startswith('node:')])
        u.btn('Cancel Download').invoke(); time.sleep(2); print('yt-dlp left after cancel:',len(ytp())); u.shot('08-cancelled')
    step('slow download + cancel',slow)
    def bad(): u.url('not a url'); time.sleep(.5); u.shot('09-invalid')
    step('invalid',bad)
    def sett():
        u.w.child_window(title='Settings',control_type='Button').click_input(); time.sleep(1.5); s=u.app.window(title='Settings') if u.app.window(title='Settings').exists() else u.w.child_window(title='Settings',control_type='Window')
        u.shot('10-settings-general',s); print([(b.element_info.control_type,b.window_text()) for b in s.descendants() if b.element_info.control_type in('Button','ComboBox','CheckBox','TabItem')])
        s.child_window(title='Tools',control_type='TabItem').select(); time.sleep(2); u.shot('11-settings-tools',s); s.close()
    step('settings',sett)
    def sel(): c=u.w.descendants(control_type='ComboBox')[1]; c.expand(); time.sleep(.5); [i for i in u.w.descendants(control_type='ListItem') if i.window_text()=='MKV'][0].select(); time.sleep(.5); print('saved container:',json.loads(SET.read_text())['DefaultContainer']); u.shot('10b-mkv')
    step('pick MKV',sel)
    def paste():
        subprocess.run('echo '+B+'/p/plain Check this out| clip',shell=True); u.btn('Paste').invoke(); time.sleep(1); u.enter(); print(u.wait(lambda x:any('Plain title [v].mkv' in t for t in x),60))
    step('paste link + text, download',paste); u.kill()
    def dark():
        theme(True); settings(DefaultQuality='AudioOnly',DefaultAudioFormat='Mp3High'); v=UI(); v.shot('12-dark-audio'); v.get(f'{B}/p/plain',lambda x:any('.mp3' in t for t in x)); time.sleep(1); v.shot('13-dark-audio-done')
        c=v.w.descendants(control_type='ComboBox')[0]; c.expand(); time.sleep(.7); v.shot('14-dark-combo'); print('combo items as a screen reader hears them:',[i.window_text() for i in v.w.descendants(control_type='ListItem')] or [i.window_text() for i in c.descendants(control_type='ListItem')]); c.collapse()
        import ctypes; r=v.w.rectangle(); ctypes.windll.user32.MoveWindow(v.w.handle,r.left,r.top,540,480,True); time.sleep(1); v.shot('15-dark-min-size')
        theme(False); import ctypes; ctypes.windll.user32.SendMessageTimeoutW(0xffff,0x1a,0,ctypes.c_wchar_p('ImmersiveColorSet'),2,1000,None); time.sleep(2); v.shot('16-live-theme-switch'); v.kill()
    step('dark/audio/min size',dark)

def behavior():
    media(); settings()
    def idle():
        u=UI(); time.sleep(3); print('CPU%% (of one core) idle, fresh start: %.1f'%cpu(u.p)); u.get(f'{B}/p/plain'); time.sleep(3); print('CPU%% idle, 1 finished row: %.1f'%cpu(u.p))
        for i in range(4): u.get(f'{B}/p/plain?{i}',lambda x,i=i:sum('.mp4' in t for t in x)>=i+2)
        time.sleep(3); print('CPU%% idle, 5 finished rows: %.1f'%cpu(u.p)); u.btn('Clear finished downloads').invoke(); time.sleep(3); print('CPU%% idle, after Clear finished: %.1f'%cpu(u.p)); u.kill()
    step('idle CPU',idle)
    def spin():
        u=UI(); u.url(f'{B}/slowp/plain'); time.sleep(3); print('before edit:',[t for t in u.texts() if 'Fetching' in t]); u.edit().set_focus(); u.edit().type_keys('{END}{SPACE}',with_spaces=True); time.sleep(20)
        print('20s after typing a trailing space:',[t for t in u.texts() if 'Fetching' in t or 'Plain' in t],'yt-dlp running:',len(ytp())); u.shot('20-stuck-spinner'); u.kill()
    step('trailing space while preview loads',spin)
    def race():
        u=UI(); u.url(f'{B}/p/cancel'); time.sleep(.3); u.enter(); u.wait(lambda x:any('ETA' in t for t in x),60); bad=0
        for i in range(6):
            u.btn('Cancel Download').wrapper_object().invoke(); u.btn('Retry Download').wrapper_object().invoke(); time.sleep(3); x=u.texts(); n=len(ytp()); f=any('Download failed' in t for t in x); bad+=f; print(i,'failed-shown',f,'yt-dlp procs',n)
            if f: u.shot('21-race'); break
            u.wait(lambda x:any('ETA' in t for t in x),60)
        u.kill()
    step('cancel then immediately retry',race)
    def close():
        u=UI(); u.url(f'{B}/p/cancel'); time.sleep(.3); u.enter(); u.wait(lambda x:any('ETA' in t for t in x),60); print('procs before close',len(ytp())); u.w.close(); time.sleep(2); print('app exited',u.p.poll() is not None)
        for t in (0,5,10): time.sleep(5 if t else 0); print(f'  +{t+2}s yt-dlp procs {len(ytp())}; files',[(f.name,f.stat().st_size) for f in OUT.glob('Slow*')])
        for q in ytp(): q.kill()
    step('close window mid-download',close)

def picks():
    media(); settings(); u=UI()
    st=lambda k: json.loads(SET.read_text(encoding='utf8')).get(k)
    def webp(): u.url(f'{B}/p/webp'); u.wait(lambda x:any('WebP' in t for t in x)); time.sleep(1); u.shot('40-webp')
    step('webp placeholder',webp)
    def mouse():
        from pywinauto import mouse as m
        r=u.w.descendants(control_type='ComboBox')[1].rectangle(); m.click(coords=(r.left+30,(r.top+r.bottom)//2)); time.sleep(1)
        it=[(i.window_text(),i.rectangle()) for i in u.w.descendants(control_type='ListItem') if i.rectangle().width()>0]; print([t for t,_ in it]); u.shot('41-open')
        q=[x for t,x in it if 'MKV' in t][0]; m.click(coords=(q.left+20,(q.top+q.bottom)//2)); time.sleep(1); print('mouse pick ->',st('DefaultContainer')); u.shot('42-mkv')
    step('mouse pick',mouse)
    def keys():
        c=u.w.descendants(control_type='ComboBox')[0]; c.set_focus(); time.sleep(.3); from pywinauto.keyboard import send_keys; send_keys('720'); time.sleep(1); print('typing 720 ->',st('DefaultQuality')); send_keys('{DOWN}'); time.sleep(.5); print('down ->',st('DefaultQuality'))
    step('keyboard pick',keys)
    def paste():
        subprocess.run('echo '+B+'/p/plain Check this out| clip',shell=True); u.btn('Paste').invoke(); time.sleep(1); print('url box:',u.edit().window_text() or u.edit().get_value()); u.enter(); print(u.wait(lambda x:any('Plain title [v].mkv' in t for t in x),40))
    step('paste link + text, download as MKV',paste)
    def browser():
        u.w.child_window(title='Settings',control_type='Button').click_input(); time.sleep(1.5); s=u.w.child_window(title='Settings',control_type='Window'); s.child_window(title='Use cookies from browser',control_type='CheckBox').toggle(); time.sleep(1); c=s.child_window(title='Browser',control_type='ComboBox'); c.set_focus(); from pywinauto.keyboard import send_keys; send_keys('fire'); time.sleep(1); print('browser ->',st('BrowserName')); u.shot('43-browser',s); s.close()
    step('browser pick',browser); u.kill()
    def restart(): v=UI(); time.sleep(1); v.shot('44-restart'); print('settings after restart',st('DefaultContainer'),st('DefaultQuality'),st('BrowserName')); v.kill()
    step('choices survive restart',restart)

def published():
    settings(); q=subprocess.Popen([str(ROOT/'pub/Yoink.exe')]); time.sleep(12); from pywinauto import Desktop
    print('running',q.poll() is None,[w.window_text() for w in Desktop(backend='win32').windows() if w.window_text()=='Yoink!']); q.kill()

def update():
    media()
    def tab(u):
        u.w.child_window(title='Settings',control_type='Button').click_input(); time.sleep(1.5); s=u.w.child_window(title='Settings',control_type='Window'); s.child_window(title='Tools',control_type='TabItem').select(); time.sleep(2); return s
    def bad():
        c=ROOT/'stub'; c.mkdir(); shutil.copy(r'C:\Windows\System32\where.exe',c/'yt-dlp.exe'); settings(CustomYtDlpPath=str(c/'yt-dlp.exe')); u=UI(); s=tab(u)
        s.child_window(title='Update yt-dlp',control_type='Button').invoke(); time.sleep(4); print('after FAILED update:',[t.window_text() for t in s.descendants(control_type='Text')][-6:]); u.shot('22-failed-update',s); u.kill()
    step('failed update',bad)
    def old():
        settings(CustomYtDlpPath=str(ROOT/'tools/old/yt-dlp.exe')); u=UI(); time.sleep(8); print('old yt-dlp download:',u.get(f'{B}/p/win')); s=tab(u); s.child_window(title='Update yt-dlp',control_type='Button').invoke(); time.sleep(35); print('after real update:',[t.window_text() for t in s.descendants(control_type='Text')]); u.shot('23-real-update',s); u.kill()
    step('old yt-dlp works, then updates',old)

def install():
    print(run(PROBE,'locate').stdout.decode()); u=UI(); u.shot('30-banner-ytdlp'); print(u.texts()[:6])
    def inst():
        u.btn('Install').invoke(); seen=[]; e=time.time()+240
        while time.time()<e:
            x=u.texts()[1:3]
            if x not in seen: seen.append(x)
            if len(seen)==4: u.shot('31-installing')
            if any('installed successfully' in t or 'Installation failed' in t for t in u.texts()) or not any('yt-dlp is needed' in t for t in u.texts()): break
            time.sleep(.3)
        print('banner texts seen:',seen[:12],'...',seen[-3:]); time.sleep(3); u.shot('32-after-install'); print(u.texts()[:8]); print(run(PROBE,'locate').stdout.decode())
    step('install via banner',inst)
    def upd():
        u.w.child_window(title='Settings',control_type='Button').click_input(); time.sleep(1.5); s=u.w.child_window(title='Settings',control_type='Window'); s.child_window(title='Tools',control_type='TabItem').select(); time.sleep(3); u.shot('33-tools',s)
        s.child_window(title='Update yt-dlp',control_type='Button').invoke(); time.sleep(20); print([t.window_text() for t in s.descendants(control_type='Text')]); u.shot('34-update',s)
    step('update via winget',upd); u.kill()
def extra():
    media()
    def inj():
        c=ROOT/'shim'; c.mkdir(); (c/'yt-dlp.cmd').write_text(f'@"{YT}" %*\r\n'); m=c/'INJECTED.txt'; (c/'yoinkmark.cmd').write_text(f'@echo ran> "{m}"\r\n')
        print(run(PROBE,'meta',c/'yt-dlp.cmd',f'{B}/p/plain').stdout.decode('utf8','replace')); print('marker before:',m.exists())
        print(run(PROBE,'meta',c/'yt-dlp.cmd',f'{B}/p/plain?a=1&yoinkmark').stdout.decode('utf8','replace')); print('command after & in URL was executed:',m.exists())
    step('.cmd yt-dlp + URL with &',inj)
    import ctypes; U=ctypes.windll.user32
    def small():
        theme(True); settings(DefaultQuality='AudioOnly',DefaultAudioFormat='Mp3Low'); v=UI(); r=v.w.rectangle(); U.MoveWindow(v.w.handle,r.left,r.top,540,480,True); time.sleep(1); v.shot('15-min-size-audio')
        theme(False); U.SendMessageTimeoutW(0xffff,0x1a,0,ctypes.c_wchar_p('ImmersiveColorSet'),2,1000,None); time.sleep(2); v.shot('16-live-theme-switch'); v.kill()
    step('min size + live theme',small)
    def upd():
        from pywinauto import mouse
        c=ROOT/'stub'; c.mkdir(); (c/'yt-dlp.cmd').write_text('@echo off\r\nif "%1"=="--version" (echo 2020.01.01& exit /b 0)\r\necho ERROR: Unable to write to yt-dlp.exe; try running as administrator\r\nexit /b 100\r\n'); settings(CustomYtDlpPath=str(c/'yt-dlp.cmd')); u=UI()
        u.w.child_window(title='Settings',control_type='Button').click_input(); time.sleep(1.5); s=u.w.child_window(title='Settings',control_type='Window'); s.child_window(title='Tools',control_type='TabItem').select(); time.sleep(1.5); r=s.rectangle()
        mouse.click(coords=(r.left+363,r.top+165)); time.sleep(4); u.shot('22-failed-update',s); u.kill()
    step('failed update message',upd)
def cpuab():
    media(); settings(); u=UI(); time.sleep(4); print('fresh %.1f'%cpu(u.p,10))
    for i in range(5): u.get(f'{B}/p/plain?{i}',lambda x,i=i:sum('.mp4' in t for t in x)>=i+1)
    time.sleep(4); print('5 finished rows: %.1f %.1f'%(cpu(u.p,10),cpu(u.p,10))); u.kill()
cpuab_fixed=cpuab
globals()[sys.argv[1]]()
