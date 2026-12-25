// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "LibraryManager",
    platforms: [
        .iOS(.v16),
        .macOS(.v13)
    ],
    products: [
        .library(
            name: "LibraryManager",
            targets: ["LibraryManager"]
        )
    ],
    dependencies: [
        .package(path: "../ChartCore"),
        .package(path: "../AudioSyncEngine")
    ],
    targets: [
        .target(
            name: "LibraryManager",
            dependencies: [
                .product(name: "ChartCore", package: "ChartCore"),
                .product(name: "AudioSyncEngine", package: "AudioSyncEngine")
            ],
            path: "Sources/LibraryManager"
        ),
        .testTarget(
            name: "LibraryManagerTests",
            dependencies: [
                "LibraryManager",
                .product(name: "ChartCore", package: "ChartCore"),
                .product(name: "AudioSyncEngine", package: "AudioSyncEngine")
            ],
            path: "Tests/LibraryManagerTests"
        )
    ]
)
