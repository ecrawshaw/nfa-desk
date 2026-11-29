// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "NFADesk",
    platforms: [.macOS(.v14)],
    dependencies: [
        .package(url: "https://github.com/migueldeicaza/SwiftTerm.git", exact: "1.20.0")
    ],
    targets: [
        .executableTarget(name: "NFADesk", dependencies: ["SwiftTerm"],
                          swiftSettings: [.swiftLanguageMode(.v5)]),
        .testTarget(name: "NFADeskTests", dependencies: ["NFADesk"])
    ]
)
