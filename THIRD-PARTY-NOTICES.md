# Third-party notices

Wired for Windows is under the BSD licence of [LICENSE](LICENSE). A package also holds the components below, each under
its own terms. The full texts that come with the components are in the `licenses` folder of every package; those that the
packages of Swift and NuGet do not provide at build time are in `licenses/` here.

## The icon

`App/src/Wired.App/Wired.ico` and `Wired.png` are the icon of Wired Client for the Mac, from
[Wired-macOS](https://github.com/nark/Wired-macOS), under the same BSD licence as Wired. `Scripts/icon.py` makes them from its
drawings: the margin is cut and the sizes are those of Windows; the drawing is not changed.

## Proprietary components of Microsoft

These are **not open source**. Microsoft allows programs to carry them, unchanged, under the terms named here. Nothing
of them is in this repository: the build takes them from NuGet and from Visual Studio.

| Component | Files | Terms |
|---|---|---|
| Windows App SDK and WinUI 2.7.2 | `Microsoft.UI.*`, `Microsoft.Windows.*`, `Microsoft.WindowsAppRuntime.*`, `*.winmd`, `*.pri`, `NoiseAsset_256x256_PNG.png`, `map.html` | Microsoft Software License Terms: `licenses/WindowsAppSDK.txt` |
| WebView2 1.0.3719.77, which WinUI needs. Wired shows no web page | `Microsoft.Web.WebView2.Core*.dll`, `WebView2Loader.dll` | The licence of the WebView2 SDK: `licenses/WebView2.txt` |
| Visual C++ runtime | `msvcp140.dll`, `vcruntime140.dll` | Redistributable files of the Microsoft Visual Studio licence |
| Windows SDK projection for .NET | `Microsoft.Windows.SDK.NET.dll` | Terms of the Windows SDK: https://aka.ms/WinSDKLicenseURL |
| Native symbol reader, which the .NET runtime package carries | `Microsoft.DiaSymReader.Native.*.dll` | Redistributable file of the Microsoft Visual Studio licence; its properties name Visual Studio, not .NET |

Used to build only, and in no package: `Microsoft.Windows.SDK.BuildTools`, `Microsoft.Windows.SDK.BuildTools.MSIX`, the
Windows SDK and the C++ tools of Visual Studio.

C#/WinRT (`WinRT.Runtime.dll`), also from Microsoft, is open source under the MIT licence.

The program only names the fonts of Windows (Segoe, Cascadia, Consolas). It carries none.

## Open source components

| Component | Version | Licence |
|---|---|---|
| [.NET](https://github.com/dotnet/runtime), with MsQuic and the components of its notices | 10.0 | MIT |
| [NetSparkle](https://github.com/NetSparkleUpdater/NetSparkle), the core alone, for the list of versions | 3.1.0 | MIT |
| [Chaos.NaCl](https://github.com/NetSparkleUpdater/Chaos.NaCl), for the Ed25519 signatures of the updates | 0.9.4 | MIT, with parts in the public domain |
| [Inno Setup](https://jrsoftware.org/isinfo.php), in the installer and the program that uninstalls | 6.7 | Its own, of the BSD kind |
| [Swift](https://github.com/swiftlang/swift): runtime, Foundation, Dispatch | 6.2.4 | Apache 2.0 with Runtime Library Exception |
| [ICU](https://github.com/unicode-org/icu), in `_FoundationICU.dll` | 74.1 | Unicode License v3 |
| [libxml2](https://gitlab.gnome.org/GNOME/libxml2), in `FoundationXML.dll` | 2.11.5 | MIT |
| [WiredSwift](https://github.com/nark/WiredSwift) | see `Bridge/Package.swift` | BSD |
| [SocketSwift](https://github.com/BiAtoms/Socket.swift), in WiredSwift | modified copy | MIT |
| [swift-crypto](https://github.com/apple/swift-crypto) | 3.15.1 | Apache 2.0 |
| [BoringSSL](https://boringssl.googlesource.com/boringssl/), in swift-crypto | | Apache 2.0, and older notices |
| [swift-asn1](https://github.com/apple/swift-asn1) | 1.5.1 | Apache 2.0 |
| [CryptoSwift](https://github.com/krzyzanowskim/CryptoSwift) | 1.9.0 | Its own, zlib-like: a program that uses it says so |
| [AEXML](https://github.com/tadija/AEXML) | 4.5.0 | MIT |
| [Queuer](https://github.com/FabrizioBrancati/Queuer) | 2.1.1 | MIT |
| [mlkem-native](https://github.com/pq-code-package/mlkem-native), in WiredSwift | | Apache 2.0, ISC or MIT |
| [mldsa-native](https://github.com/pq-code-package/mldsa-native), in WiredSwift | | Apache 2.0, ISC or MIT |
| [zlib](https://zlib.net/), in WiredSwift | | zlib |

This product includes software developed by the "Marcin Krzyzanowski" (http://krzyzanowskim.com/).

Windows, WinUI, Visual Studio, WebView2 and .NET are trademarks of Microsoft. This project is not affiliated with Microsoft.
