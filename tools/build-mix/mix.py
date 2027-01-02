# Adds many builds to one Lab the way a person does, with the real program (ltl run), and looks whether any got mixed up.
# Also: lets an OLDER Lab add them first, then opens its folder with the new one (an update).
#   python3 mix.py <new ltl> [--from <older ltl>]... [--seeds N]
# The builds are made up: folders as the real ones have them, programs that only look like a game's. Nothing is started.
import json,os,random,re,shutil,subprocess,sys,tempfile,time,zipfile,argparse
# (folder of the release, its programs, how it is added: folder, program (picked itself) or zip)
KNOWN=[('Coroq-1.6.1-windows-x64',['native/coroq-engine']),('vodka-continued-win64',['native/larp']),
 ('LarpSandwich-Native-v0.2.0-experimental-2-win64_2',['bin/larp']),('LarpSandwich-Native-v0.1.9-win64',['bin/larp']),
 ('tequila-0.8.1',['tequila','native/tequila']),('tequila-0.7.2',['tequila','native/tequila']),
 ('suspect-3.0.0',['suspect-classic','suspect-native']),('vcrr-0.6.1',['bin/vcrr']),('visix-1.0.4',['bin/larp']),('visix-1.0.3',['bin/larp']),
 ('GoldenHour-v0.7.1.3',['bin/hustler2']),('darner-2026.12.27.01',['darner']),('lmb-0.8.1',['Larp/bin/larp']),('Nerr 7.2',['runtime/larp']),('Nerr 7.1',['runtime/larp']),
 ('warp-0.1.5-windows',['bin/warp']),('bandaid 1.0.7',['files/bandaid']),('vodka-0.9.2',['app/vodka'])]
# the same builds in folders with names that say little
SAME=[('GTAVI/beer',['beer']),('GTAVI/larp-rtx',['larp-rtx']),('GTAVI/shiraz',['native/shiraz']),('GTAVI/void',['bin/void']),
 ('old/nerr',['bin/larp']),('new/nerr',['bin/larp']),('a/build',['native/larp']),('b/build',['native/larp']),('c/engine',['larp']),('d/engine',['larp']),
 ('My builds/fork 2',['larp']),('My builds/fork/2',['larp']),('My_builds/fork 2',['larp']),('x/game',['bin/larp']),('y/game',['bin/larp']),('E/larp',['larp']),('F/larp',['larp'])]
WORDS=b'\0--execute\0run <game>\0VirtualAlloc2\0MapViewOfFile3\0'
def program(at,name,salt):
    os.makedirs(os.path.dirname(at),exist_ok=True)
    env=re.sub('[^A-Z]','',os.path.basename(at).upper())[:10] or 'LARP'
    b=bytearray(open('/bin/true','rb').read()); b+=WORDS+b'\0'.join((env+'_'+k).encode() for k in('GAME_DIR','VSYNC','FRAME_RATE','CACHE_DIR','DLSS'))+b'\0'+salt.encode()
    b+=b'\0'*((1<<20)+100+len(salt)-len(b)); open(at,'wb').write(b); os.chmod(at,0o755)
def make(top,builds):
    for rel,progs in builds:
        for p in progs: program(os.path.join(top,rel,p),p,rel+p)
        open(os.path.join(top,rel,'README.txt'),'w').write('x')
