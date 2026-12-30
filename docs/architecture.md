# Architecture of [Wired for Windows](https://github.com/nark/Wired-Windows)

## C# and WinUI 3, over WiredSwift in a library

The interface is C# with WinUI 3. Everything that talks to a server is the WiredSwift library, the one that the other
Wired programs use, compiled in `WiredBridge.dll`.

| Considered | Why not |
|---|---|
| Everything in Swift | The Swift projections of WinUI have few maintainers |
| The protocol written again in C# | A second implementation of the cryptography to audit and to keep up, ML-KEM and ML-DSA included |

The price is a larger package, with two runtimes, and a boundary between them. The boundary is narrow and tested.

```
Wired.App          screens, windows, notifications: WinUI types only here
Wired.ViewModels   everything a screen decides; tested without a window
Wired.Bridge       calls to the library, types of the messages (generated)
─────────────────  eight C functions, JSON
WiredBridge.dll    sessions, chats, boards, files, transfers, offline messages (Swift)
WiredSwift         the protocol, the cryptography, the sockets
```

## The boundary

Eight C functions (`Bridge/Sources/CWiredBridge/include/wired_bridge.h`), and JSON for commands and events.

- **Numbers, not pointers.** A closed or invented number gives an error, never a crash.
- **No memory to free.** What is given is copied; what is received is valid during the call only.
- **One rule for threads**: everything can be called from anywhere, nothing waits for the network, events come one by one
  and in order.
- **A slow program slows the server down rather than filling the memory**: 256 events wait at most.
- **What comes from a server is bounded** (`Bounds.swift`) and cleaned of the characters that disguise a name.
- **One description** of the exchanges, `Contract/contract.json`: the Swift, C# and Kotlin types are generated from it. The
  program refuses a library of another major version.
- **Questions are answered at once.** `wired_ask` says where a text names someone and which nicknames complete a word: the rule
  is that of every Wired application, in the library, and no session is needed.

The session lives on the Swift side: connection and coming back after a cut, identity of the server, chats, people,
private and offline messages, boards, files, transfers. After a cut, the chats joined by hand are joined again, a
correspondent is found again by account, and `guest` identifies nobody.

Swift programs usually receive events on the main queue, which nothing runs in a Windows program. The library therefore
gives each connection a queue of its own (`Connection.deliveryQueue`).

## Where things are

| Concern | Place |
|---|---|
| Commands, events, their versions | `Contract/contract.json` |
| Limits on what a server may send | `Bridge/Sources/WiredBridge/Bounds.swift` |
| Passwords and history sealed by Windows (DPAPI) | `App/src/Wired.Bridge/Dpapi.cs` |
| Who is mentioned, seen from a session | `Bridge/Sources/WiredBridge/Naming.swift` |
| The list of nicknames while writing | `App/src/Wired.ViewModels/Naming.cs` |
| Limits of speed, to the byte | `App/src/Wired.ViewModels/Limits.cs` |
| `wired://` addresses | `App/src/Wired.ViewModels/Links.cs` |
| Colours of a server, from its banner | `App/src/Wired.ViewModels/Palette.cs` |
| Pictures behind web addresses | `App/src/Wired.ViewModels/WebPictures.cs` |
| Place and date removed from photos and films | `App/src/Wired.ViewModels/PlaceInFile.cs` |
| Errors that must not stop the program | `App/src/Wired.App/Trouble.cs` |
| New versions: the list, the signatures, the download | `App/src/Wired.ViewModels/Updates.cs` |
| What the installer and Wired agree on | `App/src/Wired.App/Installed.cs`, `Installer/Wired.iss` |
| The linked servers, their invitations, and the boards they share | `App/src/Wired.ViewModels/LinkedServers.cs`, `LinkedBoards.cs`; the dialogs in `App/src/Wired.App/Views/LinkedDialogs.cs` |
| The demonstration, with invented servers | `App/src/Wired.ViewModels/Demo/` |
| Checks of every screen (`--demo --check file`) | `App/src/Wired.App/Pictures.cs`, compiled with `-p:Pictures=true` only |

## Principles of the interface

- **The user decides before anything leaves the computer.** A picture behind a web address is asked for by a click. A
  `wired://` address shows what it would do, and its default answer is no.
- **A changed identity stops the connection**, with a question whose default answer is not to connect.
- **A photo or a film goes without the place where it was taken.** When Wired is not sure, it asks.
- **Nothing is silently empty**: the page says that it is loading, that there is nothing, or what a filter hides.
- **The banner gives the hue, never the legibility**: every coloured text keeps a contrast of 4.5, and in high contrast only
  the colours of Windows are used.
- **Standard controls**, for the keyboard and the screen reader. What a gesture does, a menu does too.
- A dialog is for confirming, naming or choosing one thing; what is read or written has a window that can be resized.
- **Small computers count**: no concurrent garbage collection, long lists drawn page by page.

