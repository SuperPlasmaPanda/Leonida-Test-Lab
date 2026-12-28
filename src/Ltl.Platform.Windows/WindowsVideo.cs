// Videos read by Windows itself (Media Foundation), one picture after another: the graphics card decodes them, makes them the size asked for and turns
// them into plain pixels; where it can't, the processor does the same. No program or library is added, and nothing is written anywhere.
// Windows plays H.264 by itself. AV1 and HEVC need an extension from the Microsoft Store, and without it Open says so.
// learn.microsoft.com: IMFSourceReader, MF_SOURCE_READER_ENABLE_ADVANCED_VIDEO_PROCESSING, MF_SOURCE_READER_D3D_MANAGER, IMF2DBuffer.
using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace Ltl
{
    sealed class WindowsVideos : IVideos
    {
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
        public bool Here => true;
        public IVideo Open(string file, int width = 0)
        {
            try { return new WindowsVideo(file, width, true); }
            catch (Exception e) { Diagnostics.Skipped(e); }
            try { return new WindowsVideo(file, width, false); }
            catch (COMException e) when (e.HResult == WindowsVideo.NoDecoder || e.HResult == WindowsVideo.NotThisType) { throw new NotSupportedException("Windows can't show this kind of video by itself.", e); }
            // (a Windows without its media parts, "N")
            catch (DllNotFoundException e) { throw new NotSupportedException("This Windows has no media parts. They are an optional feature of Windows: Media Feature Pack.", e); }
        }
        public void Smooth(bool on) { if (on) timeBeginPeriod(1); else timeEndPeriod(1); }
    }

    sealed class WindowsVideo : IVideo
    {
        internal const int NoDecoder = unchecked((int)0xC00D5212), NotThisType = unchecked((int)0xC00D36B4);
        const int Video = unchecked((int)0xFFFFFFFC), AllStreams = unchecked((int)0xFFFFFFFE), Itself = unchecked((int)0xFFFFFFFF);   // (the first video stream; every stream; the file)
        static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), Stride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"),
            IsVideo = new Guid("73646976-0000-0010-8000-00aa00389b71"), Rgb32 = new Guid("00000016-0000-0010-8000-00aa00389b71"),
            Manager = new Guid("ec822da2-e1e9-4b29-a0d8-563c719f5269"), Processing = new Guid("0f81da2c-b537-4672-a8b2-a681b17307a3"), Hardware = new Guid("a634a91c-822b-41b9-a494-4de4643612b0"),
            Processor = new Guid("302ea3fc-aa5f-47f9-9f7a-c2188bb16302"), AsFilmed = new Guid("2c0afa19-7a97-4d5a-9ee8-16d4fc518d8c"), Duration = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

        IMFSourceReader reader; object device, manager; int stride; bool started;
        public int Width { get; private set; }
        public int Height { get; private set; }

        public WindowsVideo(string file, int width, bool onCard)
        {
            try
            {
                Must(MFStartup(0x20070, 1)); started = true;   // (1: without its network parts)
                Must(MFCreateAttributes(out var how, 3)); Must(how.SetUINT32(Processing, 1));
                if (onCard)
                {
                    device = Device(); Must(MFCreateDXGIDeviceManager(out var token, out var m)); manager = m; Must(m.ResetDevice(device, token));
                    Must(how.SetUnknown(Manager, m)); Must(how.SetUINT32(Hardware, 1));
                }
                Must(MFCreateSourceReaderFromURL(file, how, out reader)); Free(how);
                Must(reader.SetStreamSelection(AllStreams, false)); Must(reader.SetStreamSelection(Video, true));
                Must(reader.GetNativeMediaType(Video, 0, out IMFMediaType its)); Must(its.GetUINT64(FrameSize, out var size)); Free(its);
                int w = (int)(size >> 32), h = (int)size; Width = width > 0 && width < w ? width & ~1 : w; Height = Width == w ? h : (int)Math.Round(h * (double)Width / w) & ~1;
                Must(MFCreateMediaType(out var want)); Must(want.SetGUID(MajorType, IsVideo)); Must(want.SetGUID(SubType, Rgb32)); Must(want.SetUINT64(FrameSize, (long)Width << 32 | (uint)Height));
                Must(reader.SetCurrentMediaType(Video, IntPtr.Zero, want)); Free(want); KeepTimes();
                Must(reader.GetCurrentMediaType(Video, out var got)); stride = got.GetUINT32(Stride, out var s) == 0 ? s : Width * 4; Must(got.GetUINT64(FrameSize, out size)); Free(got);
                Width = (int)(size >> 32); Height = (int)size;
                // (a card that takes the video and then can't show it is found out here, not in the middle of it)
                if (onCard) { using (var first = Next()) first?.CopyTo(new int[Width * Height]); Seek(0); }
            }
            catch { Dispose(); throw; }
        }

        // Every picture stays at the moment it was filmed. (Windows' picture processor spreads them evenly otherwise, and a recording's come unevenly: MF_XVP_DISABLE_FRC.)
        void KeepTimes()
        {
            for (int i = 0; ((IMFSourceReaderEx)reader).GetTransformForStream(Video, i, out var kind, out var part) >= 0; i++)
                try { if (kind == Processor && part.GetAttributes(out var its) >= 0) { try { Must(its.SetUINT32(AsFilmed, 1)); } finally { Free(its); } } } finally { Free(part); }
        }

        // The card the Lab says games draw on (a PC can have a second one that decodes nothing), used by more than one thread.
        static object Device()
        {
            object adapter = null;
            try
            {
                var luid = Gpu.Main()?.Luid.Split('_');
                if (luid?.Length == 2) { var iid = typeof(IDXGIFactory4).GUID; Must(CreateDXGIFactory1(iid, out var f)); try { var any = new Guid("00000000-0000-0000-C000-000000000046"); if (((IDXGIFactory4)f).EnumAdapterByLuid((long)Convert.ToUInt32(luid[0], 16) << 32 | Convert.ToUInt32(luid[1], 16), any, out adapter) != 0) adapter = null; } finally { Free(f); } }
                // (driver: the adapter's own, or the first card's; flags: videos, and pictures in Windows' order of colours)
                Must(D3D11CreateDevice(adapter, adapter != null ? 0 : 1, IntPtr.Zero, 0x800 | 0x20, IntPtr.Zero, 0, 7, out var device, IntPtr.Zero, IntPtr.Zero)); ((ID3D10Multithread)device).SetMultithreadProtected(true); return device;
            }
            finally { Free(adapter); }
        }

        public IVideoPicture Next()
        {
            while (true)
            {
                Must(reader.ReadSample(Video, 0, out _, out var flags, out var at, out var sample));
                if (sample != null) return new Picture(this, sample, at / 1e7);
                if ((flags & 2) != 0) return null;   // (the end of the video; without it there is only a gap)
            }
        }
        public void Seek(double second)
        {
            // (past the end Windows refuses: MF_E_INVALID_POSITION. From just before it the last picture still comes)
            Must(reader.GetPresentationAttribute(Itself, Duration, out var length));
            var at = new PROPVARIANT { Type = 20, Value = (long)Math.Max(0, Math.Min(second * 1e7, length.Value - 1e6)) }; Must(reader.SetCurrentPosition(Guid.Empty, at));   // (20: VT_I8, in 100 ns)
        }
        public void Dispose()
        {
            Free(reader); Free(manager); Free(device); reader = null; manager = device = null; if (started) MFShutdown(); started = false;
        }

        sealed class Picture : IVideoPicture
        {
            readonly WindowsVideo of; IMFSample sample; public double At { get; }
            public Picture(WindowsVideo of, IMFSample sample, double at) { this.of = of; this.sample = sample; At = at; }
            public void CopyTo(int[] pixels)
            {
                Must(sample.ConvertToContiguousBuffer(out var buffer));
                try
                {
                    if (buffer is IMF2DBuffer flat) { Must(flat.Lock2D(out var top, out var pitch)); try { Rows(top, pitch, pixels); } finally { flat.Unlock2D(); } }
                    else { Must(buffer.Lock(out var start, out _, out _)); try { Rows(of.stride < 0 ? start + -of.stride * (of.Height - 1) : start, of.stride, pixels); } finally { buffer.Unlock(); } }
                }
                finally { Free(buffer); }
            }
            void Rows(IntPtr top, int pitch, int[] pixels) { for (int y = 0; y < of.Height; y++) Marshal.Copy(top + y * pitch, pixels, y * of.Width, of.Width); }
            public void Dispose() { Free(sample); sample = null; }
        }

        static void Must(int result) { if (result < 0) throw Marshal.GetExceptionForHR(result, new IntPtr(-1)); }
        static void Free(object o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }

        [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFShutdown();
        [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateAttributes(out IMFAttributes made, int size);
        [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateMediaType(out IMFMediaType made);
        [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateDXGIDeviceManager(out int token, out IMFDXGIDeviceManager made);
        [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IMFAttributes how, out IMFSourceReader made);
        [DllImport("dxgi.dll", ExactSpelling = true)] static extern int CreateDXGIFactory1(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        [DllImport("d3d11.dll", ExactSpelling = true)] static extern int D3D11CreateDevice([MarshalAs(UnmanagedType.IUnknown)] object adapter, int driver, IntPtr software, int flags, IntPtr levels, int count, int sdk, [MarshalAs(UnmanagedType.IUnknown)] out object device, IntPtr level, IntPtr context);

        [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort Type, A, B, C; public long Value, More; }

        // (mfobjects.h, mfreadwrite.h, dxgi1_4.h and d3d10.h, in their order; what is not used here has no real arguments written out)
        [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFAttributes
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
            [PreserveSig] int SetUINT32(in Guid key, int value);
            void SetUINT64(); void SetDouble(); void SetGUID(); void SetString(); void SetBlob();
            [PreserveSig] int SetUnknown(in Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
        }
        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaType
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            [PreserveSig] int GetUINT32(in Guid key, out int value);
            [PreserveSig] int GetUINT64(in Guid key, out long value);
            void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32();
            [PreserveSig] int SetUINT64(in Guid key, long value);
            void SetDouble();
            [PreserveSig] int SetGUID(in Guid key, in Guid value);
        }
        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSourceReader
        {
            void GetStreamSelection();
            [PreserveSig] int SetStreamSelection(int stream, [MarshalAs(UnmanagedType.Bool)] bool on);
            [PreserveSig] int GetNativeMediaType(int stream, int index, out IMFMediaType type);
            [PreserveSig] int GetCurrentMediaType(int stream, out IMFMediaType type);
            [PreserveSig] int SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType type);
            [PreserveSig] int SetCurrentPosition(in Guid format, in PROPVARIANT at);
            [PreserveSig] int ReadSample(int stream, int control, out int actual, out int flags, out long at, out IMFSample sample);
            void Flush(); void GetServiceForStream();
            [PreserveSig] int GetPresentationAttribute(int stream, in Guid key, out PROPVARIANT value);
        }
        [ComImport, Guid("7b981cf0-560e-4116-9875-b099895f23d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSourceReaderEx
        {
            void GetStreamSelection(); void SetStreamSelection(); void GetNativeMediaType(); void GetCurrentMediaType(); void SetCurrentMediaType(); void SetCurrentPosition(); void ReadSample(); void Flush(); void GetServiceForStream(); void GetPresentationAttribute();
            void SetNativeMediaType(); void AddTransformForStream(); void RemoveAllTransformsForStream();
            [PreserveSig] int GetTransformForStream(int stream, int index, out Guid kind, out IMFTransform part);
        }
        [ComImport, Guid("bf94c121-5b05-4e6f-8000-ba598961414d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFTransform
        {
            void GetStreamLimits(); void GetStreamCount(); void GetStreamIDs(); void GetInputStreamInfo(); void GetOutputStreamInfo();
            [PreserveSig] int GetAttributes(out IMFAttributes its);
        }
        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSample
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
            void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64(); void SetDouble(); void SetGUID(); void SetString(); void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration(); void SetSampleDuration(); void GetBufferCount(); void GetBufferByIndex();
            [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
        }
        [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaBuffer
        {
            [PreserveSig] int Lock(out IntPtr start, out int room, out int length);
            [PreserveSig] int Unlock();
        }
        [ComImport, Guid("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMF2DBuffer
        {
            [PreserveSig] int Lock2D(out IntPtr top, out int pitch);
            [PreserveSig] int Unlock2D();
        }
        [ComImport, Guid("eb533d5d-2db6-40f8-97a9-494692014f07"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFDXGIDeviceManager
        {
            void CloseDeviceHandle(); void GetVideoService(); void LockDevice(); void OpenDeviceHandle();
            [PreserveSig] int ResetDevice([MarshalAs(UnmanagedType.IUnknown)] object device, int token);
        }
        [ComImport, Guid("9b7e4e00-342c-4106-a19f-4f2704f689f0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ID3D10Multithread
        {
            void Enter(); void Leave();
            [PreserveSig] int SetMultithreadProtected([MarshalAs(UnmanagedType.Bool)] bool on);
        }
        [ComImport, Guid("1bc6ea02-ef36-464f-bf0c-21ca39e5168a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIFactory4
        {
            void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent(); void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter(); void EnumAdapters1(); void IsCurrent();
            void IsWindowedStereoEnabled(); void CreateSwapChainForHwnd(); void CreateSwapChainForCoreWindow(); void GetSharedResourceAdapterLuid(); void RegisterStereoStatusWindow(); void RegisterStereoStatusEvent(); void UnregisterStereoStatus(); void RegisterOcclusionStatusWindow(); void RegisterOcclusionStatusEvent(); void UnregisterOcclusionStatus(); void CreateSwapChainForComposition();
            void GetCreationFlags();
            [PreserveSig] int EnumAdapterByLuid(long luid, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object adapter);
        }
    }
}
