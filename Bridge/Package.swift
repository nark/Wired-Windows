// swift-tools-version:5.9
import PackageDescription

/// The commit of the public WiredSwift that every build takes. To move to another one: see CONTRIBUTING.md.
let wiredSwiftRevision = "75ec2e1031888e18a6f27f4b3ff65b6fe234ca4d"

/// To work on both at once, WIRED_SWIFT_PATH names a local copy, which takes its place.
let wiredSwift: Package.Dependency = if let path = Context.environment["WIRED_SWIFT_PATH"], !path.isEmpty {
    .package(name: "WiredSwift", path: path)
} else {
    .package(url: "https://github.com/nark/WiredSwift.git", revision: wiredSwiftRevision)
}

/// What the DLL shows. Named one by one: Swift would otherwise export every symbol of the library.
let exported = ["wired_bridge_version", "wired_engine_open", "wired_engine_close", "wired_session_open",
                "wired_session_close", "wired_session_send", "wired_bridge_counts"]

let package = Package(
    name: "WiredBridge",
    platforms: [.macOS("13.0")],
    products: [.library(name: "WiredBridge", type: .dynamic, targets: ["WiredBridge"])],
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
    ]
)
