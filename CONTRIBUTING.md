# Contributing to Wired for Windows

Thank you for your interest. [README.md](README.md) says what to install and how to build;
[docs/architecture.md](docs/architecture.md) says how the parts fit together.

## Tests

| What | Where | Command |
|---|---|---|
| The logic of the interface, and the calls to the library | Windows | `Scripts\windows-tests.ps1` |
| Every screen and dialog, opened without a window | Windows | `windows-package.ps1 -Checked`, then `windows-package-check.ps1` |
| Installing, repairing, uninstalling | Windows, where Wired is not installed | `windows-installer-check.ps1` |
| The Swift library | macOS or Windows | `swift test --package-path Bridge` |
| Generated files are up to date | anywhere | `python3 Contract/generate.py --check` and `python3 App/src/Wired.App/Strings/make.py --check` |

`windows-tests.ps1` compiles a stand-in for the library, in C, when the C++ tools of Visual Studio are there. Without
them it says so, and skips the few tests that need it.

The tests of the Swift library try it with a real server when `WIRED3_SERVER` is the path of a `wired3` program. It is
started on 127.0.0.1 with a folder of its own. Without it, those tests are skipped. The server does not run on Windows;
on macOS:

```sh
swift package --package-path Bridge resolve                  # adds lines to Package.resolved: see below
swift build --package-path Bridge/.build/checkouts/WiredSwift --product wired3
WIRED3_SERVER=$PWD/Bridge/.build/checkouts/WiredSwift/.build/debug/wired3 swift test --package-path Bridge
```

Never write a test that reaches a server you do not run.

**To see the windows**, `Scripts/captures.sh <folder>` makes pictures of them on GitHub and fetches them: light and dark, in
English and in French, with the invented servers of the demonstration. It needs `gh` and the right to start a workflow.

## The version of WiredSwift

`Bridge/Package.swift` names one commit of the public WiredSwift repository, and `Bridge/Package.resolved` the exact
version of every other package. The same sources therefore always give the same library: `windows-library.ps1` takes these
versions and no others, and stops if the two files disagree.

`Package.resolved` is that of Windows. On macOS WiredSwift asks for more packages, those of its server and of its
application, and Swift adds them to the file by itself: never commit that (`git checkout Bridge/Package.resolved`).

**To move to another commit**, write it in both files: `wiredSwiftRevision` in `Bridge/Package.swift`, and `revision` of
`wiredswift` in `Bridge/Package.resolved`. If the packages that WiredSwift asks for have changed too, run
`swift package --package-path Bridge resolve` on Windows instead of writing the second one. Commit both together.

The other packages are at the versions of the `Package.resolved` that WiredSwift was released with, those it was tested with.
The script of the releases compares them, and stops if one differs. After a change, update
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) too.

**To work on both at once**, give the path of your own copy:

```sh
WIRED_SWIFT_PATH=/path/to/WiredSwift swift test --package-path Bridge
```

```powershell
$env:WIRED_SWIFT_PATH = 'C:\path\to\WiredSwift'
powershell -ExecutionPolicy Bypass -File Scripts\windows-library.ps1
```

Swift then takes WiredSwift out of `Package.resolved`: do not commit that change either. The checks on GitHub never use a
local copy.

## The version of .NET and of its packages

`App/global.json` names one version of the .NET SDK, because a package carries the runtime that comes with it. The
`packages.lock.json` files name the packages of NuGet; on GitHub, no others are taken. After a change to either, or to the
packages of a project, write them again without `-r`, which would keep one processor only:

```powershell
cd App
dotnet restore src\Wired.App\Wired.App.csproj --force-evaluate
dotnet restore tests\Wired.Tests\Wired.Tests.csproj --force-evaluate
```

## Rules

- **Warnings are errors** in C#.
- **No type of WinUI in `Wired.ViewModels`**: what a screen decides must be testable without a window.
- **A change to the exchanges starts in `Contract/contract.json`.** Raise the version there, then run
  `Contract/generate.py`. Never edit a generated file.
- **Texts are in `App/src/Wired.App/Strings/texts.tsv`**, in English and in French, then `make.py`. A test refuses a text
  that is missing or not used.
- **What comes from a server is bounded and cleaned** in the library (`Bounds.swift`) before it reaches the interface.
- **Nothing is asked to the network without the user** having chosen it: neither a picture, nor a link, nor an update.
- **No private data in the log**: neither a name, nor an address, nor a text.
- Test data is invented: use `.example` addresses.

If your change touches the Wired protocol, follow
[COMPATIBILITY.md](https://github.com/nark/WiredSwift/blob/main/COMPATIBILITY.md) of WiredSwift.

## Commits and pull requests

This repository follows [Conventional Commits](https://www.conventionalcommits.org/): `feat(files): …`, `fix(chat): …`,
`docs(readme): …`.

1. Fork [the repository](https://github.com/nark/Wired-Windows) and create a branch from `main`.
2. Make focused commits, without unrelated cleanup.
3. Run the tests.
4. Open a pull request against `main`.

## Releases

The version and the build number are the same as those of the other Wired applications. They are set in one place, the two
first properties of `App/Directory.Build.props`: `WiredVersion`, such as `3.0-beta.28`, and `WiredBuild`. `WiredBuild` is 0
until the number of the release is known, and nothing can be released with 0.

The script that releases all the Wired applications, `distribute.sh`, writes both, tests the library with
a real server, starts the workflow of this repository on that commit, checks the two packages and their SHA-256 sums, and
publishes them under the tag `v<WiredVersion>+<WiredBuild>` (`python3 Scripts/release-name.py` prints it). The workflow stops
if the program says another version than the one asked for. It publishes nothing itself, and a tag pushed by hand starts nothing.

The changelog is for those who use the program: it leaves out `ci`, `test`, `build` and `chore`, and the scopes `captures` and
`bridge`. A correction in the bridge that a user can notice takes the scope of what it changes for them: `fix(files): …`.

`CHANGELOG.md` is made from the messages of the commits by git-cliff (`cliff.toml`). What people must know before installing
a version goes in `ReleaseNotes/<WiredVersion>.md`.