def snapshot(d): return sorted((os.path.join(r,f),os.path.getsize(os.path.join(r,f)),os.stat(os.path.join(r,f)).st_mtime_ns) for r,_,fs in os.walk(d) for f in fs)
class LabDir:
    def __init__(s,root,game): s.root=root; os.makedirs(root,exist_ok=True); s.n=0; open(root+'/Settings.txt','w').write('GameDir=%s\r\nReportRelay=\r\n'%game); s.game=game
    def ltl(s,exe,*a):
        r=subprocess.run([exe,'--lab',s.root,*a],capture_output=True,text=True,timeout=900,env=dict(os.environ,DISPLAY='')); return r.stdout+r.stderr
    def queue(s,rel,progs,how,games):
        s.n+=1; name=re.sub('[^A-Za-z0-9._-]','-',os.path.basename(rel)); folder=os.path.join(games,rel); l=['add-%s-%04d'%(name,s.n),'WHY=Adds it']
        if how=='zip':
            z=os.path.join(s.root,'..','zips','%s-%d.zip'%(name,s.n)); os.makedirs(os.path.dirname(z),exist_ok=True)
            with zipfile.ZipFile(z,'w') as f:
                for r,_,fs in os.walk(folder):
                    for x in fs: f.write(os.path.join(r,x),os.path.relpath(os.path.join(r,x),os.path.dirname(folder)))
            n=name
            while n in s.taken: n+='-b'
            s.taken.add(n); l+=['REPO='+s.root+'/Data/Builds/'+n,'FETCH='+os.path.abspath(z),'AUTO=1']; where=s.root+'/Data/Builds/'+n
        elif how=='program': l+=['REPO='+os.path.dirname(os.path.join(folder,progs[0])),'PREBUILT=1','EXE='+os.path.join(folder,progs[0])]; where=folder
        else: l+=['REPO='+folder,'AUTO=1']; where=folder
        l+=['LAUNCHER=capture','PREPARE=1','ARGS=--console series-x']
        # (the name typed in the window: none, one of the person's own, or the folder's, which another build can have too)
        typed=None if how=='zip' else s.rnd.choice([None,None,'Mine %d'%s.n]+([] if s.old else [os.path.basename(rel)]))
        if typed: l+=['SHOWN='+typed]
        if how!='program': l+=['COMPILE=0']
        q=s.root+'/Data/Results/Internal/queue'; os.makedirs(q,exist_ok=True); open('%s/0-add-%04d.txt'%(q,s.n),'w').write('\r\n'.join(l)+'\r\n'); s.where.append((where,rel,progs,how,typed))
    taken=set(); where=[]
def main():
    a=argparse.ArgumentParser(); a.add_argument('ltl'); a.add_argument('--from',dest='old',action='append',default=[]); a.add_argument('--seeds',type=int,default=3); a.add_argument('--only',default='',help='only the builds whose folder has this in it'); a.add_argument('--keep',action='store_true'); o=a.parse_args(); bad=0
    for old in [None]+o.old:
        for seed in range(o.seeds):
            top=tempfile.mkdtemp(prefix='mix-'); rnd=random.Random(seed); game=top+'/thegame'; os.makedirs(game); open(game+'/game_scarlett_master.exe','w').write('x')
            games=top+'/Games'; all_=[b for b in KNOWN+SAME if o.only in b[0]]; make(games,all_); before=snapshot(games); lab=LabDir(top+'/Lab',game); lab.taken=set(); lab.where=[]; lab.rnd=rnd; lab.old=old
            order=all_[:]; rnd.shuffle(order)
            for rel,progs in order: lab.queue(rel,progs,rnd.choice(['folder','folder','program','zip']),games)
            out=lab.ltl(old or o.ltl,'run'); res=lab.root+'/Data/Results/Internal'
            if old: sets=play_settings(lab,old); time.sleep(11); out+=lab.ltl(o.ltl,'run')   # (a folder made in the last seconds counts as still being copied)
            said=[json.loads(l) for l in lab.ltl(o.ltl,'builds').splitlines() if l.startswith('{')]
            faults=check(lab,said,out,res)
            if old: faults+=settings_kept(lab,said,sets)
            if snapshot(games)!=before: faults.append('a build folder was changed')
            if not faults: faults=moved(lab,o.ltl,games,rnd)
            print(('ok   ' if not faults else 'BAD  ')+('update from %s'%old if old else 'new Lab')+', order %d: %d added'%(seed,len(all_)));
            for f in faults: print('     '+f)
            bad+=bool(faults)
            if o.keep or faults: print('     '+top)
            else: shutil.rmtree(top)
    sys.exit(bad>0)
