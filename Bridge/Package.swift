// swift-tools-version:5.9
import PackageDescription

/// The commit of the public WiredSwift that every build takes. To move to another one: see CONTRIBUTING.md.
let wiredSwiftRevision = "237f31bc39911d180951a4b77332cab9bce2c446"

/// To work on both at once, WIRED_SWIFT_PATH names a local copy, which takes its place.
let wiredSwift: Package.Dependency = if let path = Context.environment["WIRED_SWIFT_PATH"], !path.isEmpty {
    .package(name: "WiredSwift", path: path)
} else {
    .package(url: "https://github.com/nark/WiredSwift.git", revision: wiredSwiftRevision)
}

/// What the DLL shows. Named one by one: Swift would otherwise export every symbol of the library.
let exported = ["wired_bridge_version", "wired_engine_open", "wired_engine_close", "wired_session_open",
                "wired_session_close", "wired_session_send", "wired_ask", "wired_bridge_counts"]

/// WIRED_JNI=1: also the layer for Java and Kotlin, which Android uses. On a computer, WIRED_JNI_HEADERS names the
/// folder of jni.h, with the one of its system after a comma; the NDK of Android has its own.
let forJava = Context.environment["WIRED_JNI"] == "1"
let javaHeaders = (Context.environment["WIRED_JNI_HEADERS"] ?? "").split(separator: ",").flatMap { ["-I", String($0)] }
let javaProducts: [Product] = forJava ? [.library(name: "wiredjni", type: .dynamic, targets: ["WiredBridge", "WiredJNI"])] : []
let javaTargets: [Target] = forJava ? [
    .target(name: "WiredJNI", dependencies: ["CWiredBridge"], exclude: ["exported.map"], cSettings: javaHeaders.isEmpty ? [] : [.unsafeFlags(javaHeaders)],
            linkerSettings: [
                // Java asks for one name only. Without this, every symbol of the library would be shown.
                .unsafeFlags(["-Xlinker", "--version-script=\(Context.packageDirectory)/Sources/WiredJNI/exported.map", "-Xlinker", "--gc-sections"],
                             .when(platforms: [.android, .linux]))
            ])
] : []

let package = Package(
    name: "WiredBridge",
    platforms: [.macOS("13.0")],
    products: [.library(name: "WiredBridge", type: .dynamic, targets: ["WiredBridge"])] + javaProducts,
    dependencies: [
        wiredSwift,
        .package(url: "https://github.com/apple/swift-crypto.git", from: "3.0.0")
    ],
    targets: [
        .target(name: "CWiredBridge"),
        .target(
            name: "WiredBridge",
            dependencies: ["CWiredBridge", .product(name: "WiredSwift", package: "WiredSwift"),
                           .product(name: "Crypto", package: "swift-crypto")],
            linkerSettings: [
                .unsafeFlags(exported.flatMap { ["-Xlinker", "/EXPORT:\($0)"] }, .when(platforms: [.windows]))
            ]
        ),
        .testTarget(
            name: "WiredBridgeTests",
            dependencies: ["WiredBridge", "CWiredBridge", .product(name: "WiredSwift", package: "WiredSwift"),
                           .product(name: "SocketSwift", package: "WiredSwift")]
        )
    ] + javaTargets
)
