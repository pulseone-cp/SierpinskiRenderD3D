# Sierpinski Render

A small Windows Forms application that renders the Sierpinski triangle using the classic "chaos game" method. The drawing pipeline has been updated to prefer a Direct3D 11–capable canvas for smoother, flicker‑free rendering. When Direct3D isn't available, the app falls back to a lightweight GDI+ software renderer with the same API.

## Requirements
- Windows 7 SP1 or newer (Direct3D 11 runtime is recommended; fallback works without it)
- .NET Framework 4.8
- IDE: JetBrains Rider or Microsoft Visual Studio 2019/2022 (or later) with .NET desktop development tools
- No external DirectX SDK or NuGet packages are required; the app checks for the system `d3d11.dll` at runtime.

## Getting Started
1. Open the solution file `SierpinskiRender.sln` in your IDE.
2. Select Debug (or Release) and Any CPU.
3. Build and run the solution. The main form will appear with the canvas and controls at the top.

## Controls and Features
- Start/Stop: Starts or stops the render loop.
- Export: Saves the current image to PNG, JPEG, or BMP.
- Show traces: Intended for the legacy 2D bitmap mode only. In the current Direct3D‑backed vector mode, tracing overlays are not rendered (the app still supports step‑by‑step progression when a delay is set).
- Delay (ns): Optional delay between steps in nanoseconds (useful for stepping/observing behavior). Large values will sleep in millisecond chunks for efficiency.
- Zoom: Adjusts the triangle size relative to the canvas. Window resizing will reproject the points without recomputing them.

## Rendering Pipeline (Direct3D‑first)
- The UI hosts a persistent vector canvas control (`PersistentVector3DCanvas`). The app prefers a Direct3D‑capable version of that control (`DirectXRendererStub`) which currently detects D3D11 availability via `d3d11.dll` and shares the same drawing API as the software fallback.
- Points are accumulated into a scene (`VectorScene3D`) and drawn in batches to keep the UI responsive. Camera parameters (zoom, future yaw/pitch) reproject without recomputing the point set.
- If Direct3D isn't available, the canvas renders using GDI+ with double‑buffering to avoid flicker.

### Notes about the previous Paint/Bitmap approach
- The old owner‑draw PictureBox path (byte buffer + LockBits/UnlockBits + Paint overlay) is still present in the codebase for reference and can be re‑enabled, but it's no longer the default.
- Because the vector canvas is now the default, "Show traces" overlays from the PictureBox path are not shown in the D3D/GDI+ vector mode.

## Troubleshooting
- No image? Click Start to begin rendering.
- Not using Direct3D? Your system may not expose `d3d11.dll` (e.g., very old Windows or stripped environments). The app will automatically fall back to the software renderer.
- Exported images: Export saves the current canvas output at its current size. In vector mode, points are rasterized to the current control resolution.

## Project Structure
- `SierpinskiRender/`
  - `Rendering/`
    - `DirectXRendererStub.cs` — detects Direct3D 11 availability and exposes the same API as the software canvas.
    - `PersistentVector3DCanvas.cs` — vector canvas control with a GDI+ fallback implementation.
    - `VectorScene3D.cs`, `MathTypes.cs` — simple 3D math and scene container.
  - `Form1.cs`, `Form1.Designer.cs`, `Program.cs` — application UI and loop.
- `SierpinskiRender.sln` — Solution file.

## License
No license has been specified for this repository. If you intend to make this code public or redistribute it, consider adding a software license.
