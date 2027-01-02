// Another version of a build that is here already, newer or older: what it can take over from that one (Max, 30 Dec 2026).
//   For       what there is to take: a copy of its shaders, its Play settings, its note. Nothing is touched
//   Take      takes them. The other version keeps all of its own
//   Begin     before a build makes its shaders, in Play, a warm-up or a test: gives it a copy of those that are on this PC already,
//             the build's own from outside the Lab first (ShaderPlaces.cs), then another version's. Without a question: it would make the same files
//   Of, Told  how far that is: "copied" until the new version has worked once, "worked" from then on, "done" once the person was asked about the old one
// A build knows each of its shaders by what is in it, uses those that fit and makes the rest, so a copy can only save time (27 Dec 2026: Nerr
// 7.2 used 109,519 of 7.1's and made 8, Beer 0.15.6 used none and made all). Never copied: another kind of build's, or into a cache
// that has shaders of its own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ltl
{
    static class TakeOver
    {
        internal const string Key = "ShadersFrom:";   // (in Settings.txt: "<the other version>|<when>|<how far>")
        internal const long Some = 20L << 20;   // (less than this is no cache of shaders: CacheWatch)

        internal sealed class Offer
        {
            public KnownBuild From; public ShaderPlaces.Place At; public long Shaders; public string NoRoom; public bool Settings, Note;
            public bool Any => Shaders > 0 || Settings || Note;
            // "its shaders (3.2 GB), Play settings and note"
            public string What(Func<long, string> size)
            {
                var l = new List<string>(); if (Shaders > 0) l.Add($"shaders ({size(Shaders)})"); if (Settings) l.Add("Play settings"); if (Note) l.Add("note");
                return "its " + (l.Count < 2 ? string.Concat(l) : string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1]);
            }
        }

        // ---------------- which version, and what of it ----------------
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        static bool Preset(KnownBuild k) => (k.Info ?? "").StartsWith("preset of ");
        internal static bool Versions(KnownBuild a, KnownBuild b) => !a.Source && !b.Source && !Preset(a) && !Preset(b) && !Same(a.Name, b.Name) && !Same(Paths.Bare(a.Dir), Paths.Bare(b.Dir)) && (BuildIds.IdOf(a.Dir) is not { } its || its != BuildIds.IdOf(b.Dir))
            && BuildVersion.Of(a.Name) is { } x && BuildVersion.Of(b.Name) is { } y && x.Item1 == y.Item1;
        // The same kind of program: two builds of one name can be two different games (LarpSandwich 0.1.7 and LarpSandwich Native).
        internal static bool Fits(KnownBuild a, KnownBuild b)
        {
            Engine x = Engine.OfExe(a.Exe) ?? Engine.Victory, y = Engine.OfExe(b.Exe) ?? Engine.Victory;
            // (Hustler's kind is known by its library: its program is the player's own game, under a name anybody may choose)
            string known(KnownBuild k) => Path.GetFileName(x.OwnProgram ? Hustler.Library(k.Exe) : k.Exe);
            return x.Env == y.Env && x.OwnProgram == y.OwnProgram && x.Ps5 == y.Ps5 && known(a) is { Length: > 0 } its && Same(its, known(b));
        }
        static bool UserHome(KnownBuild k) => k.Settings?.Any(l => l.Trim().Equals("HOME=user", StringComparison.OrdinalIgnoreCase)) == true;   // (its shaders are in the player's own folder, which every version shares)

        // The version with the most to give: its shaders first, then the newest. Null: there is none, or nothing to take. (Looks through folders: on a worker.)
        public static Offer For(KnownBuild k, IEnumerable<KnownBuild> all)
        {
            if (!copying && !OtherLab.Borrowed(Lab.Cache)) try { Leftovers(); } catch (IOException skipped) { Diagnostics.Skipped(skipped); }   // (of a Lab that was closed while it copied)
            var others = all.Where(o => Versions(k, o)).ToList(); if (others.Count == 0) return null;
            bool settings = !File.Exists(PlaySets.FileOf(k.Name)), note = Lab.Get("Note:" + k.Name, "") == "", shaders = MayBegin(k) && !Many(Reads(k)) && !Inside(k).Any() && !ShaderPlaces.Own(k).Any(p => Many(p.Dir));   // (its own come by themselves: Begin)
            var offers = others.Select(o => { var at = shaders && Fits(k, o) ? Theirs(o) : null; return new Offer { From = o, At = at, Shaders = at == null ? 0 : ShadersIn(at.Dir),
                Settings = settings && PlaySets.Carried(PlaySets.FileOf(o.Name)).Any(), Note = note && Lab.Get("Note:" + o.Name, "") != "" }; }).Where(o => o.Any).ToList();
            var best = offers.Where(o => o.Shaders > 0).DefaultIfEmpty().Aggregate(Better) ?? offers.DefaultIfEmpty().Aggregate(Better); if (best == null) return null;
            if (best.Shaders > 0 && Room(best.Shaders) is string no) { best.NoRoom = no; best.Shaders = 0; }
            return best.Any || best.NoRoom != null ? best : null;
        }
        // Where a version has its shaders: in the Lab, else where it was started without it. Null: nowhere.
        static ShaderPlaces.Place Theirs(KnownBuild o) => UserHome(o) ? null : Hustlers(o) && Fullest(ShaderPlaces.InLab(o, CacheOf(o), o.Name)).FirstOrDefault() is { } its ? its : !Hustlers(o) && Many(CacheOf(o)) ? new ShaderPlaces.Place(CacheOf(o), "", o.Name) : ShaderPlaces.Own(o).Where(p => Many(p.Dir)).Select(p => p with { Of = o.Name }).FirstOrDefault();
        static Offer Better(Offer a, Offer b) => BuildVersion.Newer(b.From.Name, a.From.Name) ? b : a;
        static string Room(long bytes) => DiskRoom.Short(new[] { Lab.Cache }, DiskRoom.StartGb + (bytes >> 30) + 1);
        static string CacheOf(KnownBuild k) => GameStart.CacheOf(k, make: false);
        static bool Hustlers(KnownBuild k) => (Engine.OfExe(k.Exe) ?? Engine.Victory).OwnProgram;
        // The part of it the build looks in: shaders anywhere else in it are no use to the build.
        static string Reads(KnownBuild k) => Hustlers(k) ? Path.Combine(CacheOf(k), "hustler") : CacheOf(k);
        // Its own sets in the other parts, the fullest first.
        static IEnumerable<ShaderPlaces.Place> Inside(KnownBuild k) => !Hustlers(k) ? Enumerable.Empty<ShaderPlaces.Place>() : Fullest(ShaderPlaces.InLab(k, CacheOf(k), null).Where(p => !Paths.In(p.Dir, Reads(k))));
        static IEnumerable<ShaderPlaces.Place> Fullest(IEnumerable<ShaderPlaces.Place> places) => places.Select(p => (p, Size: ShadersIn(p.Dir))).Where(x => x.Size >= Some).OrderByDescending(x => x.Size).Select(x => x.p);

        // ---------------- the shaders in a cache folder ----------------
        // A build's cache folder is all it keeps on this PC, so it can hold saves, settings and logs too: those stay where they are. So does what
        // it made for the program in the old folder alone: its game made ready for this PC, and which shaders the driver has finished for
        // that program. Those lists (Checked) go by the program's path, and the game compares them with its files and Windows' folder before it
        // believes them. So they only come along from the build's own folders: without them it looks at every shader once more, 7.6 minutes in Play
        // on a hard disk (LarpSandwich 0.1.9, 30 Dec 2026).
        static readonly Regex Checked = new Regex(@"(^|[\\/])((finished|ready)-[^\\/]*\.bin|[^\\/]*\.sizes)$", RegexOptions.IgnoreCase);
        static readonly Regex NotTaken = new Regex(@"(^|[\\/])((test )?home|data|mods-data|(warm-up )?saves?|save copy|profiles?|crash(es|dumps)?|D3DSCache)[\\/]|(^|[\\/])(prepared[^\\/]*\.txt|(settings|config|options|graphics)\.json|[^\\/]*\.(ini|toml|cfg|dmp|lock|tmp))$", RegexOptions.IgnoreCase);
        internal static bool Taken(string inside, bool own = false) => Checked.IsMatch(inside) ? own : !NotTaken.IsMatch(inside) && (!CacheWatch.NotShaders(inside) || Path.GetFileName(Paths.Local(inside)).Equals("drawn.bin", StringComparison.OrdinalIgnoreCase));   // (drawn.bin: which shaders the game drew here, which some are made from)
        // (never through a link: some hold one to Windows' own shader folder)
        static IEnumerable<FileInfo> Files(string cache, bool own = false) => !Directory.Exists(cache) ? Enumerable.Empty<FileInfo>()
            : new DirectoryInfo(cache).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Where(f => Taken(Path.GetRelativePath(cache, f.FullName), own));
        internal static long ShadersIn(string cache) => Files(cache).Sum(f => f.Length);
        internal static bool Many(string cache) { long n = 0; foreach (var f in Files(cache)) if ((n += f.Length) >= Some) return true; return false; }   // (a full one is known after a few files)

        // ---------------- without being asked ----------------
        // Not for a build whose shaders were cleared by the person or came from a version already (Of), nor one that keeps them in a folder of its own choice.
        internal static bool MayBegin(KnownBuild k) => Of(k.Name) == null && MayCopy(k);
        internal static bool MayCopy(KnownBuild k) => !ForkTakes.NoDataDir(Engine.OfExe(k.Exe) ?? Engine.Victory, k.Exe) && !UserHome(k) && !OtherLab.Borrowed(Lab.Cache) && !PlaySets.Of(k.Name).ContainsKey((Engine.OfExe(k.Exe) ?? Engine.Victory).Env + "CACHE_DIR");
        // The best place to copy from; null: there is none, or the build has shaders, or its launcher's set is finished: Play starts that program
        // itself, a warm-up and a test get their copy from SetUp.Shaders.
        // maybe: a set of the person's beside one of the Lab's counts without being compared, which can take a while.
        internal static ShaderPlaces.Place Find(KnownBuild k, IEnumerable<KnownBuild> all, string players = null, bool maybe = false)
        {
            if (!MayBegin(k)) return null; var cache = CacheOf(k); bool some = Many(Reads(k));
            try { if (SetUp.InPlace(k.Exe, Path.Combine(CacheOf(k), "hustler"), players) != null) return null; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
            // (the Lab has some: a fuller set of its own or of the person's goes before it, never another version's)
            if (some) return Inside(k).Concat(ShaderPlaces.Own(k)).Select(p => (p, false)).Concat(ShaderPlaces.Shared(k).Select(p => (p, true))).Where(x => Many(x.p.Dir) && (maybe || Fuller(k, x.p, Path.Combine(cache, x.p.Into), x.Item2))).Select(x => x.p).FirstOrDefault();
            var known = all.ToList();
            if (Inside(k).Concat(ShaderPlaces.Own(k)).FirstOrDefault(p => Many(p.Dir)) is { } made) return made;
            var version = known.Where(o => Versions(k, o) && Fits(k, o)).Select(Theirs).Where(p => p != null).Concat(Fullest(ShaderPlaces.Left(k, known)))
                .Aggregate((ShaderPlaces.Place)null, (a, b) => a == null || BuildVersion.Newer(b.Of, a.Of) ? b : a);
            var shared = ShaderPlaces.Shared(k).FirstOrDefault(p => Many(p.Dir)); return version == null || shared != null && Rather(shared.Dir, version.Dir) ? shared : version;
        }
        // The person's shared folder rather than another version's: used later, about as full, and of the same family of builds as far as that can be told.
        static bool Rather(string shared, string version)
        {
            if (ListOf(shared) is { } a && ListOf(version) is { } b && Kept(a) is { } its && Kept(b) is { } old)
                return its.Head.SequenceEqual(old.Head) && a.LastWriteTimeUtc > b.LastWriteTimeUtc && its.Names.Count >= old.Names.Count * 0.8 && old.Names.Count(its.Names.Contains) >= old.Names.Count * 0.5;
            (long Size, DateTime Last) of(string dir) { long n = 0; var last = DateTime.MinValue; foreach (var f in Files(dir)) { n += f.Length; if (f.LastWriteTimeUtc > last) last = f.LastWriteTimeUtc; } return (n, last); }
            var x = of(shared); var y = of(version); return x.Last > y.Last && x.Size >= y.Size * 0.8;
        }
        // The list of the shaders kept in a cache folder of the Lab's, in a build's own, or in its `pipelines`; null: a build of another kind.
        static FileInfo ListOf(string dir) => new[] { Path.Combine("hustler", "pipelines"), "pipelines", "" }.Select(d => new FileInfo(Path.Combine(dir, d, "pc", "pipelines.list"))).FirstOrDefault(f => f.Exists);
        // Whether the person's set has clearly more than the Lab's and next to nothing of the Lab's would be lost. Never over one that is whole.
        static bool Fuller(KnownBuild k, ShaderPlaces.Place theirs, string ours, bool shared)
        {
            if (Lab.Get("ShaderWarm:" + k.Name, "") != "") return false;
            FileInfo a = ListOf(theirs.Dir), b = ListOf(ours);
            if (b != null && Directory.GetFiles(b.DirectoryName, "ready-*.bin").Length > 0) return false;
            if (a != null && b != null && Kept(a) is { } its && Kept(b) is { } own)
            {
                // (for another card, driver or Direct3D: the newer one counts, but one that other builds use too says nothing about this build)
                if (!its.Head.SequenceEqual(own.Head)) return !shared && a.LastWriteTimeUtc > b.LastWriteTimeUtc;
                int both = own.Names.Count(its.Names.Contains), lost = own.Names.Count - both, more = its.Names.Count - both; return both >= lost && more > lost + own.Names.Count * 0.02 + 100;
            }
            long size(string dir) => Files(dir).Sum(f => f.Length); return size(theirs.Dir) > size(ours) * 1.1 + Some;
        }
        // What pipelines.list says is kept (render/compiled.rs): 64 bytes for which card and driver, then 48 for each, its name first. Null: another kind of file.
        static (byte[] Head, HashSet<(ulong, ulong)> Names)? Kept(FileInfo list)
        {
            using var s = new FileStream(list.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var r = new BinaryReader(new BufferedStream(s, 1 << 20)); var head = r.ReadBytes(64);
            if (head.Length < 64 || !System.Text.Encoding.ASCII.GetString(head, 0, 7).Equals("HPCPIPE", StringComparison.Ordinal)) return null;
            var names = new HashSet<(ulong, ulong)>(); for (byte[] e; (e = r.ReadBytes(48)).Length == 48;) names.Add((BitConverter.ToUInt64(e, 0), BitConverter.ToUInt64(e, 8))); return (head, names);
        }
        // Kinds of build whose shaders the Lab can tell in a folder.
        internal static bool MayPick(KnownBuild k) => MayCopy(k) && (Engine.OfExe(k.Exe) ?? Engine.Victory) is { } kind && !kind.Ps5 && (kind.OwnProgram || kind.VictoryKin);
        // Whether it has none in the Lab and none were found on this PC, so the person is asked. Not again once they said to start from scratch (Told, "done").
        internal static bool Nothing(KnownBuild k, IEnumerable<KnownBuild> all, string players = null)
        {
            try { return MayBegin(k) && MayPick(k) && !Many(Reads(k)) && SetUp.InPlace(k.Exe, Path.Combine(CacheOf(k), "hustler"), players) == null && Find(k, all, players) == null; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); return false; }
        }
        // The fullest set in a folder the person picked, with its size; null: none for this kind of build. (Looks through folders: on a worker.)
        internal static (ShaderPlaces.Place At, long Size, long Had)? Pick(KnownBuild k, string folder)
        {
            var best = ShaderPlaces.Picked(k, folder).Where(p => !Paths.In(p.Dir, CacheOf(k))).Select(p => (p, Files(p.Dir).Sum(f => f.Length))).OrderByDescending(x => x.Item2).FirstOrDefault();
            return best.p == null || best.Item2 < Some ? null : (best.p, best.Item2, Files(CacheOf(k)).Sum(f => f.Length));
        }
        // Copies it, in place of what the Lab has. Null: done; else why not.
        internal static string Use(KnownBuild k, ShaderPlaces.Place at, Action<double> far)
        {
            try
            {
                if (Copy(at.Dir, CacheOf(k), far, default, null, at.Into, own: true, over: true) is string no) return no;
                Lab.Set("ShaderWarm:" + k.Name, ""); Runner.Event($"{k.Name}: has a copy of the shaders in {at.Dir}, picked by the person"); return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is AggregateException) { Diagnostics.Log("copy the shaders in " + at.Dir, e); return (e as AggregateException)?.InnerException?.Message ?? e.Message; }
        }
        // What was taken, in words; null: nothing, because there is nothing, or the build has shaders. (On a worker. The caller keeps games and tests from starting.)
        internal static string Begin(KnownBuild k, IEnumerable<KnownBuild> all, Action<double> far = null, string players = null, CancellationToken stop = default)
        {
            if (Find(k, all, players) is not { } from) return null; var cache = CacheOf(k); bool over = Many(Reads(k));
            var whose = from.Of != null ? U.PrettyFull(from.Of) + "'s" : Paths.In(from.Dir, cache) ? "its own from another folder of its cache" : "the ones made on this PC without the Lab";
            try
            {
                if (Copy(from.Dir, cache, far, stop, from.Of == null ? null : () => Told(k.Name, from.Of, "copied"), from.Into, own: from.Of == null, over) is string no) { Runner.Event($"{k.Name}: {whose} shaders were not copied: {no}"); return null; }
                Runner.Event($"{k.Name}: begins with a copy of shaders that were on this PC already: {whose} ({from.Dir})"); return whose;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is AggregateException) { Diagnostics.Log("copy the shaders in " + from.Dir, e); Runner.Event($"{k.Name}: {whose} shaders could not be copied, so it makes its own"); return null; }
        }

        // ---------------- taking them ----------------
        static volatile bool copying; const string HalfName = "_taking over "; static string Half => Path.Combine(Lab.Cache, HalfName + Environment.ProcessId);   // (the window and a runner may both copy)
        // Null: done; else why not, and then nothing of the new version's was changed. far: 0 to 1. The runner is held meanwhile (Runner.BeginCleanup).
        public static string Take(KnownBuild k, Offer o, Action<double> far = null, CancellationToken stop = default)
        {
            try
            {
                if (o.Shaders > 0 && Copy(o.At.Dir, CacheOf(k), far, stop, () => Told(k.Name, o.From.Name, "copied"), o.At.Into) is string no) return no;
                var file = PlaySets.FileOf(k.Name); if (o.Settings && !File.Exists(file)) { Directory.CreateDirectory(Path.GetDirectoryName(file)); U.Write(file, string.Concat(PlaySets.Carried(PlaySets.FileOf(o.From.Name)).Select(l => l + "\r\n"))); }
                if (o.Note && Lab.Get("Note:" + k.Name, "") == "") Lab.Set("Note:" + k.Name, Lab.Get("Note:" + o.From.Name, ""));
                if (Of(k.Name) == null) Told(k.Name, o.From.Name, "copied"); return null;
            }
            catch (OperationCanceledException) { return "stopped"; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is AggregateException) { Diagnostics.Log("take over from " + o.From.Name, e); return (e as AggregateException)?.InnerException?.Message ?? e.Message; }
        }
        // into: the folder below the new cache they belong in, "" for a whole cache folder of the Lab's. Copied whole beside the new cache first, and only then put in: one that is cut short leaves nothing of itself there.
        // over: in place of those there, fewer of the same (Fuller).
        // own: from the build's own folder, so what the game has checked there still holds.
        internal static string Copy(string from, string to, Action<double> far, CancellationToken stop, Action before, string into = "", bool own = false, bool over = false)
        {
            var part = Path.Combine(to, into.Split(Path.DirectorySeparatorChar)[0]);   // (the only one that is changed: `from` can be another part of the same cache)
            copying = true; var half = Half;
            try
            {
                Leftovers();
                var files = Files(from, own).ToList(); long all = files.Sum(f => f.Length), done = 0; if (Room(all) is string no) return no; far?.Invoke(0);
                Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = stop }, f =>
                {
                    var at = Path.Combine(half, into, Path.GetRelativePath(from, f.FullName)); Directory.CreateDirectory(Path.GetDirectoryName(at)); CopyFile(f, at, stop, n => far?.Invoke(Interlocked.Add(ref done, n) / (double)Math.Max(1, all)));
                    if (new FileInfo(at).Length != f.Length) throw new IOException($"{f.Name} changed while it was copied");
                });
                if (!over && Many(part)) return "it has shaders of its own by now"; before?.Invoke();
                foreach (var f in Files(part, own: true).ToList()) f.Delete();   // (the few it made at its first start: never two versions' in one cache)
                foreach (var f in Directory.EnumerateFiles(half, "*", SearchOption.AllDirectories).ToList()) { var at = Path.Combine(to, Path.GetRelativePath(half, f)); Directory.CreateDirectory(Path.GetDirectoryName(at)); File.Move(f, at, true); }
                return null;
            }
            finally { try { Leftovers(); } catch (IOException skipped) { Diagnostics.Skipped(skipped); } copying = false; }
        }
        // In pieces: nearly all of a build's shaders can be one file of 5 GB, and the person wants to see it move and be able to stop it. With the time of the old one, which the game's lists name.
        static void CopyFile(FileInfo f, string at, CancellationToken stop, Action<int> some)
        {
            using (var from = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
            using (var to = new FileStream(at, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, BufferSize = 0, PreallocationSize = f.Length }))
            {
                var piece = new byte[8 << 20]; for (int n; (n = from.Read(piece, 0, piece.Length)) > 0; some(n)) { stop.ThrowIfCancellationRequested(); to.Write(piece, 0, n); }
            }
            File.SetLastWriteTimeUtc(at, f.LastWriteTimeUtc);
        }
        static void Leftovers()
        {
            if (Directory.Exists(Lab.Cache)) foreach (var d in Directory.GetDirectories(Lab.Cache, HalfName + "*")) if (!int.TryParse(U.Leaf(d).Substring(HalfName.Length), out int its) || its == Environment.ProcessId || !Os.Processes.Alive(its)) Directory.Delete(d, true);
        }

        // ---------------- how far it is ----------------
        public static (string From, DateTime When, string State)? Of(string build)
        {
            var p = Lab.Get(Key + build, "").Split('|'); return p.Length == 3 && DateTime.TryParse(p[1], U.Inv, System.Globalization.DateTimeStyles.None, out var at) ? (p[0], at, p[2]) : null;
        }
        public static void Told(string build, string from, string state) => Lab.Set(Key + build, $"{from}|{DateTime.Now:s}|{state}");
        // The other version was renamed (BuildCarry).
        internal static string Renamed(string value, Func<string, string> now) { int i = value.IndexOf('|'); return i < 0 ? value : now(value.Substring(0, i)) + value.Substring(i); }
        public static void Forget(string build) => Lab.Forget(l => l.StartsWith(Key + build + "=", StringComparison.OrdinalIgnoreCase));
        // The builds that took something over and have not worked since, or did and the person wasn't asked yet.
        public static List<string> Open() => U.Lines(Lab.CfgFile).Select(l => l.Trim()).Where(l => l.StartsWith(Key, StringComparison.OrdinalIgnoreCase) && l.IndexOf('=') > 0 && !l.EndsWith("|done") && !l.EndsWith("=")).Select(l => l.Substring(Key.Length, l.IndexOf('=') - Key.Length)).ToList();
    }
}
