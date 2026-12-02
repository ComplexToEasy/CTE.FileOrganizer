# Application assets

`app.ico` is the Windows application icon embedded into `CTE.FileOrganizer.App.exe`
through the `ApplicationIcon` property. WPF windows use the executable icon for
their title bar, taskbar and Alt+Tab entry, so no per-window `Icon` attribute is
needed.

## Source

The artwork is the Complex To Easy brand app icon published by the website:

- Source: `ComplexToEasyWeb/web/public/icons/icon-512.png` (512x512 PNG)
- The same image backs the website's installable web app icon.

`app.ico` contains PNG-compressed frames at 16, 20, 24, 32, 40, 48, 64, 128 and
256 pixels, generated from that single 512x512 source with high-quality bicubic
downscaling. Nothing is drawn or recolored; only the size changes.

## Regenerating

Windows Explorer, Visual Studio and the build only need the committed `.ico`.
If the brand icon changes, regenerate it from the square source rather than
editing the `.ico` by hand:

1. Export or locate a square PNG of the brand icon.
2. Downscale it to the sizes listed above and store each frame as PNG inside an
   ICO container (16-byte directory entries, `0` meaning 256 pixels).
3. Keep the file at `Assets/app.ico` and rebuild; `ApplicationIcon` embeds it.

Do not commit a 512 pixel frame: Windows expects the largest frame to be 256
pixels, and extra large frames bloat the executable without being used.