# What a person does with the folders later: renamed, moved, two names swapped, another build put beside with a name that is taken. Every
# build must keep its ID, and with it the name shown, Play settings, shaders and results.
def moved(lab,ltl,games,rnd):
    faults=[]; data=lab.root+'/Data'; res=data+'/Results/Internal'; own=data+'/Builds'
    def now(): return [json.loads(l) for l in lab.ltl(ltl,'builds').splitlines() if l.startswith('{')]
    def key(b): return made_for(b['exe'])+'|'+os.path.basename(b['exe'])+('|zip' if '/Data/Builds/' in b['exe'] else '')
    old={key(b):b for b in now()}; ids={}
    for k,b in old.items(): ids.setdefault(b['id'],[]).append(k)
    if None in ids: return ['no ID: '+', '.join(ids[None])]
    for i,ks in ids.items():
        if len({k.split('|')[0]+k[-4:] for k in ks})>1: faults.append('one ID for several builds: '+', '.join(ks))
    os.makedirs(data+'/PlaySettings',exist_ok=True)
    for b in old.values():
        base=b['tested_as'].split(' (')[0]; os.makedirs(data+'/Cache/'+b['cache'],exist_ok=True); open(data+'/Cache/'+b['cache']+'/mark.txt','w').write(b['id']); open(data+'/PlaySettings/'+base+'.txt','w').write('MARK='+b['id'])
    mine=sorted({b['dir'].split('/Data/Builds/')[1].split('/')[0] for b in old.values() if '/Data/Builds/' in b['dir']}); rnd.shuffle(mine)
    a,b,c=mine[:3]; os.rename(own+'/'+a,own+'/renamed by hand')                                           # one renamed
    os.rename(own+'/'+b,own+'/x'); os.rename(own+'/'+c,own+'/'+b); os.rename(own+'/x',own+'/'+c)            # two names swapped
    where={rel:how for _,rel,_,how,_ in lab.where}; theirs=[r for r in where if where[r]!='zip' and r.count('/')==0]; rnd.shuffle(theirs)
    os.rename(games+'/'+theirs[0],games+'/'+theirs[0]+' new')                                               # one of the person's renamed where it is
    os.makedirs(games+'/deep/er'); os.rename(games+'/'+theirs[1],games+'/deep/er/other name'); progs=dict(KNOWN+SAME)[theirs[1]]   # one moved far away, then added again
    taken=[x for k,x in old.items() if k.split('|')[0]==theirs[2] and not k.endswith('zip')][0]['tested_as'].split(' (')[0]; program(own+'/'+taken+'/bin/larp','bin/larp','by hand '+taken)   # another build with a name that is taken
    time.sleep(11); lab.ltl(ltl,'run'); said=now()
    if any('/'+theirs[1]+'/' in x['exe'] for x in said): faults.append('listed though it is gone: '+theirs[1])
    lab.rnd=type('R',(),{'choice':lambda s,l:'other-name'})(); lab.queue('deep/er/other name',progs,'folder',games); lab.ltl(ltl,'run'); said=now()
    hand=lambda x: b'\0by hand ' in open(x['exe'],'rb').read()
    new={key(x):x for x in said if not hand(x)}
    for k,x in old.items():
        n=new.get(k) or next((x for j,x in new.items() if j.split('|')[0]==k.split('|')[0]==theirs[1] and not j.endswith('zip')),None)   # (added again by its folder: listed by its first program)
        if not n: faults.append('gone after the move: '+k); continue
        if n['id']!=x['id']: faults.append('another ID: %s, %s was %s'%(k,n['name'],x['name']))
        for f in ('Cache/'+n['cache']+'/mark.txt','PlaySettings/'+n['tested_as'].split(' (')[0]+'.txt'):
            got=open(data+'/'+f).read() if os.path.exists(data+'/'+f) else 'nothing'
            if got.replace('MARK=','')!=x['id']: faults.append('not its own %s: %s (%s) has %s'%(f,k,n['name'],got))
        if x['shown'].startswith('Mine') and n['shown']!=x['shown']: faults.append('the name given is lost: %s is %s'%(x['shown'],n['shown']))
    if not any(x['name'].split(' (')[0]==taken and x not in new.values() for x in said): faults.append('the build put in Builds by hand is not listed: '+taken)
    if len({x['name'].lower() for x in said})!=len(said): faults.append('a name twice after the move')
    ids=open(res+'/build-ids.json').read(); lab.ltl(ltl,'run')
    if open(res+'/build-ids.json').read()!=ids or now()!=said: faults.append('something changed again though nothing was moved')
    return faults
