# windows.py <results folder>: the Windows runs (PresentMon's csv) in the same line as ft.py prints for Linux
import csv,glob,os,statistics as st,sys
for f in sorted(glob.glob(sys.argv[1]+'/*[0-9].csv'),key=lambda f:(-int(os.path.basename(f).split('-')[0]),f)):
    r=list(csv.DictReader(open(f,encoding='utf-8-sig'))); num=lambda k:[float(x[k]) for x in r if x.get(k) not in (None,'','NA')]
    g=sorted(num('MsBetweenPresents')); s=num('MsUntilDisplayed'); n=max(1,len(g)//100)
    if not g: print(os.path.basename(f),'no frames'); continue
    print(f"load {os.path.basename(f).split('-')[0]}: {len(s)/(sum(g)/1000):5.1f} shown/s, {1000/st.mean(g):6.1f} fps, median {st.median(g):5.2f} ms, 1% low {1000/(sum(g[-n:])/n):5.1f}, worst {g[-1]:5.1f} ms; present to shown "+(f"median {st.median(s):5.1f} ms, 95% {sorted(s)[int(len(s)*.95)]:5.1f} ({len(s)} of {len(g)})" if s else 'not told')+', '+', '.join(sorted({x['PresentMode'] for x in r})))
