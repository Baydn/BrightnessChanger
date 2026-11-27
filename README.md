# Brightness

A small, fast Windows app that finds every monitor you have and gives each one a brightness slider.

![Screenshot](docs/screenshot.png)

- **Every display:** external monitors over DDC/CI, laptop screens through Windows (WMI)
- **One slider for all:** "All displays" moves every monitor together
- **Smooth:** brightness is sent in the background, and only the latest slider value goes out, so dragging never lags
- **Reliable:** commands are spaced out for slow monitors, and the final value is read back and resent if a monitor dropped it
- **Identify:** click a monitor's icon to flash its number on that screen
- **Stays in sync:** picks up changes made with a monitor's own buttons when the window is focused, and re-detects when you plug in or remove a display
- Windows 11 Mica design with rounded corners and a dark theme; mouse-wheel fine-tuning; only one copy runs at a time

## Install

Needs Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/Baydn/BrightnessChanger.git
cd BrightnessChanger
.\install.ps1            # add -Desktop for a desktop shortcut too
```

This installs to `%LOCALAPPDATA%\Programs\Brightness` and adds **Brightness** to the Start menu. To pin it, open Start, search *Brightness*, right-click it and choose **Pin to taskbar**. Run `install.ps1` again to update; the pin keeps working.

## Usage

- Drag a slider, or scroll over it to change brightness in 2% steps.
- Click a monitor's icon to show its number on that screen.
- Use ↻ in the title bar to search for displays again.

## If a monitor doesn't respond

- Turn on **DDC/CI** in the monitor's on-screen menu.
- Some picture modes lock brightness (energy saving, HDR, dynamic contrast, "eco" or reader modes). Switch to a standard or user mode.
- Some cables, docks and KVM switches don't pass DDC/CI through. Try a direct DisplayPort/HDMI connection.

## Build

```powershell
dotnet build -c Release
```

`tools/make-icon.ps1` regenerates `Assets/app.ico`.

## License

MIT
