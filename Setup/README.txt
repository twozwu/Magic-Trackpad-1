ReTrack – Driver for Magic Trackpad
===================================

This is experimental software made by an individual. It is not a product of Apple or Microsoft and comes without any warranty.

You need
  - Windows 11 x64
  - A first-generation Apple Magic Trackpad (the Bluetooth model with replaceable batteries), already paired in Windows
  - Secure Boot turned off in the BIOS/UEFI
  - Another mouse, because the trackpad may stop working for a while during installation

Before you install
  - Windows test mode is turned on and a kernel driver without Microsoft's signature is installed. Both make the system less secure
  - A kernel driver can cause a blue screen. Save your work and create a restore point first
  - The anti-cheat programs of some games refuse to run in test mode
  - If you use BitLocker, back up the recovery key before changing Secure Boot
  - A service with the highest system rights is installed, so the trackpad also works on the administrator prompt and the sign-in screen
  - A certificate is made on your computer and trusted there. Its private key is deleted right after signing

Install
  1. Extract the whole zip file; do not run Setup from inside it
  2. Run Setup.exe, type 1, read the explanation and type Y
  3. Restart the computer
  4. Run Setup.exe again and type 1
  5. Turn the trackpad off and on again

Windows may show "Windows protected your PC", because this program has no paid signature.
Continue only if you trust the person who gave you the file.

Check: run Setup.exe and type 3.
If another vendor's driver (such as Apple Boot Camp or MagicUtilities) takes over the trackpad: run Setup.exe and type 4. It asks about each driver and makes a backup before deleting it.
Remove: run Setup.exe, type 2, then restart. Your settings stay in %APPDATA%\TrackpadMouse; you can delete them yourself.

Update: once a week the gesture program looks for a new version on GitHub and shows a notification. Click it to open the download page, extract the new zip file, run its Setup.exe and type 1. Your settings are kept. To turn the check off, use "Updates" in the menu of the tray icon.

Language: that of Windows, or English if there is no translation. Type 5 in Setup.exe to change it; in the gesture program use "Language" in the menu of the tray icon.
To use Setup.exe in another language, copy en.json.sample in the Languages folder to, for example, it.json, translate it, and run Setup.exe again.

If Windows shows a blue screen at startup: turn the trackpad off and start again. If that does not help, remove the software in safe mode.

Icon by Icons8: https://icons8.com
Contains the .NET runtime; see files\dotnet-license.txt and files\dotnet-notices.txt for its licenses.
