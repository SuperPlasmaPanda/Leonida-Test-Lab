# reads the Lab's frame timer of the running test game for some seconds: frame times, 1% low, present to shown
import glob,mmap,os,struct,subprocess,sys,time,statistics as st
pid=None
for _ in range(100):
    p=subprocess.run(['pgrep','-f','g/testgame run'],capture_output=True,text=True).stdout.split(); p=[x for x in p if os.path.exists(f'/dev/shm/LTL-frames-{x}')]
    if p: pid=p[-1]; break
    time.sleep(.1)
if not pid: sys.exit('no timer')
time.sleep(float(sys.argv[1])); F=open(f'/dev/shm/LTL-frames-{pid}','r+b'); m=mmap.mmap(F.fileno(),0); u=lambda a: struct.unpack_from('<Q',m,a)[0]; at=u(16); f=[]; end=time.time()+float(sys.argv[2])
while time.time()<end:
    struct.pack_into('<q',m,32,time.monotonic_ns()); time.sleep(.05)
    while at<u(24):
        r=struct.unpack_from('<7qIIiIQQQ',m,64+(at%16384)*96)
        if r[13]==at+1: f.append(r)
        at+=1
g=sorted((b[0]-a[0])/1e6 for a,b in zip(f,f[1:])); n=max(1,len(g)//100); low=1000/(sum(g[-n:])/n); s=[(x[6]-x[0])/1e6 for x in f if x[6]>x[0]]; c=sorted(x[6] for x in f if x[6]>x[0])
r=len({x[6] for x in f if x[6]>x[0]})/max(1e-9,(f[-1][0]-f[0][0])/1e9); print(f"{r:5.1f} shown/s, {1000/st.mean(g):6.1f} fps, median {st.median(g):5.2f} ms, 1% low {low:5.1f}, worst {g[-1]:5.1f} ms; present to shown "+(f"median {st.median(s):5.1f} ms, 95% {sorted(s)[int(len(s)*.95)]:5.1f} ({len(s)} of {len(f)})" if s else "not told"))
