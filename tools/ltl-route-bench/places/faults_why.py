"""How people and vehicles come and go in the files of faults.py: by which of the game's marks, how far off, how fast they fade in; and each stiff one
in full.  faults_why.py <file>-watch.txt [...]"""
import sys, collections as C, statistics as S
import faults as F
def looks(th, a, b): return " ".join(f"{l.t:.2f}:a{l.alpha:.0f}v{l.visible:.0f}f{int(l.fade):X}s{'-' if l.stiff is None else int(l.stiff)}{'S' if l.seated else ''}d{int(l.does)%1000}" for l in th.looks if a <= l.t <= b)[:420]
for path in sys.argv[1:]:
    for z in F.read(open(path, encoding="utf-8")):
        s0 = z.cams[0][0]; print("==", z.name, z.whose, "from", s0)
        for grp in ("people", "cars"):
            T = [t for t in z.things.values() if (t.kind in F.PEOPLE) == (grp == "people") and t.looks]
            why, dist, when, n, step = C.Counter(), C.defaultdict(list), C.defaultdict(C.Counter), 0, []
            for th in T:
                L = th.looks
                for i, l in enumerate(L):
                    was = i > 0 and th.there(L[i-1])
                    if th.there(l) and not was and l.t > s0 + .05:
                        d, inside = z.view(l.t, l[1:4])
                        if not inside: continue
                        n += 1; p = L[i-1] if i else None
                        w = "new" if not p else "from under ground" if p.z <= F.HIDDEN else "was unseen (visible 0)" if not p.visible else "alpha 0"
                        w += (" mark the look before" if p and F.coming(p) and l.t - p.t < .2 else "") + " alpha " + ("255" if l.alpha == 255 else "<255") + (" fademark" if F.coming(l) else "")
                        why[w] += 1; dist[w].append(d); when[w][int(l.t // 5 * 5)] += 1
                    if i and L[i-1].alpha != l.alpha and L[i-1].alpha < l.alpha and l.t - L[i-1].t > 0: step.append((l.alpha - L[i-1].alpha) / (l.t - L[i-1].t))
            print(grp, len(T), "come in picture", n)
            for w, c in why.most_common(): print("   ", c, w, "| m: median %.0f, min %.0f" % (S.median(dist[w]), min(dist[w])), "| from second: many", dict(sorted(when[w].items())))
            go, gd = C.Counter(), C.defaultdict(list)
            for th in T:
                L = th.looks
                for i, l in enumerate(L):
                    if not th.there(l): continue
                    nx = L[i+1] if i + 1 < len(L) else None
                    if nx is None:
                        if th.gone is None or th.gone > z.cams[-1][0] - .05: continue
                        w = "deleted"
                    elif th.there(nx): continue
                    else: w = "under ground" if nx.z <= F.HIDDEN else "visible 0" if not nx.visible else "alpha 0"
                    d, inside = z.view(l.t, l[1:4])
                    if inside: go[w + f" alpha {'255' if l.alpha == 255 else '<255'}"] += 1; gd[w + f" alpha {'255' if l.alpha == 255 else '<255'}"].append(d)
            for w, c in go.most_common(): print("    goes:", c, w, "| m: median %.0f, min %.0f" % (S.median(gd[w]), min(gd[w])))
            if step: print("    alpha rises", len(step), "times, per second median %.0f" % S.median(step))
            print("    alpha seen:", C.Counter(int(l.alpha) // 32 for t in T for l in t.looks).most_common(8), "visible 0 lines", sum(not l.visible for t in T for l in t.looks), "fade marks", sum(F.coming(l) > 0 for t in T for l in t.looks))
            if grp == "people":
                at_once = [(th, i) for th in T for i, l in enumerate(th.looks) if i and l.alpha == 255 and th.looks[i-1].alpha == 0 and l.t - th.looks[i-1].t < .2 and th.there(l) and z.view(l.t, l[1:4])[1]]
                print("    at once from 0 to 255 in the picture:", len(at_once), C.Counter(th.kind for th, _ in at_once))
                for th, i in at_once[::max(1, len(at_once) // 8)][:8]: print("      ", th.name, th.kind, "%.0f m" % z.view(th.looks[i].t, th.looks[i][1:4])[0], looks(th, th.looks[i].t - 1, th.looks[i].t + .5))
                # (the mark of somebody new: how long it stands, and how much of 255 is drawn as it is set and once it is gone)
                marks = C.defaultdict(list)
                for th in T:
                    for a, b in F.spells(th.looks, lambda l: F.coming(l) and l.visible and l.z > F.HIDDEN, z.cams[-1][0]):
                        first, after = next(l for l in th.looks if l.t == a and F.coming(l)), next((l for l in th.looks if l.t == b and not F.coming(l)), None)
                        if z.view(a, first[1:4])[1]: marks[f"{th.kind} set at {first.alpha:.0f}, gone at {'-' if after is None else int(after.alpha)}"].append((b - a, th, a))
                for w, m in sorted(marks.items(), key=lambda m: -len(m[1]))[:8]:
                    long = sorted(q[0] for q in m); q = m[len(m) // 2]
                    print("    mark", w, "|", len(m), "times, stands s: least %.2f, middle %.2f, most %.2f |" % (long[0], S.median(long), long[-1]), q[1].name, looks(q[1], q[2] - .1, q[2] + q[0] + .1)[:260])
                k = [l.stiff for t in T if t.kind == "person" for l in t.looks if l.stiff is not None]
                print("    limbs off the built pose, cm:", [round(q) for q in S.quantiles(k, n=10)] if len(k) > 9 else k)
        f, _ = F.judge(z)
        for th, t, far, inside, what, long in [x for x in f if "stiff" in x[4] and x[3]][:12]:
            print("  STIFF", th.name, th.kind, f"{t:.1f}s {far:.0f}m {long:.2f}s at", [round(c) for c in (th.at(t) or ())], "|", looks(th, t - 1.5, t + long + 1)); 
