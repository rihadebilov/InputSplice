# InputSplice

InputSplice records one Windows monitor and a synchronized timeline of mouse events and optional keystrokes. Use it to review UI tests, document a workflow, or give an AI model the actions behind a screen recording.

## Download and run

[Download the latest Windows x64 release](https://github.com/rihadebilov/InputSplice/releases/latest/download/InputSplice.exe) or [build from source](#build-and-test) for v1.0.3.

Run the EXE as a regular user on Windows 10 or 11 with .NET Framework 4.8 and Windows Media Foundation. Windows N editions may need the Media Feature Pack. No installer, OBS, or external encoder is required.

1. Choose a monitor, FPS and resolution. **Original** is the default. **1080p**, **720p** and **480p** limit video height, preserve the aspect ratio to the nearest even width and never upscale. Choose a local output folder. The default is `Videos\InputSplice`.
2. Choose a mouse movement rate from 10 to 240 Hz or turn movement logging off. Clicks and wheel events are always logged. **Record keyboard** is off by default. Enabling it records keys across all apps and monitors, including keys typed into password fields.
3. Click **Start Recording** or press **Ctrl + Shift + F9**. You can change the shortcut to Ctrl + Shift with any key from F1 through F12.
4. Switch to the application you want to record. The red timer stays visible when InputSplice is minimized. Drag it to move it within the selected monitor. It shows **REC + KEYS** when keyboard recording is enabled.
5. Click the timer, use the shortcut again, or click **Stop Recording**. Stopping before the first frame cancels the session. After **Saved**, select **Open last recording** to go directly to that session's folder. **Open folder** opens the output folder.

InputSplice remembers the monitor, resolution, FPS, shortcut, keyboard and mouse choices, movement rate, output folder and last successful recording on this PC. If the saved monitor is unavailable at launch, check the primary monitor selection before starting.

## Session files

Each session gets a unique timestamped folder. The application writes events as they arrive and closes the files on stop.

| File | Contents |
| --- | --- |
| `recording.mp4` | H.264 video of the selected monitor, including the pointer and recording indicator |
| `events.json` | Ordered array of keyboard, button, movement, and wheel events |
| `events.csv` | Same events in a table, with empty cells for unavailable values |
| `events.ai.txt` | Compact text with video dimensions, FPS, monitor origin, ordered events and a keyboard code table when needed |
| `metadata.json` | Monitor bounds, source and video dimensions, FPS, duration, event count, timing, repeated frames, keyboard setting and stop flags for low space or display changes |

Example of a left click on a monitor whose desktop origin is (-1920, 0).

```json
[
  {"id":1,"timestamp_ms":1250.123,"timestamp_s":1.250123,"delta_ms":1250.123,"type":"button","key":"left","state":"down","x":420,"y":300,"desktop_x":-1500,"desktop_y":300,"scroll_delta":null,"hold_ms":null,"vk":null,"scan_code":null,"extended":null},
  {"id":2,"timestamp_ms":1330.789,"timestamp_s":1.330789,"delta_ms":80.666,"type":"button","key":"left","state":"up","x":420,"y":300,"desktop_x":-1500,"desktop_y":300,"scroll_delta":null,"hold_ms":80.666,"vk":null,"scan_code":null,"extended":null}
]
```

```csv
id,timestamp_ms,timestamp_s,delta_ms,type,key,state,x,y,desktop_x,desktop_y,scroll_delta,hold_ms,vk,scan_code,extended
1,1250.123,1.250123,1250.123,button,left,down,420,300,-1500,300,,,,,
2,1330.789,1.330789,80.666,button,left,up,420,300,-1500,300,,80.666,,,
```

Keyboard events include the Windows virtual key, scan code, and extended-key flag. Repeated key-down events keep the original press time. A release has a hold duration when its press was observed. Mouse buttons are `left`, `right`, `middle`, `x1`, and `x2`. Wheel deltas are signed Windows units, typically 120 per notch. Horizontal wheel events use `scroll_horizontal`.

## Timing and coordinates

The video timeline and input hooks share a monotonic Windows performance counter through `Stopwatch`. The first video presentation timestamp is zero. Event timestamps measure callback arrival since recording started. Timestamps, deltas, and holds are calculated from raw ticks and rounded to 0.001 ms. Seconds use six decimal places. The first delta is measured from zero. Use the event ID to order events with identical timestamps.

The reported precision does not guarantee measurement accuracy. Windows scheduling, input delivery, capture, and encoding affect actual timing. The first captured image can arrive after time zero. Late frames repeat the previous image to preserve the timeline. Metadata reports the first and last capture times, maximum capture duration, and repeat count.

`x` and `y` point directly into the encoded video. `desktop_x` and `desktop_y` keep the original physical coordinates relative to the primary monitor. Both axes increase right and down. Before resizing, an odd source dimension loses one pixel on the right or bottom for H.264. Each axis uses `floor((desktop - monitor_origin) * video_size / source_size)`. Coordinates outside the video stay outside. For example, the center of a 1920×1080 display maps to (427, 240) in an 854×480 video.

## Using a recording with an AI model

Review the files for sensitive information before sharing. Send `recording.mp4` and `events.ai.txt`. Ask the model to compare the frames before and after each click. At 30 FPS, a click at 1.250123 seconds falls near zero-based frame 37. Use the video dimensions to exclude off-monitor clicks.

Each event line starts with the time in seconds. Row order gives the ID starting at 1. A pair of coordinates alone is a move. Release events include the measured hold time when known. For the exact delta, subtract the previous timestamp (initially zero), then apply a trailing `dt+` or `dt-` if present. These add or subtract one microsecond to preserve independent rounding. The key map distinguishes keys sharing a name. Omitted values are null.

When resizing, multiple source pixels can share a video pixel. The optional `r` value preserves their exact location on the desktop using the formula in the file header. Use `x` and `y` directly for video analysis. Lower resolutions can make small text harder to read.

## Privacy and limitations

Recording starts only on an explicit action. With **Record keyboard** off, InputSplice skips the keyboard hook. The start/stop shortcut still works. Your choice persists across restarts. Text visible on the recorded screen can still appear in the MP4.

Preferences are saved in `%LOCALAPPDATA%\InputSplice\settings.json`. The app reads the previous shortcut from `hotkey.txt` on upgrade. It has no telemetry or upload service. Choose a folder outside cloud sync if recordings must stay on this device.

- Input covers the interactive desktop, including other applications and monitors. The MP4 contains only the chosen monitor.
- InputSplice checks per-monitor DPI and verifies the selected display's position and dimensions against the current Windows display mode before starting. A change to that display's bounds or a disconnect stops the recording and saves captured frames. Check the monitor selection before restarting.
- Protected video, secure desktops, and some exclusive fullscreen applications may appear blank.
- Recording requires at least 256 MiB free to start. InputSplice checks about every two seconds and stops to save if free space falls below 128 MiB. Other writes can still exhaust the drive before saving finishes.
- High resolutions and 120 FPS depend on capture and encoder throughput. Check `repeated_frames` when reviewing fast actions.
- A bounded queue separates input from disk writes. If the queue fills or writing fails, the session stops with an error. A crash or power loss can leave incomplete files.

## Build and test

Dependencies are the Windows .NET Framework 4.8 compiler, WinForms, System.Web.Extensions, GDI, and Media Foundation. The build uses Windows PowerShell or PowerShell 7 and requires no package downloads.

```powershell
git clone https://github.com/rihadebilov/InputSplice.git
cd InputSplice
.\build.ps1
.\build\InputSplice.exe
```

Run `.\build.ps1 -Offline` to check display geometry, preferences, UI state, early cancellation, disk limits, mouse filtering, timing, all three event formats, resolution presets and MP4 encoding at all three frame rates using synthetic input and video frames.

Run `.\build.ps1 -Test` in an interactive desktop session for live capture tests. They briefly record the primary display with keyboard recording off and on and send F24 down and up. Close sensitive windows first. Test files stay under `build\test-output`.

## License

[MIT](LICENSE)
