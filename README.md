# Wired for Windows

[![CI](https://github.com/nark/Wired-Windows/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/nark/Wired-Windows/actions/workflows/windows.yml)
[![C#](https://img.shields.io/badge/C%23-.NET%2010-512bd4.svg)](https://dotnet.microsoft.com)
[![Swift](https://img.shields.io/badge/swift-6.2-orange.svg)](https://www.swift.org)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-lightgrey)](https://github.com/nark/Wired-Windows)
[![Version](https://img.shields.io/github/v/tag/nark/Wired-Windows?sort=semver)](https://github.com/nark/Wired-Windows/tags)
[![License](https://img.shields.io/badge/license-BSD-blue.svg)](https://github.com/nark/Wired-Windows/blob/main/LICENSE)

The native Windows client of [Wired 3](https://wired.read-write.fr/): chats, private messages, boards, files
and transfers, trackers and the administration of servers. The interface is written in C# with WinUI 3. The
protocol and its cryptography are those of the other Wired programs: the
[WiredSwift](https://github.com/nark/WiredSwift) library, in Swift, behind a small C interface.

**State: beta.** It covers most of what the macOS client does; folder synchronization is not there. The interface is in English
and in French. It connects to every Wired 3 server; the search in a folder and the limits of the
transfers need one of version 3.0 beta 29.

## Requirements

- Windows 11, on arm64 or x64. It has been used on arm64 only so far. It is built for Windows 10 version 1809 and later,
  where nobody has tried it.
- About 250 MB on disk. Nothing else to install: .NET, the Windows App SDK and the Swift runtime are in the folder.

## Installing

Download an installer (`-setup.exe`) from the [releases](https://github.com/nark/Wired-Windows/releases): `x64` for a computer
with an Intel or AMD processor, which is most of them, `arm64` for one with a Snapdragon processor. Open it. It installs Wired
for you alone, in `%LOCALAPPDATA%\Programs\Wired`, without administrator rights, and puts it in the Start menu. Wired does not
start with Windows and takes over no kind of file.

**The portable version** is the zip of the same name: extract it whole where you like and open `Wired.exe`. Started from inside
the zip, the program does not find its other files. Its data is in the same place as that of the installed version.

**From the zip to the installer**: quit Wired, run the installer, then delete the folder you had extracted. Your servers,
messages and settings are found again.

**The first time**, Windows shows "Windows protected your PC": it does not know the program, which is not signed yet. Choose
**More info**, then **Run anyway**. Where Smart App Control is on, Windows refuses to start it, and only turning Smart App
Control off changes that. We do not advise doing that for Wired: wait for a signed version.

**To update.** Once installed, Wired looks for a new version once a day, shows what it changes, and installs it after a click;
the preferences, page About, turn this off. Versions made without a key for the updates, such as your own builds, do not look
for any. You can also run a newer installer over the former one; an older one is refused. The portable version only tells you:
quit Wired and extract the new version in place of the former folder.

If an installation fails, the version you had is put back. If the power goes off in the middle, Wired may be missing from its
folder: run the installer again, which puts everything right.

The file with the extension `.sha256` holds the SHA-256 sum of the file it is named after. To compare, in PowerShell:

```powershell
Get-FileHash Wired-*
```

## Uninstalling, and what is left on disk

**Installed**: in the settings of Windows, Apps, Installed apps, uninstall Wired. This also gives back the `wired://` links and
the notifications. A box, not ticked, deletes your data too. A file you had put yourself in the folder of Wired stays there.

**Portable**: if you let Wired open `wired://` links, turn that off in its preferences, page About. This gives back what was
there before. Then quit Wired and delete its folder.

**Your data** is in `%LOCALAPPDATA%\Wired`: favorites, preferences, passwords, message history, list of transfers and logs.
Passwords and history are encrypted for your Windows account. Both ways keep it: delete that folder when you no longer want it.

The files you downloaded stay where you put them. Windows itself may keep the name and the icon of Wired in its
notification settings. Files opened from messages are kept in the temporary folder of your account, in folders whose
names start with `Wired-`, and are removed when Wired quits or at its next start.

## Something does not work

[Open an issue](https://github.com/nark/Wired-Windows/issues) with your version of Windows and that of Wired (preferences,
page About). The same page opens the folder of the log. It holds no name, address, text or password.

## Documentation and privacy

- [User documentation](https://wired.read-write.fr/docs/client/). It is written for the macOS client; most of it
  applies here.
- [Security: what Wired protects, and what it does not](https://wired.read-write.fr/security/)
- [Privacy](https://wired.read-write.fr/privacy/)

## What is in this repository

| Folder | Content |
|---|---|
| `Contract/` | What goes between Swift and the interface, described once; `generate.py` writes the types of each side |
| `Bridge/` | The Swift library `WiredBridge.dll`, its C header, its tests and a small program in C that uses it |
| `App/src/Wired.Bridge` | The calls to the library from C#, and the passwords sealed by Windows |
| `App/src/Wired.ViewModels` | All the logic of the interface, without any type of WinUI |
| `App/src/Wired.App` | The screens, and the English and French texts |
| `App/tests` | The tests, and a stand-in for the library, in C |
| `Installer/` | The installer, described for Inno Setup |
| `Scripts/` | Building the library, the tests, the packages, the installer |
| `licenses/` | Licence texts that go with the packages |

See [docs/architecture.md](docs/architecture.md) for how the parts fit together.

## Building

On Windows, with:

- [Swift 6.2.4](https://www.swift.org/install/windows/) and the C++ tools of Visual Studio 2022 with a Windows SDK;
- the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0);
- Git, with long paths: `git config --global core.longpaths true`.

```powershell
git clone https://github.com/nark/Wired-Windows.git
cd Wired-Windows
powershell -ExecutionPolicy Bypass -File Scripts\windows-library.ps1                  # the library, in native\win-<arch>
powershell -ExecutionPolicy Bypass -File Scripts\windows-tests.ps1                    # the tests of the application
powershell -ExecutionPolicy Bypass -File Scripts\windows-package.ps1 -Out C:\package  # the folder and the zip
powershell -ExecutionPolicy Bypass -File Scripts\windows-installer.ps1 -Package C:\package  # the installer, with Inno Setup 6.7
```

Each script says what is missing and installs nothing. A library is built on a Windows of the same processor.

To look at the interface, the .NET SDK is enough. Without the library, the program opens a demonstration with
invented servers:

```powershell
cd App
dotnet restore src\Wired.App\Wired.App.csproj
dotnet build src\Wired.App\Wired.App.csproj --no-restore -c Release -p:Platform=ARM64 -r win-arm64   # or x64 and win-x64
src\Wired.App\bin\ARM64\Release\net10.0-windows10.0.26100.0\win-arm64\Wired.exe --demo
```

[CONTRIBUTING.md](CONTRIBUTING.md) explains the tests, and how to work with a local copy of WiredSwift.

## Security

Please report vulnerabilities [privately](https://github.com/nark/Wired-Windows/security/advisories/new), as [SECURITY.md](SECURITY.md) explains, never in a public issue.

## Licence

BSD 2-Clause, free for personal and commercial use: see [LICENSE](LICENSE). The packages also hold components of others, some of them proprietary to Microsoft:
see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
