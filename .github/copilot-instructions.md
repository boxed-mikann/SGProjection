# SGProjection implementation instructions

- Language/runtime: C# 14 / .NET 10.
- The solution target is `net10.0-windows10.0.19041.0` for platform/app projects and `net10.0` for Core.
- Follow the dependency direction: App -> Platform -> Core.
- Core must not reference WPF, Direct2D, Direct3D, WinRT, or Win32 APIs.
- Use immutable records for state and avoid mutable collection exposure.
- Preserve the existing spike verification approach and use GPU readback for real rendering checks.
- D3D/D2D contexts belong to the render thread and all cross-thread access must use `GpuLock`.
- Protect D3D device access with `SetMultithreadProtected(true)`.
- Do not add OpenCV, SharpDX, custom HLSL, or arbitrary custom pixel shaders.
- Keep homography and geometry calculations in Core as double-precision operations.
- Keep state persistence tolerant of corrupt or incompatible JSON and return a valid default state.
