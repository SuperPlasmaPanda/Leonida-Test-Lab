// capture-window.exe <window handle> <out.bmp>
//
// One picture of a window's own content, through Windows.Graphics.Capture: the picture the window itself shows, also
// when another window covers it (the screen is never copied, so it can't be a picture of someone's own programs).
// The whole window (title bar and borders included) is written as a 32-bit top-down BMP; the Test Lab cuts it to the
// game's picture. Exit 0 with the file written, else 1 with the reason on stderr (the Test Lab then tries its other ways).
// A minimized window shows nothing to capture: no frame comes, and after 4 s it gives up.
// (The same program also stands in for a game while the Test Lab reads how a build's launcher starts it: stand_in.rs.)

mod stand_in;

use std::{fs::File, io::Write, sync::mpsc, time::Duration};
use windows::{
    Foundation::TypedEventHandler,
    Graphics::Capture::{Direct3D11CaptureFrame, Direct3D11CaptureFramePool, GraphicsCaptureItem},
    Graphics::DirectX::{Direct3D11::IDirect3DDevice, DirectXPixelFormat},
    Win32::Foundation::{HMODULE, HWND},
    Win32::Graphics::Direct3D::D3D_DRIVER_TYPE_HARDWARE,
    Win32::Graphics::Direct3D11::*,
    Win32::Graphics::Dxgi::IDXGIDevice,
    Win32::System::WinRT::Direct3D11::{CreateDirect3D11DeviceFromDXGIDevice, IDirect3DDxgiInterfaceAccess},
    Win32::System::WinRT::Graphics::Capture::IGraphicsCaptureItemInterop,
    Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize},
    Win32::UI::WindowsAndMessaging::IsWindow,
    core::{Error, IInspectable, Interface, Ref, Result, factory},
};

fn main() -> std::process::ExitCode {
    if let Some(code) = stand_in::answer() {
        std::process::exit(code);
    }
    match run() {
        Ok(()) => std::process::ExitCode::SUCCESS,
        Err(e) => {
            eprintln!("capture-window: {e}");
            std::process::ExitCode::FAILURE
        }
    }
}

fn fail(msg: &str) -> Error {
    Error::new(windows::core::HRESULT(0x80004005u32 as i32), msg)
}

