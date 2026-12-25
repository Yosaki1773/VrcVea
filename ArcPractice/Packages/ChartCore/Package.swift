// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "ChartCore",
    platforms: [
        .iOS(.v16),
        .macOS(.v13)
    ],
    products: [
        .library(
            name: "ChartCore",
            targets: ["ChartCore"]
        )
    ],
    targets: [
        .target(
            name: "ChartCore",
            path: "Sources/ChartCore"
        ),
        .testTarget(
            name: "ChartCoreTests",
            dependencies: ["ChartCore"],
            path: "Tests/ChartCoreTests"
        )
    ]
)
