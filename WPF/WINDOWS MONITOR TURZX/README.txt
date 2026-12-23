PULSE 1.0   |   Windows x64   |   TURZX USB35INCHIPSV2

Extract the archive and launch Pulse.exe. The self-contained .NET 9 build
starts in local preview. First CPU and network deltas need two samples.
Close Desktop Bridge and the vendor utility. Leave Landscape flipped on
for the orientation used in v4. Click Connect WinUSB. To reverse orientation,
disconnect, adjust the checkbox, then connect again. No driver changes.

Select any enabled screen to preview it. Turn off Auto rotate to pin it.
Move up / Down changes the rotation sequence. Hide skips the selected
screen. Select a hidden entry and click Show to restore it. At least one
screen must remain visible. The interval applies to every screen.
Four overview positions are independently selectable. Theme, accent,
sort mode and settings persist in %LOCALAPPDATA%\TurzxPulse\settings.json.
With the app closed, remove that file to reset defaults.

Data stays local. History holds 60 samples at approximately one second
intervals. Empty history starts at zero. Network charts scale independently
and sum active non-loopback, non-tunnel adapters including virtual adapters,
so traffic can count twice. Process CPU uses total system capacity and
memory shows working set. Process counts include inaccessible processes
which may be absent from rankings. Process names appear on the device.
Stopping output leaves the last frame visible. Large page changes can
take over one second on this panel. The newest pending frame wins.

Build from source with Visual Studio 2022 and .NET 9 desktop development.
Open Pulse.sln or use the following commands from the extracted folder.
dotnet run --project Checks
dotnet publish Pulse -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
