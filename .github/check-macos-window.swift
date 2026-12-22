import CoreGraphics
import Foundation
import Darwin

guard CommandLine.arguments.count == 2, let pid = Int32(CommandLine.arguments[1]) else {
    exit(2)
}

var visibleSince: TimeInterval?
let deadline = ProcessInfo.processInfo.systemUptime + 45
while ProcessInfo.processInfo.systemUptime < deadline {
    guard kill(pid, 0) == 0 else {
        print("Corrallama exited before the main window was ready.")
        exit(1)
    }
    guard let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements],
                                                  kCGNullWindowID) as? [[String: Any]] else {
        print("The runner has no accessible WindowServer session.")
        exit(1)
    }

    let now = ProcessInfo.processInfo.systemUptime
    let mainWindow = windows.first { window in
        guard (window[kCGWindowOwnerPID as String] as? NSNumber)?.int32Value == pid,
              let bounds = window[kCGWindowBounds as String] as? [String: NSNumber],
              let width = bounds["Width"], let height = bounds["Height"] else { return false }
        return width.doubleValue >= 790 && height.doubleValue >= 500
    }
    if let window = mainWindow {
        let start = visibleSince ?? now
        visibleSince = start
        if now - start >= 5 {
            print("Corrallama main window visible for 5 seconds. PID", pid, window[kCGWindowBounds as String] ?? "")
            exit(0)
        }
    } else {
        visibleSince = nil
    }
    Thread.sleep(forTimeInterval: 0.5)
}
print("No stable main window within 45 seconds.")
exit(1)
