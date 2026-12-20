// swift-tools-version: 5.10
import PackageDescription

let package = Package(
    name: "GARbroApp",
    platforms: [
        .macOS(.v14)
    ],
    products: [
        .executable(name: "GARbro", targets: ["GARbroApp"])
    ],
    targets: [
        .executableTarget(
            name: "GARbroApp",
            path: "Sources/GARbroApp",
            linkerSettings: [
                .linkedFramework("AppKit"),
                .linkedFramework("AVFoundation"),
                .linkedFramework("UniformTypeIdentifiers")
            ]
        )
    ]
)
