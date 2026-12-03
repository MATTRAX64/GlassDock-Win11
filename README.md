# GlassDock

![Description](GlassDock-apercu.png)
A customizable taskbar for Windows 11 inspired by Liquid Glass.

- Drag and drop to rearrange apps or group them into folders.
- Preview open windows and access the Windows calendar, Quick Settings, and system tray.
- Adjust the dock’s size and opacity, hide it in fullscreen, or start it with Windows.

## Get started

On Windows 11 (64-bit), download GlassDock from **Releases**. If you download an archive, extract it first. Then run `GlassDock.exe`. The standalone EXE includes .NET.

Right-click the dock to open Settings. Use the power button in Settings to quit GlassDock and restore the Windows taskbar.

## Build from source

With the .NET 10 SDK installed, run:

```powershell
dotnet publish GlassDock.csproj -c Release -p:PublishProfile=Standalone
```

The executable is saved to `dist/standalone/GlassDock.exe`.

## License

MIT