fn run() -> Result<()> {
    let args: Vec<String> = std::env::args().collect();
    let told = args.len() == 4 && args[3] == "when-told"; // (capturing already, and the first frame after a line on the standard input is the one)
    if args.len() != 3 && !told {
        return Err(fail("usage: capture-window <window handle> <out.bmp> [when-told]"));
    }
    let handle: i64 = args[1].parse().map_err(|_| fail("the window handle is not a number"))?;
    let hwnd = HWND(handle as isize as *mut core::ffi::c_void);
    if !unsafe { IsWindow(Some(hwnd)) }.as_bool() {
        return Err(fail("no such window"));
    }
    unsafe { RoInitialize(RO_INIT_MULTITHREADED)? };

    // a Direct3D 11 device to receive the frames on
    let mut device: Option<ID3D11Device> = None;
    let mut context: Option<ID3D11DeviceContext> = None;
    unsafe {
        D3D11CreateDevice(
            None,
            D3D_DRIVER_TYPE_HARDWARE,
            HMODULE::default(),
            D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            None,
            D3D11_SDK_VERSION,
            Some(&mut device),
            None,
            Some(&mut context),
        )?
    };
    let device = device.ok_or_else(|| fail("no Direct3D 11 device"))?;
    let context = context.ok_or_else(|| fail("no Direct3D 11 context"))?;
    let dxgi: IDXGIDevice = device.cast()?;
    let winrt_device: IDirect3DDevice = unsafe { CreateDirect3D11DeviceFromDXGIDevice(&dxgi)? }.cast()?;

    // the window as a capture item, one frame
    let interop = factory::<GraphicsCaptureItem, IGraphicsCaptureItemInterop>()?;
    let item: GraphicsCaptureItem = unsafe { interop.CreateForWindow(hwnd)? };
    let size = item.Size()?;
    // (two buffers: a frame can be read while the next comes in)
    let pool = Direct3D11CaptureFramePool::CreateFreeThreaded(&winrt_device, DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, size)?;
    let session = pool.CreateCaptureSession(&item)?;
    let _ = session.SetIsCursorCaptureEnabled(false); // (not on every Windows version: a cursor or a border is no failure)
    let _ = session.SetIsBorderRequired(false);
    let (tx, rx) = mpsc::channel::<Direct3D11CaptureFrame>();
    pool.FrameArrived(&TypedEventHandler::new(
        move |p: Ref<Direct3D11CaptureFramePool>, _: Ref<IInspectable>| {
            if let Some(f) = p.as_ref().and_then(|p| p.TryGetNextFrame().ok()) {
                let _ = tx.send(f);
            }
            Ok(())
        },
    ))?;
    session.StartCapture()?;
    if told {
        // (a capture's first real frame can be more than a second in coming: those before the word are let go)
        let (word, now) = mpsc::channel::<bool>();
        std::thread::spawn(move || word.send(matches!(std::io::stdin().read_line(&mut String::new()), Ok(n) if n > 0)));
        loop {
            match now.try_recv() {
                Ok(true) => break,
                Err(mpsc::TryRecvError::Empty) => drop(rx.recv_timeout(Duration::from_millis(5))),
                _ => return Err(fail("never told when")),
            }
        }
        while rx.try_recv().is_ok() {}
    }

    // The first frames of a capture can be black (the window's picture before the capture has its first real one from
    // the game): frames are read until one is not, for up to 4 s. Only a window that stays black is a failure.
    let until = std::time::Instant::now() + Duration::from_secs(4);
    let mut got: Option<(u32, u32, Vec<u8>)> = None;
    let mut frames = 0;
    while got.is_none() {
        let left = until.saturating_duration_since(std::time::Instant::now());
        if left.is_zero() { break; }
        let frame = match rx.recv_timeout(left) { Ok(f) => f, Err(_) => break };
        frames += 1;
        let content = frame.ContentSize()?;
        let access: IDirect3DDxgiInterfaceAccess = frame.Surface()?.cast()?;
        let texture: ID3D11Texture2D = unsafe { access.GetInterface()? };
        let mut desc = D3D11_TEXTURE2D_DESC::default();
        unsafe { texture.GetDesc(&mut desc) };
        let width = desc.Width.min(content.Width.max(1) as u32);
        let height = desc.Height.min(content.Height.max(1) as u32);
        desc.Usage = D3D11_USAGE_STAGING;
        desc.BindFlags = 0;
        desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ.0 as u32;
        desc.MiscFlags = 0;
        let mut staging: Option<ID3D11Texture2D> = None;
        unsafe { device.CreateTexture2D(&desc, None, Some(&mut staging))? };
        let staging = staging.ok_or_else(|| fail("no staging texture"))?;
        unsafe { context.CopyResource(&staging, &texture) };
        drop(frame); // (its buffer back to the pool for the next)
        let mut mapped = D3D11_MAPPED_SUBRESOURCE::default();
        unsafe { context.Map(&staging, 0, D3D11_MAP_READ, 0, Some(&mut mapped))? };
        let row = (width * 4) as usize;
        let mut pixels = Vec::with_capacity(row * height as usize);
        for y in 0..height as usize {
            let src = unsafe { std::slice::from_raw_parts((mapped.pData as *const u8).add(y * mapped.RowPitch as usize), row) };
            pixels.extend_from_slice(src);
        }
        unsafe { context.Unmap(&staging, 0) };
        if !pixels.chunks_exact(4).all(|p| p[0] == 0 && p[1] == 0 && p[2] == 0) {
            got = Some((width, height, pixels));
        }
    }
    let _ = session.Close();
    let _ = pool.Close();
    let (width, height, pixels) = match got {
        Some(g) => g,
        None if frames == 0 => return Err(fail("no frame came in 4 s (minimized?)")),
        None => return Err(fail(&format!("every frame was all black ({frames} in 4 s)"))),
    };
    write_bmp(&args[2], width, height, &pixels).map_err(|e| fail(&format!("could not write {}: {e}", args[2])))
}

// 32-bit BGRA, top-down (negative height), no compression
fn write_bmp(path: &str, width: u32, height: u32, pixels: &[u8]) -> std::io::Result<()> {
    let data = pixels.len() as u32;
    let mut h = Vec::with_capacity(54);
    h.extend_from_slice(b"BM");
    h.extend_from_slice(&(54 + data).to_le_bytes());
    h.extend_from_slice(&0u32.to_le_bytes());
    h.extend_from_slice(&54u32.to_le_bytes());
    h.extend_from_slice(&40u32.to_le_bytes());
    h.extend_from_slice(&(width as i32).to_le_bytes());
    h.extend_from_slice(&(-(height as i32)).to_le_bytes());
    h.extend_from_slice(&1u16.to_le_bytes());
    h.extend_from_slice(&32u16.to_le_bytes());
    h.extend_from_slice(&0u32.to_le_bytes());
    h.extend_from_slice(&data.to_le_bytes());
    h.extend_from_slice(&2835i32.to_le_bytes());
    h.extend_from_slice(&2835i32.to_le_bytes());
    h.extend_from_slice(&0u32.to_le_bytes());
    h.extend_from_slice(&0u32.to_le_bytes());
    let mut f = File::create(path)?;
    f.write_all(&h)?;
    f.write_all(pixels)?;
    Ok(())
}
