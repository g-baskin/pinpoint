import CoreGraphics
import Foundation

/// Pure helpers for screen recordings (geometry, file names, poster fallback).
public enum RecordingGeometry {
    /// A rect in display pixels (top-left origin) as the points ScreenCaptureKit's `sourceRect` expects.
    public static func sourceRect(pixelRect: CGRect, scale: CGFloat) -> CGRect {
        let s = scale > 0 ? scale : 1
        return CGRect(x: pixelRect.minX / s, y: pixelRect.minY / s, width: pixelRect.width / s, height: pixelRect.height / s)
    }

    /// H.264 needs even dimensions; rounds each side down to an even number (at least 2).
    public static func evenPixelSize(width: CGFloat, height: CGFloat) -> (width: Int, height: Int) {
        func even(_ v: CGFloat) -> Int {
            guard v.isFinite, v >= 2 else { return 2 }
            let i = Int(v.rounded(.down))
            return max(2, i - i % 2)
        }
        return (even(width), even(height))
    }

    /// "Recording 2026-11-30 at 14.05.33.mp4" in the local time zone.
    public static func fileName(date: Date, timeZone: TimeZone = .current) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.timeZone = timeZone
        f.dateFormat = "yyyy-MM-dd 'at' HH.mm.ss"
        return "Recording \(f.string(from: date)).mp4"
    }

    /// A pixel rect (top-left origin) on a screen as a rect in AppKit's global points (bottom-left origin).
    public static func screenRect(pixelRect: CGRect, scale: CGFloat, screenFrame: CGRect) -> CGRect {
        let p = sourceRect(pixelRect: pixelRect, scale: scale)
        return CGRect(x: screenFrame.minX + p.minX, y: screenFrame.maxY - p.maxY, width: p.width, height: p.height)
    }

    /// A rect in global CG coordinates (top-left of the main display) as AppKit's global points.
    public static func appKitRect(cgRect: CGRect, mainScreenHeight: CGFloat) -> CGRect {
        CGRect(x: cgRect.minX, y: mainScreenHeight - cgRect.maxY, width: cgRect.width, height: cgRect.height)
    }

    /// A dark frame at the recorded size, used when no real frame could be read from the video.
    public static func placeholderPoster(width: Int, height: Int) -> CGImage? {
        let w = min(max(2, width), 8192), h = min(max(2, height), 8192)
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
              let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        ctx.setFillColor(CGColor(srgbRed: 0.11, green: 0.11, blue: 0.13, alpha: 1))
        ctx.fill(CGRect(x: 0, y: 0, width: w, height: h))
        return ctx.makeImage()
    }
}

/// Countdown choices before a screenshot or recording, in seconds.
public enum CaptureDelay {
    public static let options = [0, 3, 5, 10]

    /// Any stored value that isn't one of the options falls back to no delay.
    public static func normalized(_ seconds: Int) -> Int { options.contains(seconds) ? seconds : 0 }

    public static func label(_ seconds: Int) -> String { seconds == 0 ? "None" : "\(seconds) seconds" }
}
