# Wired for Windows

The native Windows client of [Wired 3](https://wired.read-write.fr/): chats, private messages, boards, files
and transfers, trackers and the administration of servers. The interface is written in C# with WinUI 3. The
protocol and its cryptography are those of the other Wired programs: the
[WiredSwift](https://github.com/nark/WiredSwift) library, in Swift, behind a small C interface.

**State: beta.** It covers most of what the macOS client does; folder synchronization is not there. The interface is in English
and in French. There is no automatic update. It connects to every Wired 3 server; the search in a folder and the limits of the
transfers need one of version 3.0 beta 29.

## Requirements

- Windows 11, on arm64 or x64. It has been used on arm64 only so far. It is built for Windows 10 version 1809 and later,
  where nobody has tried it.
- About 250 MB on disk. Nothing else to install: .NET, the Windows App SDK and the Swift runtime are in the folder.

## Installing

Download a zip from the [releases](https://github.com/nark/Wired-Windows/releases): `x64` for a computer with an Intel or AMD
processor, which is most of them, `arm64` for one with a Snapdragon processor. Extract it where you like and open `Wired.exe`.
No administrator right is asked for.

**The first time**, Windows shows "Windows protected your PC": it does not know the program, which is not signed yet. Choose
**More info**, then **Run anyway**. Where Smart App Control is on, Windows refuses to start it, and only turning Smart App
Control off changes that. We do not advise doing that for Wired: wait for a signed version.

Extract the whole zip: started from inside it, the program does not find its other files.

**To update**, quit Wired and extract the new version in place of the former folder. Your data is elsewhere, and is kept.

The file with the extension `.sha256` holds the SHA-256 sum of the zip. To compare, in PowerShell:

```powershell
Get-FileHash Wired-*.zip
```

## Uninstalling, and what is left on disk

1. If you let Wired open `wired://` links, turn that off in its preferences, page About. This gives back what was
   there before.
2. Quit Wired and delete its folder.
3. Delete `%LOCALAPPDATA%\Wired`. This is your data: favorites, preferences, passwords, message history, list of
   transfers and logs. Passwords and history are encrypted for your Windows account. Skip this step to keep them.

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
| `Scripts/` | Building the library, the tests, the packages |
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
