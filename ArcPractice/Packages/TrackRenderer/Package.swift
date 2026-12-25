// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "TrackRenderer",
    platforms: [
        .iOS(.v16),
        .macOS(.v13)
    ],
    products: [
        .library(
            name: "TrackRenderer",
            targets: ["TrackRenderer"]
        )
    ],
    dependencies: [
        .package(path: "../ChartCore"),
        .package(path: "../AudioSyncEngine"),
        .package(path: "../LibraryManager")
    ],
    targets: [
        .target(
            name: "TrackRenderer",
            dependencies: [
                .product(name: "ChartCore", package: "ChartCore"),
                .product(name: "AudioSyncEngine", package: "AudioSyncEngine"),
                .product(name: "LibraryManager", package: "LibraryManager")
            ],
            path: "Sources/TrackRenderer",
            resources: [
                .process("Shaders")
            ]
        )
    ]
)
