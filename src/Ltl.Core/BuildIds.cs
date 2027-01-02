// Every build has an ID of its own, which never changes (Results\Internal\build-ids.json). What the Lab keeps for a build (the name shown,
// Play settings, notes, shaders, results) goes by the build's name, and a name can change or be given twice: a folder is renamed or moved, or
// a second build comes with a name that is taken. The ID says which build it was, so everything kept goes along, and no two share a name.
//   Settle       looks at the builds as they are now and puts right what changed: at the start, when one was added, when the list is read again
//   IdOf         the ID of the build this folder is in, written into each result; null: none yet
//   NameNow      the name today of the build that made a saved result, by its ID or by where its program was
//   TakeNotices  what the person should know of it, for the window
// A build's folder is only read, never changed. The Lab's lists are copied to Results\Internal\before-move before one of them is changed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Ltl
{
    static class BuildIds
    {
        // A folder the build was in, and its name there.
        internal sealed class Place { public string Name, Home; }
        internal sealed class Entry
        {
            public string Id, Name, Home, Exe, Stamp, Print; public bool Missed; public List<Place> Was = new List<Place>();
            public IEnumerable<Place> Places => Was.Append(new Place { Name = Name, Home = Home });
            public string Inside => Path.GetRelativePath(Home, Exe);
        }
        // A build that is there now: its folder, and the program it is known by.
        sealed class Found { public string Home, Exe, Stamp, Print; public bool Ours; }

        internal static string File_ => Lab.R("build-ids.json");
        internal sealed class Notice { public string Head, Text; }
        static readonly List<Notice> notices = new List<Notice>();
        internal static void Tell(string head, string text) { lock (notices) notices.Add(new Notice { Head = head, Text = text }); }
        // Each is handed over once.
        internal static Notice[] TakeNotices() { lock (notices) { var all = notices.ToArray(); notices.Clear(); return all; } }
        static readonly object gate = new object(); static List<Entry> entries; static string readFrom; static DateTime readAt;

        internal static List<Entry> All()
        {
            lock (gate)
            {
                var f = File_; var at = File.Exists(f) ? File.GetLastWriteTimeUtc(f) : default; if (entries != null && readFrom == f && readAt == at) return entries;
                entries = Read(f); readFrom = f; readAt = at; return entries;   // (never changed after this: a new list takes its place)
            }
        }
        static List<Entry> Read(string file)
        {
            if (!File.Exists(file)) return new List<Entry>();
            return Json.L(Json.Parse(U.Read(file)), "builds").Select(b => new Entry
            {
                Id = Json.S(b, "id"), Name = Json.S(b, "name"), Home = Json.S(b, "folder"), Exe = Json.S(b, "program"), Stamp = Json.S(b, "stamp"), Print = Json.S(b, "print"), Missed = Json.B(b, "missed"),
                Was = Json.L(b, "was").Select(w => new Place { Name = Json.S(w, "name"), Home = Json.S(w, "folder") }).Where(w => !string.IsNullOrEmpty(w.Home)).ToList()
            }).Where(e => new[] { e.Id, e.Name, e.Home, e.Exe }.All(s => !string.IsNullOrEmpty(s))).ToList();
        }
        static void Keep(List<Entry> all)
        {
            U.Write(File_, Json.Write(new Dictionary<string, object> { ["builds"] = all.Select(e => (object)new Dictionary<string, object>
            {
                ["id"] = e.Id, ["name"] = e.Name, ["folder"] = e.Home, ["program"] = e.Exe, ["stamp"] = e.Stamp, ["print"] = e.Print, ["missed"] = e.Missed ? true : (object)null,
                ["was"] = e.Was.Select(w => (object)new Dictionary<string, object> { ["name"] = w.Name, ["folder"] = w.Home }).ToList()
            }).ToList() }));
            lock (gate) entries = null;
        }
        internal static void Forget() { lock (gate) entries = null; TakeNotices(); }   // (the self-check's)

        public static string IdOf(string dir) => string.IsNullOrEmpty(dir) ? null : All().Where(e => Paths.In(dir, e.Home)).OrderByDescending(e => e.Home.Length).FirstOrDefault()?.Id;

        // null: not known here, the result's own words count.
        internal static string NameNow(string id, string had, string programDir)
        {
            var all = All(); if (all.Count == 0) return null;
            if (!string.IsNullOrEmpty(id) && all.FirstOrDefault(e => e.Id == id) is { } its) return its.Name;
            if (string.IsNullOrEmpty(programDir) || string.IsNullOrEmpty(had)) return null; List<string> before = null;
            return all.SelectMany(e => e.Places.Select(p => (Entry: e, Place: p))).Where(x => Paths.In(programDir, x.Place.Home) && (Same(x.Place.Name, had) || (before ??= U.NamesBefore(programDir)).Contains(had, StringComparer.OrdinalIgnoreCase)))
                .OrderByDescending(x => Same(x.Place.Name, had)).ThenByDescending(x => x.Place.Home.Length).Select(x => x.Entry.Name).FirstOrDefault();
        }
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // The whole folder of a build: its own in Builds, the one its name was given for, or the one it is named after.
        internal static string HomeOf(string dir)
        {
            dir = Paths.Bare(Paths.Local(dir ?? "")); if (dir == "") return null;
            if (Paths.In(dir, Lab.Builds)) return dir.Length <= Paths.Folder(Lab.Builds).Length ? null : Path.Combine(Paths.Bare(Lab.Builds), Path.GetRelativePath(Lab.Builds, dir).Split(Path.DirectorySeparatorChar)[0]);
            return BuildNames.KeptFor(dir) ?? U.NameFolder(dir, U.ProgramsIn(dir));
        }

        // Tells one program from another without reading all of it (they are up to a gigabyte): its size and 64 pieces spread over it, its head with the time it was made among them. A small one is read whole.
        // Hustler's kind by its library too: its program is the player's own game, the same in every version.
        internal static string PrintOf(string exe)
        {
            if (Hustler.Library(exe) is { } code) return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(Pieces(exe) + Pieces(code)))).Substring(0, 16).ToLowerInvariant();
            return Pieces(exe);
        }
        static string Pieces(string exe)
        {
            const int piece = 1 << 16; using var f = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var b = new byte[piece];
            h.AppendData(BitConverter.GetBytes(f.Length)); int pieces = f.Length <= 256 * piece ? (int)((f.Length + piece - 1) / piece) : 64; for (int i = 0; i < pieces; i++) { f.Position = pieces < 64 || f.Length <= 256L * piece ? (long)i * piece : (f.Length - piece) * i / 63; int n = f.ReadAtLeast(b, piece, false); h.AppendData(b, 0, n); }
            return Convert.ToHexString(h.GetHashAndReset()).Substring(0, 16).ToLowerInvariant();
        }
        // (when its folder was made too, which goes along when that is renamed: two versions can have programs of one size and minute)
        static string StampOf(string exe, string home) { var f = new FileInfo(exe); var code = Hustler.Library(exe) is { } l ? new FileInfo(l) : null; return f.Length + ":" + f.LastWriteTimeUtc.Ticks + ":" + Directory.GetCreationTimeUtc(home).Ticks + (code == null ? "" : ":" + code.Length + ":" + code.LastWriteTimeUtc.Ticks); }

        static List<Found> Now(List<Entry> known, string added)
        {
            var all = new List<Found>();
            foreach (var g in Data.KnownBuilds().Where(b => !b.IsPreset && File.Exists(b.Exe)).Select(b => (b.Exe, Home: HomeOf(b.Dir))).Where(b => b.Home != null).GroupBy(b => b.Home, StringComparer.OrdinalIgnoreCase))
            {
                bool ours = Paths.In(g.Key, Lab.Builds); if (ours && !(added != null && Paths.In(added, g.Key)) && !Data.Settled(g.Key, DateTime.UtcNow)) continue;   // (still being copied: the next time)
                var before = known.FirstOrDefault(e => Same(e.Home, g.Key)); var exe = g.Select(b => b.Exe).FirstOrDefault(e => Same(e, before?.Exe)) ?? g.Select(b => b.Exe).OrderBy(e => e.Length).ThenBy(e => e, StringComparer.OrdinalIgnoreCase).First();
                try { var stamp = StampOf(exe, g.Key); all.Add(new Found { Home = g.Key, Exe = exe, Ours = ours, Stamp = stamp, Print = before != null && Same(before.Exe, exe) && before.Stamp == stamp ? before.Print : PrintOf(exe) }); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Diagnostics.Skipped(e); }
            }
            return all;
        }

        // Answers what it did. atStart: the person is told of a build that is gone, too. added: the folder of a build that was just added, which is whole.
        internal static List<string> Settle(bool atStart = false, string added = null)
        {
            var did = new List<string>();
            try { Data.Alone("build-ids.txt", () => { try { Settle(did, atStart, added); } catch (Exception e) { Diagnostics.Log("look after the builds' IDs", e); } }); }
            catch (IOException e) { Diagnostics.Log("look after the builds' IDs", e); }   // (another window of the Lab has it: the next time)
            foreach (var l in did) { Runner.Event("builds: " + l); U.Log(MixedUp.Done, $"{DateTime.Now:s} {l}"); } return did;
        }
        static void Settle(List<string> did, bool atStart, string added)
        {
            var all = Read(File_); var was = Json.Write(all.Select(Facts).ToList()); var now = Now(all, added); var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var moves = new List<(string From, string To)>();

            // 1. a build whose program isn't where it was, or is another one: the same program in a folder that isn't known (or whose own is another now, too) is that build
            bool Itself(Entry e, Found f) => Same(e.Home, f.Home) && e.Print == f.Print;
            var away = all.Where(e => !now.Any(f => Itself(e, f))).ToList(); var free = now.Where(f => !all.Any(e => Itself(e, f))).ToList();
            // (a build of the person's, moved in the same folder or to another drive letter: found without being added again)
            foreach (var e in away.Where(e => !Paths.In(e.Home, Lab.Builds) && !File.Exists(e.Exe) && !free.Any(f => Fits(e, f))))
                if (Elsewhere(e, all) is { Count: 1 } one) free.Add(one[0]);
            foreach (var e in away)
            {
                var its = free.Where(f => Fits(e, f)).ToList(); if (its.Count != 1 || away.Count(o => o.Print == e.Print) != 1) continue;
                var to = its[0]; free.Remove(to); string old = e.Name, from = e.Home, name = to.Ours ? U.Leaf(to.Home) : e.Name; e.Was.Add(new Place { Name = old, Home = from }); moves.Add((from, to.Home)); if (!Same(old, name)) names[old] = name;
                e.Home = to.Home; e.Exe = to.Exe; e.Name = name; e.Stamp = to.Stamp; e.Print = to.Print; e.Missed = false; did.Add($"{old} is now in {to.Home}" + (Same(old, name) ? "" : $" and called {name}") + ": its settings, shaders and results went along");
            }
            // 2. the same folder with another program: an update put there. A folder nobody knows: a new build
            foreach (var f in free) if (all.FirstOrDefault(e => Same(e.Home, f.Home)) is { } e) { e.Exe = f.Exe; e.Stamp = f.Stamp; e.Print = f.Print; }
                else all.Add(new Entry { Id = NewId(all), Name = U.BuildName(Path.GetDirectoryName(f.Exe)), Home = f.Home, Exe = f.Exe, Stamp = f.Stamp, Print = f.Print });
            foreach (var e in all) if (now.FirstOrDefault(f => Itself(e, f)) is { } f) { e.Missed = false; e.Stamp = f.Stamp; e.Exe = f.Exe; if (Paths.In(e.Home, Lab.Builds) is false && !moves.Any(m => Same(m.To, e.Home)) && U.BuildName(Path.GetDirectoryName(e.Exe)) is { } called && !Same(called, e.Name)) { e.Was.Add(new Place { Name = e.Name, Home = e.Home }); e.Name = called; } }

            // 3. two builds with one name: the one in Builds is called after its folder, the other gets a name of its own, and what was kept so far is that one's
            var there = all.Where(e => now.Any(f => Same(f.Home, e.Home)) || moves.Any(m => Same(m.To, e.Home))).ToList();
            foreach (var g in there.GroupBy(e => Data.Clean(e.Name), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
                foreach (var e in g.OrderByDescending(e => Paths.In(e.Home, Lab.Builds)).Skip(1).Where(e => !Paths.In(e.Home, Lab.Builds)))
                {
                    string old = e.Name, name = old; for (int i = 2; there.Any(o => o != e && BuildNames.Same(o.Name, name)) || Directory.Exists(Path.Combine(Lab.Builds, name)) || name == old; i++) name = old + "-" + i;
                    e.Was.Add(new Place { Name = old, Home = e.Home }); e.Name = name; if (g.Count() == 2 && !names.ContainsKey(old)) names[old] = name;
                    did.Add($"two builds were called {old}: the one in {e.Home} is {name} now");
                }

            // 4. one that is nowhere: told once, when its whole folder is gone
            foreach (var e in all.Where(e => atStart && !e.Missed && !there.Contains(e) && !Directory.Exists(e.Home) && !Paths.In(e.Home, Lab.Builds)))
            {
                e.Missed = true; if (HiddenBuild.Has(HiddenBuild.All(), e.Name)) continue; var shown = U.PrettyFull(e.Name); did.Add($"{e.Name} isn't in {e.Home} any more");
                Tell($"{shown} isn't where it was", $"The Lab can't find {e.Home}. If you moved it, add it from its new place: it keeps its name, settings and results");
            }
            if (Json.Write(all.Select(Facts).ToList()) == was) return;
            if (names.Count > 0 || moves.Count > 0) { MixedUp.CopyLists(Lab.R("before-move")); BuildCarry.Everything(names, moves); }
            foreach (var e in all.Where(e => there.Contains(e) && !Paths.In(e.Home, Lab.Builds))) if (!Same(U.BuildName(Path.GetDirectoryName(e.Exe)), e.Name)) BuildNames.Give(e.Home, e.Name);
            Keep(all); Data.ForgetPrograms();
        }
        // Is that build in this folder? (one with two programs, Suspect, may be listed by the other one there)
        static bool Fits(Entry e, Found f)
        {
            if (f.Print == e.Print) return Same(Path.GetFileName(f.Exe), Path.GetFileName(e.Exe));
            var exe = Path.Combine(f.Home, e.Inside); try { return File.Exists(exe) && new FileInfo(exe).Length.ToString() == (e.Stamp ?? "").Split(':')[0] && PrintOf(exe) == e.Print; } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { return false; }
        }
        static object Facts(Entry e) => string.Join("|", e.Id, e.Name, e.Home, e.Exe, e.Stamp, e.Print, e.Missed, e.Was.Count);
        static string NewId(List<Entry> all) { string id; do id = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant(); while (all.Any(e => e.Id == id)); return id; }

        // The build's folder under another name beside where it was, or at the same place of another drive.
        static List<Found> Elsewhere(Entry e, List<Entry> all)
        {
            var found = new List<Found>();
            try
            {
                var up = Path.GetDirectoryName(e.Home); var places = new List<string>(); var inside = e.Inside; long size = long.Parse(e.Stamp.Split(':')[0]);
                if (up != null && Directory.Exists(up)) places.AddRange(Directory.EnumerateDirectories(up).Take(500));
                if (Os.Name == "Windows" && Path.GetPathRoot(e.Home) is { Length: 3 } root) places.AddRange(DriveInfo.GetDrives().Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady && !Same(d.Name, root)).Select(d => Path.Combine(d.Name, e.Home.Substring(3))));
                foreach (var p in places.Where(p => !all.Any(o => Same(o.Home, p)) && !Paths.In(p, Lab.Builds)))
                { var exe = Path.Combine(p, inside); if (File.Exists(exe) && new FileInfo(exe).Length == size && PrintOf(exe) == e.Print) found.Add(new Found { Home = p, Exe = exe, Stamp = StampOf(exe, p), Print = e.Print }); }
            }
            catch (Exception x) when (x is IOException || x is UnauthorizedAccessException || x is FormatException) { Diagnostics.Skipped(x); }
            return found;
        }
    }
}