## Data on disk

Everything is in `%LOCALAPPDATA%\Wired`. Passwords, private keys, message history, transfers and the list of errors are
sealed for the Windows account. The log (`Logs\Wired.log`) holds the kind of an error and its place in the program, never
a name, an address, a text or a password.

`wired://` addresses are registered only after a yes, for this account alone (`HKEY_CURRENT_USER`), and turning them off
gives back what was there before.

## The package

`Scripts\windows-package.ps1` makes a folder and its zip, the portable version. The texts of the
controls in languages that the program does not speak are left out. The debugging data of the library goes to
`WiredBridge.pdb`, which stays with whoever builds: keep it with each version, to understand a crash.

`Scripts\windows-package-check.ps1` opens the zip as a user does: marked as coming from the internet, extracted by
Explorer, compared file by file, then started from a folder with an accent in its name.

`-Trimmed` makes a package of about two thirds of the size. It is not what is distributed: a type removed by mistake is
only seen when a screen looks for it.

## The installer

`Scripts\windows-installer.ps1` makes it from the same folder, with [Inno Setup](https://jrsoftware.org/isinfo.php) and
`Installer/Wired.iss`. It writes in `%LOCALAPPDATA%\Programs\Wired`, for one user, and `files.txt` there lists what is of Wired.

**An installation replaces the whole folder or nothing.** Inno Setup alone would replace the files one by one, and leave a
mixture when it fails. So, once Wired is closed:

1. the folder of the former version is renamed `Wired.before`. Windows refuses when one of its files is in use: nothing has
   been changed then, and it is said;
2. the new version is written in a new folder, `Wired.exe` last;
3. what the user had put in the former folder is brought into the new one, and the rest of the former is deleted.

After a failure or a cancellation in between, the new folder is deleted and the former one takes its name back. After a power
cut, nobody is there to do so: `Wired.before` is whole, `Wired` has no `Wired.exe`, and the next run of any installer begins by
putting the former version back. Until then the shortcut leads to nothing. `Scripts\windows-installer-check.ps1` goes through all
of this.

An older version is refused over a newer one. An open Wired is never ended: the installer waits for it to be closed, and gives
up, silent, after two minutes.

## Updates

`Updates.cs` looks once a day at a signed list, in the format of [Sparkle](https://sparkle-project.org/), read with the core of
NetSparkle. The public half of the key is in the program (`WiredUpdateKey` in `App/Directory.Build.props`); without it, Wired
looks for nothing.

- **The list is checked before it is read, the installer before it is run**, and it stays open from the check to its start, so
  that nothing can take its place. There is no other way: no signature, no installation.
- HTTPS alone, redirections included. The size announced in the signed list is the size received.
- An entry is for one processor (`windows-arm64`, `windows-x64`) and is taken only if its build number is higher.
- The notes are shown as text. Their links open in the browser, after a click.
- The request says `User-Agent: Wired` and nothing else.
- Wired knows that it was installed when the folder it runs from is the one the installer wrote down in the registry and holds
  the program that uninstalls. A copy elsewhere is a portable version: it tells of a new version, and opens the downloads page.

`-TrialFeed` and `-TrialKey` of `windows-package.ps1` make a program that takes its list from this computer, without HTTPS: `Wired.exe --update-trial
report.txt folder` then goes through an update without a window. `windows-package.ps1` and the script of the releases refuse to publish such a program.

## Version numbers

`3.0-beta.28` is the version, told to servers as it is and shown as "3.0 beta 28". Windows also keeps four numbers in each
file, which must grow from one release to the next. They are made from it:

| Version | Build | Numbers in the files |
|---|---|---|
| 3.0-beta.28 | 55 | 3.0.28.55 |
| 3.0 | 60 | 3.0.999.60 |
| 3.0.1-beta.1 | 61 | 3.0.1001.61 |
| 3.0.1 | 62 | 3.0.1999.62 |
| 3.1-beta.1 | 63 | 3.1.1.63 |

The third is 1000 for each correction (3.0.**1**), plus the number of the beta, or 999 for a final version. The names of the
packages have a `-` before the build number, not the `+` of the tag, which some sites change in a file name.

## Versions of what it is made with

| | Choice | Why |
|---|---|---|
| .NET | 10, fixed in `App/global.json` | Long-term support |
| Windows App SDK | 2.7.2, the WinUI part alone | The whole package adds machine learning, of no use here |
| Swift | 6.2.4 | The one WiredSwift is tested with on Windows |
| Inno Setup | 6.7 | The machines of GitHub have it. Free of charge for a project without income |
| Windows | 11; built for 10 version 1809 | The oldest that WinUI accepts |
