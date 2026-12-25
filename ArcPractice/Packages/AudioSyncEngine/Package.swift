// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "AudioSyncEngine",
    platforms: [
        .iOS(.v16),
        .macOS(.v13)
    ],
    products: [
        .library(
            name: "AudioSyncEngine",
            targets: ["AudioSyncEngine"]
        )
    ],
    dependencies: [
        .package(path: "../ChartCore")
    ],
    targets: [
        .target(
            name: "CStbVorbis",
            path: "Sources/CStbVorbis",
            publicHeadersPath: "include"
        ),
        .target(
            name: "CSignalsmithDSP",
            path: "Sources/CSignalsmithDSP",
            publicHeadersPath: "include",
            cxxSettings: [
                .headerSearchPath(".")
            ]
        ),
        .target(
            name: "AudioSyncEngine",
            dependencies: [
                "CStbVorbis",
                "CSignalsmithDSP",
                .product(name: "ChartCore", package: "ChartCore")
            ],
            path: "Sources/AudioSyncEngine"
        ),
        .testTarget(
            name: "AudioSyncEngineTests",
            dependencies: [
                "AudioSyncEngine",
                .product(name: "ChartCore", package: "ChartCore")
            ],
            path: "Tests/AudioSyncEngineTests"
        )
    ],
    cxxLanguageStandard: .cxx17
)
