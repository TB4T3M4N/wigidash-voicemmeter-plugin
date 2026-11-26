# Voicemeeter Mute widget for WigiDash

![Live, muted and "Voicemeeter not running" states, with the default WigiDash theme (top) and a light theme (bottom)](docs/preview.png)

This widget shows the mute state of a Voicemeeter strip on the G.SKILL WigiDash.
A tap on the widget toggles the mute.
The widget reads the real state from Voicemeeter.
Thus the widget stays correct when you change the mute from a different location,
for example a mouse macro key, a Voicemeeter Macro Button, or the Voicemeeter window.

The widget does not send a hotkey.
It uses the Voicemeeter Remote API to read and set the value directly.

## 1. Function

| State | Display |
|---|---|
| Live (not muted) | Green microphone. Text: **LIVE**. |
| Muted | Red microphone with a slash. Text: **MUTED**. |
| Voicemeeter is not running | Grey microphone with a slash. Text: **Voicemeeter not running**. The widget tries to connect again automatically. |
| Voicemeeter Remote DLL is not found | Grey. Text: **Voicemeeter not found**. The widget tries again every 3 seconds. |
| The strip or Macro Button is not available | Grey. Text: **Not available**. Example: strip 7 on Voicemeeter Banana. |

Settings (in WigiDash Manager, select the widget):

- **Follow**: "Strip mute" or "Macro Button status".
- **Strip**: 0 to 7. The default is 0. On Voicemeeter Potato, strips 0 to 4 are hardware inputs and strips 5 to 7 are virtual inputs.
- **Macro Button**: 0 to 79. Use a "2 Position" Macro Button.
- **Button ON means muted**: Macro Button mode only. Clear this box if your button is ON when the microphone is live.
- **Label**: optional text below the icon. If the box is empty, the widget shows "Strip n" or "Button n".
- **Use global theme**: on by default. Refer to section 1.1.
- **Background**, **Text color**, **Font**: custom appearance. These buttons are available only when **Use global theme** is off. Each button opens the WigiDash Manager color or font selection.

### 1.1 Theme

When **Use global theme** is on, the widget uses the WigiDash Manager global theme:

| Item on the widget | Source |
|---|---|
| Background | Theme primary background color |
| Label text | Theme primary foreground color, theme primary font |
| Status text font | Theme secondary font |
| Corner shape | Theme corner radius |

The widget draws again when you change the global theme in WigiDash Manager.

The state colors do not change with the theme:

- Green ring, microphone and status text: live.
- Red ring, microphone and status text: muted.
- Grey ring and microphone: not running, not found, or not available. The widget makes this grey from the theme colors, so it has contrast with the theme background.

Reason: the WigiDash theme has no accent color. A theme color can also be red or green. Fixed state colors make sure that "live" and "muted" are always clear.
In the live and muted states, the background also gets a light green or red tint.

When **Use global theme** is off, the widget uses your custom background color, text color and font.
The default custom values are a dark grey background, white text and Segoe UI.

Supported widget sizes: 1x1, 2x1, 1x2 and 2x2.

## 2. Prerequisites

- Windows 10 or Windows 11.
- G.SKILL WigiDash Manager, installed in the default folder:
  `C:\Program Files (x86)\G.SKILL\WigiDash Manager\`
- Voicemeeter Potato, Banana or Basic. Version 3.0.1.4 / 2.0.5.4 / 1.0.7.4 or later is necessary for Macro Button mode.
- Visual Studio 2022 with the workload ".NET desktop development".
  Alternative: the .NET SDK 6 or later (for the `dotnet build` command).

Note: The repository does not contain `WigiDashWidgetFramework.dll`. The build uses the copy in the WigiDash Manager folder.

## 3. Build in Visual Studio

1. Download or clone this repository.
2. Open `WigiDashVoicemeeterMute.sln` in Visual Studio 2022.
3. Set the solution configuration to **Release**.
4. Select **Build > Build Solution**.
5. Make sure that the Output window shows "Build succeeded".
6. Find the output in this folder:
   `src\VoicemeeterMuteWidget\bin\Release\`
   The output is one file: `BFF3764E-4CD4-4595-A7EE-B46F7E3EA984.dll` (and a `.pdb` file).

Visual Studio restores the NuGet package `Microsoft.NETFramework.ReferenceAssemblies` automatically. You do not have to install the .NET Framework 4.7.2 targeting pack.

### 3.1 WigiDash Manager in a different folder

If WigiDash Manager is not in the default folder, set the MSBuild property `WigiDashFrameworkPath`.

Command line example:

```
dotnet build WigiDashVoicemeeterMute.sln -c Release -p:WigiDashFrameworkPath="D:\Apps\WigiDash Manager\WigiDashWidgetFramework.dll"
```

Visual Studio example: put a file with the name `Directory.Build.props` in the repository folder, with this content:

```xml
<Project>
  <PropertyGroup>
    <WigiDashFrameworkPath>D:\Apps\WigiDash Manager\WigiDashWidgetFramework.dll</WigiDashFrameworkPath>
  </PropertyGroup>
