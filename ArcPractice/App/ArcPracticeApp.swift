import SwiftUI

@main
struct ArcPracticeApp: App {
    @StateObject private var env = AppEnvironment()

    var body: some Scene {
        WindowGroup {
            MainLibraryView()
                .environmentObject(env)
                .environmentObject(env.repository)
                .environmentObject(env.themeOverrides)
                .environmentObject(env.preferences)
                .environmentObject(env.skinManager)
                #if canImport(UIKit)
                .environmentObject(env.packCovers)
                #endif
                .preferredColorScheme(.dark)
        }
    }
}
