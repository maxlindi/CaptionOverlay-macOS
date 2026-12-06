// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "captionaudio",
    platforms: [.macOS(.v13)],
    targets: [
        .executableTarget(name: "captionaudio", path: "Sources/captionaudio")
    ]
)