</Project>
```

If the build cannot find the file, the build stops with this error:
"WigiDashWidgetFramework.dll was not found at ...".

## 4. Install

1. Close WigiDash Manager. Make sure that it is not in the system tray.
2. Open this folder in File Explorer:
   `%AppData%\G.SKILL\WigiDashManager\Widgets\`
3. Make a new folder with the name `BFF3764E-4CD4-4595-A7EE-B46F7E3EA984`.
4. Copy all files from `src\VoicemeeterMuteWidget\bin\Release\` into the new folder.
5. Start WigiDash Manager.

Alternative (automatic copy): close WigiDash Manager, then use this command:

```
dotnet build WigiDashVoicemeeterMute.sln -c Release -p:InstallWidget=true
```

The build copies the files to `%AppData%\G.SKILL\WigiDashManager\Widgets\BFF3764E-4CD4-4595-A7EE-B46F7E3EA984\`.

Do not copy `WigiDashWidgetFramework.dll` into the widget folder.

## 5. Test procedure

Do these steps after the installation.

1. Start Voicemeeter Potato.
2. Start WigiDash Manager.
3. Find the widget **Voicemeeter Mute** in the widget list.
4. Put the widget on a page. Use the size 1x1.
5. Select the widget. In the settings, set **Follow** to "Strip mute".
6. Set **Strip** to the strip of your microphone. Example: strip 0 for hardware input 1.
7. Type a label, for example `Mic`.
8. Make sure that the widget shows the same state as the strip **M** (mute) button in Voicemeeter.
9. Tap the widget on the WigiDash.
   - Result: the Voicemeeter mute button changes. The widget changes to the other color.
10. Click the strip **M** button in the Voicemeeter window.
    - Result: the widget changes in less than 1 second.
11. Push your mouse macro key (the key that toggles the mute).
    - Result: the widget changes in less than 1 second. The widget does not become inverted.
12. Tap the widget, then push the mouse key, then tap the widget again.
    - Result: the widget always shows the same state as Voicemeeter.
13. Close Voicemeeter.
    - Result: the widget shows grey "Voicemeeter not running" in approximately 1 second.
14. Start Voicemeeter again.
    - Result: the widget shows the correct state again in approximately 5 seconds or less.
15. Theme test:
    1. In WigiDash Manager, change the global theme colors.
       - Result: the widget background and label change to the new theme colors. The green or red state color does not change.
    2. Select the widget. Set **Use global theme** to off. Select a background color.
       - Result: the widget uses the selected color.
    3. Set **Use global theme** to on again.
       - Result: the widget uses the theme colors again.
16. Optional, Macro Button mode:
    1. In Voicemeeter Macro Buttons, set a button to "2 Position".
    2. In the widget settings, set **Follow** to "Macro Button status" and set the button number.
    3. Click the Macro Button in the Macro Buttons window.
       - Result: the widget changes.
    4. Tap the widget.
       - Result: the Macro Button changes and runs its ON or OFF request.

After the test, remove your old Hotkey widget for the mute. The two widgets must not toggle the same mute from the same tap.

## 6. Troubleshooting

| Problem | Possible cause | Action |
|---|---|---|
| The build stops with "WigiDashWidgetFramework.dll was not found". | WigiDash Manager is not in the default folder. | Set `WigiDashFrameworkPath`. Refer to section 3.1. |
| The widget is not in the WigiDash Manager widget list. | The files are in the wrong folder, or WigiDash Manager did not restart. | Make sure that the DLL is in `%AppData%\G.SKILL\WigiDashManager\Widgets\BFF3764E-4CD4-4595-A7EE-B46F7E3EA984\`. Close WigiDash Manager fully (also from the system tray). Start it again. |
| The copy of the files fails with "file in use". | WigiDash Manager is open. | Close WigiDash Manager fully. Copy the files again. |
| Windows blocks the DLL. | The DLL came from a download. | Right-click the DLL, select **Properties**, select **Unblock**, then select **OK**. |
| The widget always shows "Voicemeeter not found". | Voicemeeter is not installed, or the Remote DLL is missing. | Install or repair Voicemeeter from vb-audio.com. Make sure that `VoicemeeterRemote64.dll` is in the Voicemeeter folder (usually `C:\Program Files (x86)\VB\Voicemeeter\`). |
| The widget always shows "Voicemeeter not running", but Voicemeeter is open. | A different Voicemeeter Remote client blocks the connection, or Voicemeeter is too old. | Update Voicemeeter. Close WigiDash Manager and Voicemeeter, then start Voicemeeter first and WigiDash Manager second. |
| The widget shows "Not available". | The strip number does not exist in your Voicemeeter edition (Basic: 0-2, Banana: 0-4, Potato: 0-7), or the Macro Button API is not available. | Select a different strip. Update Voicemeeter for Macro Button mode. |
| The widget shows the wrong strip. | The strip number is wrong. Strip numbers start at 0. | Set the correct number. Hardware input 1 is strip 0. |
| The widget does not use the theme colors. | **Use global theme** is off. | Select the widget. Set **Use global theme** to on. |
| The theme font is not used. | The theme font is not installed on this computer. | The widget uses Segoe UI instead. Install the font, or select a different font in the theme. |
| In Macro Button mode, the colors are inverted. | The button is ON when the microphone is live. | Clear **Button ON means muted**. |
| In Macro Button mode, a tap does not change the mute. | The Macro Button is a "Push" button, or its ON and OFF requests are empty. | Set the button to "2 Position". Put the mute command in "Request for Button ON" and "Request for Button OFF". |

## 7. Technical description

- `VoicemeeterRemote.cs`: interop with the Voicemeeter Remote API (`VoicemeeterRemote.h` in the [Voicemeeter SDK](https://github.com/vburel2018/Voicemeeter-SDK)). The code finds the Voicemeeter folder from the registry key `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\VB:Voicemeeter {17359A74-1236-5467}`, value `UninstallString`, the same as the SDK examples. It loads `VoicemeeterRemote64.dll` (64-bit process) or `VoicemeeterRemote.dll` (32-bit process).
- `VoicemeeterClient.cs`: one shared connection for all widgets in the process. One worker thread does all API calls: `VBVMR_Login`, `VBVMR_IsParametersDirty` and `VBVMR_MacroButton_IsDirty` every 20 ms, `VBVMR_GetParameterFloat` / `VBVMR_SetParameterFloat` on `Strip[n].Mute`, `VBVMR_MacroButton_GetStatus` / `VBVMR_MacroButton_SetStatus`, and `VBVMR_Logout` when the last widget is removed or WigiDash Manager closes.
- `MuteWidgetServer.cs` and `MuteWidgetInstance.cs`: the WigiDash widget (`IWidgetObject` and `IWidgetInstance` from [WigiDashWidgetFramework](https://github.com/ElmorLabs-WigiDash/WigiDashWidgetFramework)).
- `MuteRenderer.cs`: draws the widget image.
- `RenderTheme.cs`: reads the colors and fonts from `IWidgetManager.GlobalWidgetTheme` (`PrimaryBgColor`, `PrimaryFgColor`, `PrimaryFont`, `SecondaryFont`, `CornerRadius`), or from the custom settings. The widget instance subscribes to `IWidgetManager.GlobalThemeUpdated` and draws again when the theme changes.
- `SettingsControl.cs`: the settings panel (WPF, made in code).

After a tap, the widget shows the new state immediately. It reads the value from Voicemeeter again after 250 ms and after 1 second to confirm it.

## 8. License

MIT. Refer to [LICENSE](LICENSE).

This project is not affiliated with G.SKILL, ElmorLabs or VB-Audio.
Voicemeeter is a trademark of VB-Audio Software. WigiDash is a trademark of G.SKILL.
