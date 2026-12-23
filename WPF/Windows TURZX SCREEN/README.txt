TURZX Desktop Bridge v3 | Windows 11 x64 | Experimental
Standalone unsigned WPF .NET 9 build. No driver installer or firmware updater.
Keep v2. Only one app can own the panel at a time.

FIRST RUN — LEAVE THE DRIVER ALONE
Close both earlier bridges and the original tray utility. Keep the same
physical USB port throughout the comparison. Run TurzxV3.exe as a normal
user and check Connection. It should detect the current serial port (COM3).
Select Landscape flipped for your 480 x 320 panel. Run Test pattern and
verify red, green and blue bars. Click Benchmark. Save a screenshot of
the four readings before doing anything else. Display selection and strip
size do not affect Benchmark. Exit v3 before changing drivers.

BEFORE SWITCHING
Changing the driver is optional. It requires local admin permission and
will temporarily prevent the vendor app and v1/v2 from using this panel.
The virtual display driver is unrelated. Leave it installed.
In Device Manager, confirm Properties > Details > Device instance path
USB\VID_1A86&PID_5722\USB35INCHIPSV2
Record the existing driver and COM number. The expected Microsoft driver
is usbser.sys. Disconnect other devices with the same VID/PID first.
A driver binding can affect other devices with the same hardware ID.
If the device or current driver is ambiguous, stop here.

DIRECT TEST
1. Obtain Zadig from https://zadig.akeo.ie/ and open Options > List All Devices.
2. Locate only the USB Serial Device that disappears and returns when you
   unplug and reconnect the TURZX. Verify the USB ID 1A86 5722 AND the
   current driver usbser. Use the whole device, not an MI_00 or MI_01 entry.
   Never select a hub, controller, keyboard, mouse or virtual display.
   If you see only interface entries or a different driver, stop.
3. Select WinUSB as the target and use Replace Driver for this device only.
   Do not disable signing checks. If Windows blocks installation, stop.
4. Reopen v3. Connection should read WinUSB. Run Test pattern first. If
   bars are absent or corrupted, stop and restore serial. Otherwise run
   Benchmark and screenshot the result. Repeat both runs if close.
5. To stream, select the virtual 960 x 640 display, choose 8 rows for
   pointer priority or 16 for balanced use, then Stream. Stop ends capture.
   The last image remains visible. Test pattern replaces it.
   V3 uses the same GDI capture and approximate arrow as v2.

RESTORE MICROSOFT USB SERIAL
Close v3. In Device Manager locate the panel under USB devices and check
the exact instance path again. On Driver choose Roll Back Driver if
available. Otherwise use Update driver > Browse my computer > Let me pick
and choose the compatible Microsoft USB Serial Device if listed.
If absent, follow the Zadig FAQ for this device only. Uninstall device and
select removal of the driver package ONLY if it is the new Zadig package
for this panel. Never remove a Microsoft system driver. If uncertain stop.
Unplug and reconnect. Confirm usbser.sys under Ports and run v3 Refresh.
Windows may assign a different COM number. Verify the serial pattern.
https://github.com/pbatard/libwdi/wiki/FAQ

READING THE RESULTS
Three uncompressed 300 KiB gradients per row. Compare serial batch and USB
bulk at 3,840 (landscape), 16,384 and 65,536 bytes. The serial-only first
row flushes every frame. The USB-only last row requests a whole frame per
write. Windows can split writes. Rates measure host completion, not LCD
scanout. A similar result cannot isolate firmware from controller limits.
No hardware speed gain is assumed. A failed USB setup or short write stops
the test. Reconnect after a partial transfer. WinUSB requires a registered
device interface GUID and access to associated interface 1. The program
checks the device identity, CDC data class and 64-byte bulk OUT pipe 02.
It sets 115200 8N1 and DTR/RTS using CDC control requests.

BUILD AND CHECK
Open Turzx.sln in VS 2022 with .NET 9 desktop development.
dotnet run --project Checks -c Release
dotnet publish App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
Reference https://github.com/mathoudebine/turing-smart-screen-python/blob/main/library/lcd/lcd_comm_rev_a.py
https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/using-winusb-api-to-communicate-with-a-usb-device
