// A test copy (built with -p:TestCopy=true) can be set to use the builds, caches and tools of the Test Lab in use, by the folders in its
// Settings.txt. Those belong to that Lab: nothing here may delete them.
using System.IO;

namespace Ltl
{
    public static class OtherLab
    {
        public static bool Borrowed(string dir) => Report.TestCopy && !Paths.In(dir, Lab.Root);
        public const string NotHere = "it belongs to another Test Lab, which this copy only borrows it from. Delete it there";

        internal static void Check()
        {
            var other = Path.Combine(Path.GetTempPath(), "ltl-other", "Data", "Cache"); bool was = Report.TestCopy; var cache = Lab.Cache;
            void Must(bool ok, string what) { if (!ok) throw new System.Exception(what); }
            try
            {
                Report.TestCopy = true; Must(Borrowed(other) && !Borrowed(Path.Combine(Lab.Root, "Data")), "what is borrowed");
                Lab.Cache = other; Must(Paths.In(Lab.Scratch, Lab.Root), "a test copy empties the other Lab's save copies");
                Report.TestCopy = false; Must(!Borrowed(other), "the Lab in use borrows nothing"); Must(Lab.Scratch == other, "a Lab in use keeps its tests' copies in its cache");
            }
            finally { Lab.Cache = cache; Report.TestCopy = was; }
        }
    }
}