# Play settings saved in the older Lab, one file for each name: they must go with the build. A name that several builds had can't tell whose they were
def play_file(lab,name): return lab.root+'/Data/PlaySettings/'+re.sub(r'[\\/:*?"<>|]','_',name)+'.txt'
def play_settings(lab,old):
    had={}; os.makedirs(lab.root+'/Data/PlaySettings',exist_ok=True)
    for l in lab.ltl(old,'builds').splitlines():
        if l.startswith('{') and json.loads(l).get('exe'): b=json.loads(l); had.setdefault(b['name'],set()).add(os.path.realpath(b['exe']))
    for n in had: open(play_file(lab,n),'w').write('KEPT_FOR=%s\r\n'%n)
    return had
def settings_kept(lab,said,had):
    now={os.path.realpath(b['exe']):b['name'] for b in said if b.get('exe')}; faults=[]; whole=shared=0
    for n,exes in had.items():
        names={now.get(e) for e in exes}
        bare=re.sub(r' \([^()]*\)$','',n)
        if len({made_for(e) for m,es in had.items() if re.sub(r' \([^()]*\)$','',m)==bare for e in es})>1: shared+=1; continue
        for new in names:
            f=play_file(lab,new) if new else None
            if f and os.path.exists(f) and open(f).read().strip()=='KEPT_FOR='+n: whole+=1
            else: faults.append('Play settings lost: %s, now %s'%(n,new))
    print('     Play settings: %d kept, %d names that several builds had'%(whole,shared)); return faults
def made_for(exe):
    t=open(exe,'rb').read().rstrip(b'\0').rsplit(b'\0',1)[1].decode(); return t[:-len(max((p for r,ps in KNOWN+SAME for p in ps if t.endswith(p) and (r+p)==t),key=len))]
def alone(lab,rel,progs): return not re.search('native|engine|game|nerr/|build|GTAVI|fork|larp$',rel+'/'+progs[0].rsplit('/',1)[0])
def check(lab,said,out,res):
    faults=[]; builds=said
    if os.environ.get('SHOW'): print(json.dumps(said,indent=0))
    names={}; owner={}; tested={}; shown={}
    for b in builds or []: names.setdefault((b.get('name')or'').lower(),[]).append(b)
    for n,l in names.items():
        if len(l)>1: faults.append('name twice: '+n)
    exes={os.path.realpath(b['exe']):b for b in builds or [] if b.get('exe')}
    for where,rel,progs,how,typed in lab.where:
        its=[b for e,b in exes.items() if made_for(e)==rel and ('/Data/Builds/' in e)==(how=='zip')]
        if not its: faults.append('gone: %s (%s)'%(rel,how)); continue
        if any(b['hidden'] for b in its): faults.append('hidden: '+rel)
        if len({b['cache'].lower() for b in its})>1: faults.append('one build, two caches: '+rel)
        wrong=[b['shown'] for b in its if b['shown'].startswith('Mine') and (not typed or typed not in b['shown'])]
        if wrong: faults.append("another build's name: %s, shown as %s"%(rel,wrong))
        # (an older Lab kept one name for all builds in folders called alike: only the last one typed is left)
        if typed and typed.startswith('Mine') and (not lab.old or alone(lab,rel,progs)) and not any(typed in b['shown'] for b in its): faults.append('the name given is lost: %s, %s, shown as %s'%(rel,typed,its[0]['shown']))
        owner.setdefault(its[0]['cache'].lower(),set()).add(where); tested.update({}); [tested.setdefault(b['tested_as'].lower(),set()).add(b['exe']) for b in its]; [shown.setdefault(b['shown'].lower(),set()).add(where) for b in its]
        print('     %-55s %-9s %s'%(rel,how,'; '.join(b['name']+' = '+b['shown'] for b in its))) if os.environ.get('SHOW') else None
    for what,d in(('cache folder',owner),('result name',tested),('name shown',shown)):
        for n,w in d.items():
            if len(w)>1: faults.append('one %s for several builds: %s: %s'%(what,n,', '.join(sorted(x.split('/Games/')[-1] for x in w))))
    return faults
if __name__=='__main__': main()
