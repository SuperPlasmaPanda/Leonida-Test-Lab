// Memory a game shares with the Lab by name (its hook, the card timer).
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace Ltl
{
    public sealed class WindowsSharedBlocks : ISharedBlocks
    {
        public ISharedBlock Open(string name, int size)
        {
            MemoryMappedFile map;
            try { map = MemoryMappedFile.OpenExisting(@"Local\" + name, MemoryMappedFileRights.ReadWrite); }
            catch (FileNotFoundException) { return null; }
            try { return new Block(map, map.CreateViewAccessor(0, size, MemoryMappedFileAccess.ReadWrite)); }
            catch { map.Dispose(); throw; }
        }
        sealed class Block : ISharedBlock
        {
            [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
            readonly MemoryMappedFile map; readonly MemoryMappedViewAccessor view;
            internal Block(MemoryMappedFile map, MemoryMappedViewAccessor view) { this.map = map; this.view = view; }
            public long ReadInt64(int at) => view.ReadInt64(at);
            public void Read(int at, byte[] into, int count) => view.ReadArray(at, into, 0, count);
            public void Write(int at, int value) => view.Write(at, value);
            public void WriteTick(int at) => view.Write(at, (long)GetTickCount64());
            public void Dispose() { view.Dispose(); map.Dispose(); }
        }
    }
}
